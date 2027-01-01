using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Universal.Core;

namespace Universal.Library;

/// <summary>
/// IGDB, the games database Twitch runs: descriptions, facts, artwork and how long a game takes. It answers to an application the
/// player registers themselves, because a secret can't be part of an open source program. Only game names and Steam ids are sent.
/// </summary>
internal sealed class Igdb(Settings settings)
{
    public bool On => settings.IgdbId is { Length: > 0 } && settings.IgdbSecret is { Length: > 0 };
    string? token; DateTime until; readonly SemaphoreSlim one = new(1); DateTime last;

    /// <summary>Whether Twitch accepts this pair. Nothing is stored here.</summary>
    public static async Task<(string Token, DateTime Until)?> SignIn(string id, string secret)
    {
        using var r = await Net.Http.PostAsync("https://id.twitch.tv/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = id, ["client_secret"] = secret, ["grant_type"] = "client_credentials" }));
        if (!r.IsSuccessStatusCode) return null; var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        return (j.GetProperty("access_token").GetString()!, DateTime.UtcNow.AddSeconds(j.GetProperty("expires_in").GetInt64() - 600));
    }
    public void Forget() { token = null; until = default; }

    async Task<List<JsonElement>> Ask(string what, string query)
    {
        await one.WaitAsync();
        try
        {
            for (var again = 0; ; again++)
            {
                if (token is null || until < DateTime.UtcNow) { if (await SignIn(settings.IgdbId!, settings.IgdbSecret!) is not { } t) throw new IOException("Twitch didn't accept the client ID and secret for IGDB."); (token, until) = t; }
                var wait = last.AddMilliseconds(270) - DateTime.UtcNow; if (wait > TimeSpan.Zero) await Task.Delay(wait); last = DateTime.UtcNow; // four questions a second are allowed
                using var q = new HttpRequestMessage(HttpMethod.Post, "https://api.igdb.com/v4/" + what) { Content = new StringContent(query, Encoding.UTF8, "text/plain") }; q.Headers.Add("Client-ID", settings.IgdbId); q.Headers.Authorization = new("Bearer", token);
                using var r = await Net.Http.SendAsync(q); if ((int)r.StatusCode is 401 && again == 0) { token = null; continue; } if ((int)r.StatusCode == 429 && again < 3) { await Task.Delay(1200); continue; }
                r.EnsureSuccessStatusCode(); var j = await r.Content.ReadFromJsonAsync<JsonElement>(); return j.ValueKind == JsonValueKind.Array ? [.. j.EnumerateArray()] : [];
            }
        }
        finally { one.Release(); }
    }

    const string Fields = "name,alternative_names.name,summary,url,first_release_date,rating,aggregated_rating,genres.name,game_modes.name,collections.name,cover.image_id,artworks.image_id,screenshots.image_id,platforms,involved_companies.developer,involved_companies.publisher,involved_companies.company.name";
    internal static string Quote(string s) => s.Replace("\\", " ").Replace("\"", " ").Trim();
    /// <summary>IGDB's numbers for the consoles in the library. Only used to choose between games with the same name.</summary>
    static readonly Dictionary<string, int> Consoles = new()
    {
        ["nintendo_nes"] = 18, ["nintendo_super_nes"] = 19, ["nintendo_64"] = 4, ["nintendo_gamecube"] = 21, ["nintendo_wii"] = 5, ["nintendo_wiiu"] = 41, ["nintendo_switch"] = 130, ["nintendo_gameboy"] = 33, ["nintendo_gameboycolor"] = 22, ["nintendo_gameboyadvance"] = 24, ["nintendo_ds"] = 20, ["nintendo_3ds"] = 37, ["nintendo_virtualboy"] = 87,
        ["sony_playstation"] = 7, ["sony_playstation2"] = 8, ["sony_playstation3"] = 9, ["sony_playstation4"] = 48, ["sony_psp"] = 38, ["sony_vita"] = 46, ["xbox"] = 11, ["xbox360"] = 12, ["sega_mastersystem"] = 64, ["sega_genesis"] = 29, ["sega_cd"] = 78, ["sega_32x"] = 30, ["sega_saturn"] = 32, ["sega_dreamcast"] = 23, ["sega_gamegear"] = 35, ["arcade"] = 52, ["snk_neogeo_aes"] = 80, ["atari_2600"] = 59, ["atari_7800"] = 60, ["atari_lynx"] = 61, ["atari_jaguar"] = 62, ["nec_turbografx_16"] = 86, ["pc_dos"] = 13,
    };

    /// <summary>The game an entry is, or nothing when IGDB has none by exactly that name.</summary>
    public async Task<Meta?> Find(Entry e)
    {
        if (!On) return null; JsonElement? hit = null;
        if ((e.SteamAppId ?? (e.Match == Matching.None ? null : e.Match)) is { } app && app.All(char.IsDigit))
        {
            var l = await Ask("external_games", $"fields game; where external_game_source = 1 & uid = \"{app}\"; limit 1;");
            if (l.Count > 0 && l[0].TryGetProperty("game", out var g)) hit = (await Ask("games", $"fields {Fields}; where id = {g.GetInt64()}; limit 1;")).Cast<JsonElement?>().FirstOrDefault();
        }
        var name = Titles.Clean(e.CustomName ?? e.Name); if (hit is null && Quote(name).Length > 1) hit = Best(await Ask("games", $"search \"{Quote(name)}\"; fields {Fields}; limit 30;"), name, Consoles.GetValueOrDefault(e.System ?? e.Origin ?? "", e.Kind == Kind.Rom ? 0 : 6));
        if (hit is not { } x) return null; var m = Read(x);
        foreach (var t in await Ask("game_time_to_beats", $"fields hastily,normally,completely; where game_id = {m.Igdb}; limit 1;")) Times(m, t);
        return m;
    }
    /// <summary>Names have to be the same. Among those, one for the right console wins, then the oldest, which is the original.</summary>
    internal static JsonElement? Best(List<JsonElement> l, string name, int console)
    {
        var key = Titles.Key(name); bool Same(JsonElement x) => x.TryGetProperty("name", out var n) && Titles.Key(n.GetString()!) == key; bool Also(JsonElement x) => x.TryGetProperty("alternative_names", out var a) && a.EnumerateArray().Any(Same);
        bool There(JsonElement x) => x.TryGetProperty("platforms", out var p) && p.EnumerateArray().Any(v => v.GetInt32() == console);
        return l.Where(x => Same(x) || Also(x)).OrderByDescending(There).ThenByDescending(Same).ThenBy(x => x.TryGetProperty("first_release_date", out var d) ? d.GetInt64() : long.MaxValue).Cast<JsonElement?>().FirstOrDefault();
    }
    internal static void Times(Meta m, JsonElement t) { int? N(string k) => t.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.GetInt32() is > 0 and var n ? n : null; m.Story = N("hastily"); m.Extras = N("normally"); m.Full = N("completely"); }
    static string Picture(string id, string size) => $"https://images.igdb.com/igdb/image/upload/t_{size}/{id}.jpg";
    internal static Meta Read(JsonElement x)
    {
        string? S(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null; int? N(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : null;
        List<string>? Some(IEnumerable<string?> l) => l.OfType<string>().Distinct().Take(4).ToList() is { Count: > 0 } r ? r : null; IEnumerable<JsonElement> L(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
        List<string>? Names(string k) => Some(L(k).Select(v => v.TryGetProperty("name", out var n) ? n.GetString() : null)); List<string>? By(string role) => Some(L("involved_companies").Where(c => c.TryGetProperty(role, out var r) && r.ValueKind == JsonValueKind.True).Select(c => c.TryGetProperty("company", out var o) && o.TryGetProperty("name", out var n) ? n.GetString() : null));
        var pics = L("artworks").Concat(L("screenshots")).Select(p => p.TryGetProperty("image_id", out var i) ? i.GetString() : null).OfType<string>().ToList();
        return new Meta
        {
            Igdb = x.GetProperty("id").GetInt64(), From = "IGDB", About = S("summary"), Genres = Names("genres")?.SelectMany(g => MetaService.Genre(g)).Distinct().ToList(), Series = Names("collections"), Developers = By("developer"), Publishers = By("publisher"), Community = N("rating"), Critic = N("aggregated_rating"),
            Features = Some(L("game_modes").Select(v => v.TryGetProperty("name", out var n) ? n.GetString() switch { "Single player" => "Single-player", "Co-operative" => "Co-op", "Split screen" => "Same screen", var o => o } : null)),
            Released = x.TryGetProperty("first_release_date", out var d) ? DateTimeOffset.FromUnixTimeSeconds(d.GetInt64()).ToString("yyyy-MM-dd") : null, Cover = x.TryGetProperty("cover", out var c) && c.TryGetProperty("image_id", out var ci) ? Picture(ci.GetString()!, "cover_big_2x") : null,
            Hero = pics.Count > 0 ? Picture(pics[0], "1080p") : null, Shots = pics.Count > 0 ? [.. pics.Take(8).Select(i => Picture(i, "1080p"))] : null, Links = S("url") is { } u ? [new() { Name = "IGDB", Url = u }] : null,
        };
    }
}
