using System.Collections.Concurrent;
using System.IO;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Library;

/// <summary>
/// Descriptions, genres, scores and dates, without accounts or keys. Steam covers PC games, libretro's database covers ROMs,
/// Wikipedia fills in descriptions when someone opens a game's page. Kept apart from the library so a scan never loses it.
/// </summary>
internal sealed class MetaService
{
    readonly LibraryService lib; readonly Settings settings; readonly ConcurrentDictionary<string, Meta> all; int filling;
    static string DbPath => Path.Combine(Paths.Data, "meta.json");
    public event Action? Changed;

    public MetaService(LibraryService l, Settings s) { lib = l; settings = s; all = new(Json.Load<Dictionary<string, Meta>>(DbPath) ?? []); }
    void Save() { lock (DbPath) Json.Save(DbPath, new Dictionary<string, Meta>(all)); }
    public Meta? Found(string id) => all.GetValueOrDefault(id);
    /// <summary>What to show: the player's own corrections over whatever was found.</summary>
    public Meta For(Entry e) { var m = all.GetValueOrDefault(e.Id) ?? new Meta(); return e.Edits is null ? m : m.With(e.Edits, true); }
    public void Forget(string id) { if (all.TryRemove(id, out _)) Save(); }

    /// <summary>Fills gaps from somebody's other library.</summary>
    public void Fold(IEnumerable<(string Id, Meta M)> l) { foreach (var (id, m) in l) { var was = all.GetValueOrDefault(id) ?? new Meta { At = DateTime.Now }; all[id] = was.With(m); } Save(); Changed?.Invoke(); }

    /// <summary>A new source is here: ask again about games that still have no description.</summary>

    /// <summary>The player says which game this is.</summary>
    public void Put(string id, Meta m) { m.At = DateTime.Now; all[id] = m; Save(); Changed?.Invoke(); }
    /// <summary>Until 0.8 a sequel could pass for the first game. Looks once more at everything that was matched by name; what turns out to be another game is looked up again.</summary>
    public async Task Recheck(Action<string> wrong)
    {
        if (settings.Healed >= 2 || !settings.ArtOnline) return; var n = 0;
        foreach (var e in lib.All.Where(e => e.Kind != Kind.Rom && e.SteamAppId is null && e.Match is null && all.GetValueOrDefault(e.Id)?.SteamId != null).ToList())
            try { if (await ArtService.SteamSearch(e.CustomName ?? e.Name) == all[e.Id].SteamId) continue; all.TryRemove(e.Id, out _); wrong(e.Id); n++; Log.Info($"details: {e.Name} had another game's"); }
            catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("steam search: " + x.Message); return; }
        settings.Healed = 2; settings.Save(); if (n > 0) { Save(); Changed?.Invoke(); }
    }
    public sealed record Pick(string Name, string From, string? Steam, string? Year, string? By, string? Cover);
    /// <summary>Games with a name like this, for the player to choose from.</summary>
    public static async Task<List<Pick>> Search(string name)
    {
        async Task<List<Pick>> Steam()
        {
            var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://store.steampowered.com/api/storesearch/?cc=us&l=en&term=" + Uri.EscapeDataString(name)); var ids = j.GetProperty("items").EnumerateArray().Take(9).Select(i => i.GetProperty("id").GetInt32().ToString()).ToList(); if (ids.Count == 0) return [];
            var items = await SteamStore.Items(ids); var l = new List<Pick>(); foreach (var id in ids) if (items.TryGetValue(id, out var it)) { var m = await SteamStore.Read(id, it); l.Add(new(it.GetProperty("name").GetString()!, "Steam", id, m.Released?[..4], m.Developers?[0], m.Cover)); } return l;
        }
        async Task<List<Pick>> Others()
        {
            var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://catalog.gog.com/v1/catalog?limit=6&productType=in:game,pack&order=desc:score&query=like:" + Uri.EscapeDataString(name)); if (!j.TryGetProperty("products", out var l) || l.ValueKind != JsonValueKind.Array) return [];
            return [.. l.EnumerateArray().Select(p => p.GetProperty("title").GetString()!).Select(t => ReadGog(j, t) is { } m ? new Pick(t, "GOG", null, m.Released?[..4], m.Developers?[0], m.Cover) : null).OfType<Pick>()];
        }
        async Task<List<Pick>> Try(Func<Task<List<Pick>>> f) { try { return await f(); } catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException) { Log.Warn("find a game: " + x.Message); return []; } }
        var both = await Task.WhenAll(Try(Steam), Try(Others)); var l = both[0].Concat(both[1].Where(p => Matching.Alike(name, p.Name))).DistinctBy(p => Titles.Key(p.Name)).ToList(); var best = Matching.Best(name, l.Select(p => (p.Name, p.Name)));
        return [.. l.OrderByDescending(p => p.Name == best).ThenByDescending(p => p.Cover != null).Take(12)]; // extras and expansions rarely have a box
    }
    /// <summary>Everything about the one that was picked.</summary>
    public static async Task<Meta?> About(string name, string? steam) => steam is null ? await Gog(name) : (await SteamStore.Items([steam])).TryGetValue(steam, out var it) ? await SteamStore.Read(steam, it) : null;

    volatile bool again;
    /// <summary>Everything that's still blank, in the background, a batch at a time.</summary>
    public async Task Fill()
    {
        if (!settings.ArtOnline) return; if (Interlocked.Exchange(ref filling, 1) == 1) { again = true; return; }
        try
        {
            again = false; var todo = lib.All.Where(e => Kind.Playable(e.EffectiveKind) && all.GetValueOrDefault(e.Id)?.At is not { } at || Kind.Playable(e.EffectiveKind) && all[e.Id].From is null && all[e.Id].At < DateTime.Now.AddDays(-30)).ToList(); var n = 0;
            if (todo.Count > 0)
            {
                foreach (var g in todo.Where(e => e.Kind == Kind.Rom).GroupBy(e => e.System!)) { n += await Roms(g.Key, [.. g]); }
                if (n > 0) { Save(); Changed?.Invoke(); }
                foreach (var chunk in todo.Where(e => e.Kind != Kind.Rom).Chunk(50)) { n += await Steam([.. chunk]); Save(); Changed?.Invoke(); }
                Log.Info($"details: {n} of {todo.Count} games");
            }
            // Critic scores come one at a time from an endpoint that allows about 200 questions in five minutes.
            var asked = 0; foreach (var e in lib.All.Where(e => all.GetValueOrDefault(e.Id) is { SteamId: not null, Deep: false }).OrderByDescending(e => e.LastPlayed).ThenByDescending(e => e.Installed).Take(150)) { if (again || !await Critic(e.Id)) break; if (++asked % 25 == 0) { Save(); Changed?.Invoke(); } await Task.Delay(1700); }
            Save(); Changed?.Invoke();
        }
        catch (Exception e) { again = false; Log.Error("details", e); }
        finally { filling = 0; }
        if (again) await Fill(); // games turned up meanwhile
    }
    async Task<bool> Critic(string id)
    {
        if (!all.TryGetValue(id, out var m)) return true;
        try { var (c, site) = await SteamStore.Slow(m.SteamId!); var next = m.With(null); next.Critic ??= c; next.Deep = true; if (site != null && Uri.TryCreate(site, UriKind.Absolute, out _)) next.Links = [.. next.Links ?? [], new() { Name = "Website", Url = site }]; all[id] = next; return true; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("critic scores: " + e.Message); return false; }
    }

    /// <summary>What was brought in from elsewhere stays, under anything newly found.</summary>
    Meta Kept(Meta m, string id) => all.TryGetValue(id, out var was) ? m.With(was) : m;
    async Task<int> Steam(List<Entry> l)
    {
        var ids = new Dictionary<string, string>();
        foreach (var e in l) try { if (await ArtService.SteamFor(e) is { } a) ids[e.Id] = a; } catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("steam search: " + x.Message); return 0; }
        Dictionary<string, JsonElement> items = []; if (ids.Count > 0) try { items = await SteamStore.Items(ids.Values.Distinct()); } catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("steam details: " + x.Message); return 0; }
        var n = 0;
        foreach (var e in l)
        {
            var m = ids.TryGetValue(e.Id, out var a) && items.TryGetValue(a, out var it) ? await SteamStore.Read(a, it) : new Meta(); if (m.From != null) n++;
            if (Owned.Seeds.GetValueOrDefault(e.Id) is { } seed) m = m.With(seed); if (m.From is null) try { m = m.With(await Gog(e.CustomName ?? e.Name)); } catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("gog: " + x.Message); }
            m.At = DateTime.Now; all[e.Id] = Kept(m, e.Id);
        }
        return n;
    }

    // ---------- ROMs ----------
    static readonly string[] Facts = ["developer", "publisher", "genre", "releaseyear", "maxusers", "franchise", "esrb"];
    internal static Dictionary<string, string> ParseDat(string t)
    {
        var d = new Dictionary<string, string>(); string? name = null;
        foreach (var line in t.Split('\n'))
        {
            var s = line.Trim(); var sp = s.IndexOf(' '); if (sp < 0) continue; var k = s[..sp]; var v = s[(sp + 1)..].Trim().Trim('"');
            if (k is "comment" or "name" && !s.StartsWith("name \"Nintendo - ")) name = v; else if (name != null && k is "developer" or "publisher" or "genre" or "releaseyear" or "users" or "franchise" or "esrb_rating") { d.TryAdd(Titles.Key(name!), v); }
        }
        return d;
    }
    static async Task<Dictionary<string, string>> Fact(string what, string db)
    {
        var f = Path.Combine(Paths.Cache, "facts", what, db + ".dat");
        if (!File.Exists(f) || File.GetLastWriteTime(f) < DateTime.Now.AddDays(-60))
            try { using var r = await Net.Http.GetAsync($"https://raw.githubusercontent.com/libretro/libretro-database/master/metadat/{what}/{Uri.EscapeDataString(db)}.dat"); Directory.CreateDirectory(Path.GetDirectoryName(f)!); if (r.IsSuccessStatusCode) await File.WriteAllTextAsync(f, await r.Content.ReadAsStringAsync()); else if (r.StatusCode == System.Net.HttpStatusCode.NotFound) await File.WriteAllTextAsync(f, ""); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn($"facts {what}: {e.Message}"); }
        return File.Exists(f) ? ParseDat(await File.ReadAllTextAsync(f)) : [];
    }
    internal static List<string> Genre(string g) => [.. g.Split(['/', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant() switch { "platform" => "Platformer", "role playing" or "role-playing" or "role-playing (rpg)" or "role playing game" => "RPG", "racing / driving" or "driving" => "Racing", "beat em up" or "beat 'em up" or "beat'em up" => "Beat 'em up", "shoot em up" or "shoot'em up" or "shoot 'em up" => "Shoot 'Em Up", "fighter" => "Fighting", "simulator" => "Simulation", "board" => "Board Game", "card" => "Card Game", "casual game" => "Casual", "educational" => "Education", "quiz" => "Trivia", "music" or "dancing" => "Rhythm", _ => x }).Distinct().Take(3)];

    async Task<int> Roms(string system, List<Entry> l)
    {
        var sys = lib.Systems.FirstOrDefault(s => s.Id == system); if (sys is null) return 0;
        var got = await Task.WhenAll(Facts.Select(f => Fact(f, sys.Db))); var n = 0;
        foreach (var e in l)
        {
            var key = Titles.Key(e.CustomName ?? e.Name); string? V(int i) => got[i].GetValueOrDefault(key); var m = new Meta { At = DateTime.Now };
            if (V(0) is { } d) m.Developers = [d]; if (V(1) is { } p) m.Publishers = [p]; if (V(2) is { } g) m.Genres = Genre(g); m.Released = V(3); if (V(5) is { } s) m.Series = [s]; if (V(6) is { } a) m.Age = "ESRB " + a.ToUpperInvariant();
            if (int.TryParse(V(4), out var u)) m.Features = u > 1 ? ["Same screen", "Multiplayer"] : ["Single-player"];
            if (m.Genres != null || m.Developers != null || m.Released != null) { m.From = "libretro"; n++; }
            var label = e.Files?.FirstOrDefault(f => f.Path == e.Version)?.Label ?? e.Files?[0].Label ?? ""; if (Region(label) is { } r) m.Regions = r;
            all[e.Id] = Kept(m, e.Id);
        }
        return n;
    }
    static readonly string[] Places = ["USA", "Europe", "Japan", "World", "Australia", "Korea", "Brazil", "France", "Germany", "Spain", "Italy", "China", "Asia", "Canada"];
    static List<string>? Region(string label) => Places.Where(p => Regex.IsMatch(label, $@"\b{p}\b")).ToList() is { Count: > 0 } r ? r : null;

    public Igdb? More { get; init; } readonly HashSet<string> asked = [];
    /// <summary>What IGDB knows, kept from then on. Asked about once, unless the player has since said it's another game.</summary>
    public async Task<Meta?> FromIgdb(Entry e)
    {
        if (!settings.ArtOnline || More is not { On: true } || !Kind.Playable(e.EffectiveKind) || all.GetValueOrDefault(e.Id) is { Igdb: not null } had && (had.Igdb > 0 || had.At > DateTime.Now.AddDays(-30) || !asked.Add(e.Id))) return all.GetValueOrDefault(e.Id);
        try
        {
            var found = await More.Find(e); var m = (all.GetValueOrDefault(e.Id) ?? new Meta { At = DateTime.Now }).With(found); m.Igdb = found?.Igdb ?? 0; asked.Add(e.Id); if (found?.Links is { } l && m.Links != null && !m.Links.Any(x => x.Name == "IGDB")) m.Links = [.. m.Links, .. l];
            all[e.Id] = m; Save(); return m;
        }
        catch (Exception x) when (x is IOException or System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("igdb: " + x.Message); return all.GetValueOrDefault(e.Id); }
    }

    /// <summary>Called when a game's page opens: look up a description if there isn't one yet.</summary>
    public async Task<Meta> Deep(Entry e)
    {
        await FromIgdb(e); var m = all.GetValueOrDefault(e.Id) ?? new Meta();
        if (settings.ArtOnline && m.About is null && !m.Deep && Kind.Playable(e.EffectiveKind))
            try { if (await Wikipedia(e.CustomName ?? e.Name) is { } w) { m = m.With(w); } var next = m.With(null); next.Deep = m.SteamId is null; next.At ??= DateTime.Now; all[e.Id] = next; Save(); }
            catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("wikipedia: " + x.Message); }
        return For(e);
    }
    // ---------- Wikidata: who made it, when, what kind of game ----------
    static async Task<Meta> Wikidata(string item)
    {
        const string api = "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&languages=en&"; var j = await Net.Http.GetFromJsonAsync<JsonElement>(api + "props=claims&ids=" + item); var claims = j.GetProperty("entities").GetProperty(item).GetProperty("claims");
        var ids = new[] { "P178", "P123", "P136", "P179", "P404" }.ToDictionary(p => p, p => Values(claims, p).Select(v => v.ValueKind == JsonValueKind.Object && v.TryGetProperty("id", out var i) ? i.GetString() : null).OfType<string>().Distinct().Take(4).ToList());
        var all = ids.Values.SelectMany(x => x).Distinct().ToList(); var names = new Dictionary<string, string>();
        if (all.Count > 0) foreach (var e in (await Net.Http.GetFromJsonAsync<JsonElement>(api + "props=labels&ids=" + string.Join("%7C", all))).GetProperty("entities").EnumerateObject()) if (e.Value.TryGetProperty("labels", out var l) && l.TryGetProperty("en", out var en)) names[e.Name] = en.GetProperty("value").GetString()!;
        List<string>? N(string p, Func<string, string>? f = null) => ids[p].Where(names.ContainsKey).Select(i => f is null ? names[i] : f(names[i])).Distinct().ToList() is { Count: > 0 } r ? r : null;
        var m = new Meta { Developers = N("P178"), Publishers = N("P123"), Series = N("P179"), Genres = N("P136", Kindly), Features = N("P404", s => s.ToLowerInvariant() switch { "single-player video game" or "single-player" => "Single-player", "multiplayer video game" or "multiplayer" => "Multiplayer", "co-op mode" or "cooperative gameplay" => "Co-op", _ => char.ToUpperInvariant(s[0]) + s[1..] }) };
        m.Released = Values(claims, "P577").Select(Day).OfType<string>().Order().FirstOrDefault(); if (Values(claims, "P856").Select(v => v.GetString()).FirstOrDefault(u => u?.StartsWith("http") == true) is { } site) m.Links = [new() { Name = "Website", Url = site }]; return m;
    }
    static IEnumerable<JsonElement> Values(JsonElement claims, string p) => !claims.TryGetProperty(p, out var l) ? [] : l.EnumerateArray().Where(c => c.GetProperty("rank").GetString() != "deprecated" && c.GetProperty("mainsnak").TryGetProperty("datavalue", out _)).Select(c => c.GetProperty("mainsnak").GetProperty("datavalue").GetProperty("value"));
    /// <summary>"+1995-03-11T00:00:00Z" with a precision of day, month or year.</summary>
    internal static string? Day(JsonElement v) => v.ValueKind == JsonValueKind.Object && v.TryGetProperty("time", out var t) && Regex.Match(t.GetString()!, @"^\+(\d{4})-(\d\d)-(\d\d)") is { Success: true } m ? v.GetProperty("precision").GetInt32() switch { >= 11 => $"{m.Groups[1]}-{m.Groups[2]}-{m.Groups[3]}", 10 => $"{m.Groups[1]}-{m.Groups[2]}", 9 => m.Groups[1].Value, _ => null } : null;
    /// <summary>"role-playing video game" is "RPG" everywhere else in the library.</summary>
    internal static string Kindly(string g) { g = Regex.Replace(g, @"\s*(video )?game$", "", RegexOptions.IgnoreCase).Trim(); if (g.Length == 0) return "Game"; g = Genre(g).FirstOrDefault() ?? g; return char.ToUpperInvariant(g[0]) + g[1..]; }

    // ---------- GOG: older PC games that Steam doesn't sell ----------
    static async Task<Meta?> Gog(string name)
    {
        var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://catalog.gog.com/v1/catalog?limit=6&productType=in:game,pack&order=desc:score&query=like:" + Uri.EscapeDataString(name)); await Task.Delay(250); return ReadGog(j, name);
    }
    internal static Meta? ReadGog(JsonElement j, string name)
    {
        var want = Titles.Key(name); if (!j.TryGetProperty("products", out var l) || l.ValueKind != JsonValueKind.Array) return null;
        foreach (var p in l.EnumerateArray())
        {
            if (Titles.Key(p.GetProperty("title").GetString() ?? "") != want) continue; string? S(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            List<string>? N(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.TryGetProperty("name", out var n) ? n.GetString() : null).OfType<string>().Take(6).ToList() is { Count: > 0 } r ? r : null : null;
            var m = new Meta { From = "GOG", Genres = N("genres"), Developers = N("developers"), Publishers = N("publishers"), Features = N("features"), Released = S("releaseDate")?.Replace('.', '-') is { Length: 10 } d && !d.StartsWith("0") ? d : null, Cover = S("coverVertical"), Community = p.TryGetProperty("reviewsRating", out var r) && r.TryGetInt32(out var n2) && n2 > 0 ? n2 * 2 : null };
            if (N("screenshots") is { } shots) { m.Shots = [.. shots.Select(x => x.Replace("{formatter}", "1600"))]; m.Hero = m.Shots[0]; } if (S("storeLink") is { } u) m.Links = [new() { Name = "GOG", Url = u }]; return m;
        }
        return null;
    }
    static async Task<Meta?> Wikipedia(string name)
    {
        var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrlimit=5&prop=extracts%7Cdescription%7Cinfo%7Cpageprops&ppprop=wikibase_item&exintro=1&explaintext=1&exlimit=5&inprop=url&gsrsearch=" + Uri.EscapeDataString(name + " video game"));
        if (!j.TryGetProperty("query", out var q)) return null; var want = Titles.Key(name);
        foreach (var p in q.GetProperty("pages").EnumerateArray().OrderBy(p => p.GetProperty("index").GetInt32()))
        {
            var title = Regex.Replace(p.GetProperty("title").GetString()!, @"\s*\([^)]*\)$", ""); var about = p.TryGetProperty("extract", out var x) ? x.GetString() ?? "" : ""; var what = p.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            var key = Titles.Key(title); if (key != want && !(want.Length > 9 && (key.EndsWith(want) || want.EndsWith(key) && key.Length > 9)) || !Regex.IsMatch(what + " " + about[..Math.Min(300, about.Length)], @"\bgame\b", RegexOptions.IgnoreCase) || about.Length < 60) continue;
            var m = new Meta { About = string.Join("\n\n", about.Split('\n').Take(3)), From = "Wikipedia, CC BY-SA", Links = [new() { Name = "Wikipedia", Url = p.GetProperty("fullurl").GetString()! }] };
            if (p.TryGetProperty("pageprops", out var pp) && pp.TryGetProperty("wikibase_item", out var q2) && q2.GetString() is { } item) try { m = m.With(await Wikidata(item)); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("wikidata: " + e.Message); }
            return m;
        }
        return null;
    }
}
