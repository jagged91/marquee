using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Library;

namespace Universal.Recomps;

/// <summary>One project from the catalog, small enough to keep thousands in memory.</summary>
internal sealed class Recomp
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Game { get; set; } = ""; public string Origin { get; set; } = ""; public string? System { get; set; }
    public string Repo { get; set; } = ""; public string Tag { get; set; } = ""; public string? Version { get; set; } public string? Size { get; set; } public string? Blurb { get; set; } public string? Genre { get; set; } public string? Author { get; set; }
    public long Downloads { get; set; } public int Players { get; set; } public DateTime Released { get; set; } public DateTime Added { get; set; } public string? First { get; set; }
    public string? File { get; set; } public string? Sha { get; set; } public string? Scan { get; set; } public bool Reviewed { get; set; }
    public string? Cover { get; set; } public string? Hero { get; set; } public string? Logo { get; set; } public string? Icon { get; set; }
    /// <summary>Universal can set it up by itself.</summary>
    public bool Easy { get; set; }
    public bool Keys { get; set; } public bool Pick { get; set; } public string? Status { get; set; } public List<string>? Ids { get; set; } public List<string>? Games { get; set; }
    bool? unlisted; internal bool Unlisted => unlisted ??= Store.Policy.Unlisted([Game, Name, Repo, .. Games ?? []]);
}

/// <summary>The public list of PC recompilations and decompilations kept by RecompLauncher. Fetched only when the player opens it, and kept on disk.</summary>
internal sealed class RecompCatalog(IReadOnlyList<SystemDef> systems)
{
    const string Address = "https://recomplauncher.com/pc-catalog.json"; const int Shape = 4;
    static string Dir => Path.Combine(Paths.Cache, "recomps"); static string Full => Path.Combine(Dir, "catalog.json"); static string Slim => Path.Combine(Dir, $"index-{Shape}.json"); static string Mark => Path.Combine(Dir, "etag.txt");
    static readonly Dictionary<string, string> From = new() { ["n64"] = "nintendo_64", ["x360"] = "xbox360", ["xbox"] = "xbox", ["xseries"] = "xbox_series", ["xone"] = "xbox_one", ["ps1"] = "sony_playstation", ["ps2"] = "sony_playstation2", ["ps3"] = "sony_playstation3", ["ps4"] = "sony_playstation4", ["ps5"] = "sony_playstation5", ["gc"] = "nintendo_gamecube", ["wii"] = "nintendo_wii", ["wiiu"] = "nintendo_wiiu", ["snes"] = "nintendo_super_nes", ["gba"] = "nintendo_gameboyadvance", ["gb"] = "nintendo_gameboy", ["gbc"] = "nintendo_gameboycolor", ["ds"] = "nintendo_ds", ["3ds"] = "nintendo_3ds", ["dc"] = "sega_dreamcast", ["saturn"] = "sega_saturn", ["genesis"] = "sega_genesis", ["s32x"] = "sega_32x", ["gg"] = "sega_gamegear", ["psp"] = "sony_psp", ["vita"] = "sony_vita", ["switch"] = "nintendo_switch", ["switch2"] = "nintendo_switch2", ["nes"] = "nintendo_nes", ["vb"] = "nintendo_virtualboy", ["arcade"] = "arcade", ["cdi"] = "philips_cdi", ["amiga"] = "commodore_amiga", ["atari2600"] = "atari_2600", ["pce"] = "nec_turbografx_16", ["mobile"] = "mobile", ["pc"] = "pc" };
    /// <summary>Our id for a console, from the catalog's short name.</summary>
    public static string? Console(string? origin) => origin is null ? null : From.GetValueOrDefault(origin);
    public static readonly Dictionary<string, string> Newer = new() { ["nintendo_switch2"] = "Nintendo Switch 2", ["sony_playstation5"] = "PlayStation 5", ["xbox_one"] = "Xbox One", ["xbox_series"] = "Xbox Series X|S", ["pc"] = "PC", ["mobile"] = "Mobile" };
    public string? NameOf(string? system) => system is null ? null : systems.FirstOrDefault(s => s.Id == system)?.Name ?? Newer.GetValueOrDefault(system);

    readonly SemaphoreSlim one = new(1); List<Recomp>? all; Dictionary<string, Recomp> byId = []; Dictionary<string, Recomp> byRepo = [];
    public bool Loaded => all != null;
    public Recomp? Get(string id) => byId.GetValueOrDefault(id);
    public Recomp? ByRepo(string repo) => byRepo.GetValueOrDefault(repo.ToLowerInvariant());
    /// <summary>What's on disk already, without going online.</summary>
    public List<Recomp> Cached { get { if (all is null && File.Exists(Slim)) Keep(Json.Load<List<Recomp>>(Slim) ?? []); return all ?? []; } }
    /// <summary>What may be offered to someone who doesn't have it.</summary>
    public IEnumerable<Recomp> Offered => Cached.Where(r => !r.Unlisted);
    void Keep(List<Recomp> l) { byId = l.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First()); byRepo = l.GroupBy(x => x.Repo.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()); all = l; }

    /// <summary>For showing the list: the copy on disk straight away, brought up to date behind it for the next visit. Only the very first visit waits.</summary>
    public Task<List<Recomp>> Now() { var have = Cached; var fetch = Task.Run(() => All()); if (have.Count == 0) return fetch; fetch.ContinueWith(t => Log.Warn("recomp catalog: " + t.Exception!.InnerException?.Message), TaskContinuationOptions.OnlyOnFaulted); return Task.FromResult(have); }

    /// <summary>At most one request an hour, and the server only sends the list again when it changed.</summary>
    public async Task<List<Recomp>> All(TimeSpan? fresh = null)
    {
        await one.WaitAsync();
        try
        {
            var have = Cached; if (have.Count > 0 && File.Exists(Full) && File.GetLastWriteTimeUtc(Full) > DateTime.UtcNow - (fresh ?? TimeSpan.FromHours(1))) return have;
            using var q = new HttpRequestMessage(HttpMethod.Get, Address); if (have.Count > 0 && File.Exists(Mark) && File.Exists(Full) && EntityTagHeaderValue.TryParse(File.ReadAllText(Mark), out var tag)) q.Headers.IfNoneMatch.Add(tag);
            try
            {
                using var r = await Net.Http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead);
                if (r.StatusCode == HttpStatusCode.NotModified) { File.SetLastWriteTimeUtc(Full, DateTime.UtcNow); return have; }
                r.EnsureSuccessStatusCode(); Directory.CreateDirectory(Dir); var tmp = Full + ".part"; await using (var o = File.Create(tmp)) await r.Content.CopyToAsync(o);
                var l = await Task.Run(() => { using var d = JsonDocument.Parse(File.ReadAllBytes(tmp)); return Index(d.RootElement); }); if (l.Count == 0) throw new IOException("The list of recomps came back empty.");
                File.Move(tmp, Full, true); Json.Save(Slim, l); if (r.Headers.ETag is { } e) File.WriteAllText(Mark, e.ToString()); else File.Delete(Mark); Keep(l); Log.Info($"recomp catalog: {l.Count}"); return l;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException) { Log.Warn("recomp catalog: " + e.Message); if (have.Count > 0) return have; throw new IOException("The list of recomps couldn't be fetched. Check the internet connection and try again."); }
        }
        finally { one.Release(); }
    }

    static string? S(JsonElement j, string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
    static long N(JsonElement j, string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (long)v.GetDouble() : 0;
    static DateTime T(JsonElement j, string k) => S(j, k) is { } s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? d : default;
    static List<string>? L(JsonElement j, string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)] : null;
    static bool Has(JsonElement j, string k, out JsonElement v) => j.TryGetProperty(k, out v) && v.ValueKind == JsonValueKind.Object;
    internal static JsonElement? Launcher(JsonElement a) => Has(a, "launcher_for", out var lf) && Has(lf, "windows", out var w) ? w : Has(a, "launcher", out var l) ? l : null;

    internal static List<Recomp> Index(JsonElement root)
    {
        var picks = root.TryGetProperty("titles", out var ti) && ti.ValueKind == JsonValueKind.Array ? ti.EnumerateArray().Select(t => S(t, "pick")).Where(p => p?.StartsWith("pc:") == true).Select(p => p![3..]).ToHashSet() : []; var l = new List<Recomp>();
        foreach (var a in root.GetProperty("apps").EnumerateArray())
        {
            if (S(a, "id") is not { } id || !Regex.IsMatch(id, "^[A-Za-z0-9._-]{1,120}$") || S(a, "repo") is not { } repo || !Regex.IsMatch(repo, "^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$") || S(a, "host") != null) continue;
            if (!Has(a, "files", out var fs) || !Has(fs, "windows", out var f) || S(f, "name") is not { } file || S(a, "tag") is not { } tag || a.TryGetProperty("soon", out var so) && so.ValueKind == JsonValueKind.True) continue;
            if (Store.Policy.Blocks(repo, null)) continue; // names only: a recompiled game's description may well mention the keys its own setup asks for
            var about = Has(a, "about", out var ab) ? ab : default; var setup = Launcher(a) is { } m ? Setup.Read(m) : null; var origin = S(a, "origin") ?? "other";
            l.Add(new()
            {
                Id = id, Name = S(a, "name") ?? id, Game = S(a, "game") ?? S(a, "name") ?? id, Origin = origin, System = Console(origin), Repo = repo, Tag = tag, Version = S(a, "version"), Size = S(a, "size"), Blurb = S(a, "blurb"), Genre = S(a, "genre"), Author = S(a, "author"),
                Downloads = N(a, "downloads"), Players = (int)N(a, "players"), Released = T(a, "released_at"), Added = T(a, "added"), First = about.ValueKind == JsonValueKind.Object ? S(about, "released") : null, File = file, Sha = S(f, "sha256"), Scan = S(f, "scan"), Reviewed = f.TryGetProperty("reviewed", out var rv) && rv.ValueKind == JsonValueKind.True,
                Cover = S(a, "cover"), Hero = S(a, "hero_4k") ?? S(a, "hero"), Logo = S(a, "logo"), Icon = S(a, "icon"), Easy = setup is { NeedsKeys: false }, Keys = setup?.NeedsKeys == true || Store.Policy.HandsOff(Console(origin)) || origin == "switch2", Pick = picks.Contains(id), Status = a.TryGetProperty("archived", out var ar) && ar.ValueKind == JsonValueKind.True ? "ended" : S(a, "status"),
                Ids = (L(a, "copy_ids") ?? setup?.Inputs.Where(i => i.Copy).SelectMany(i => i.Check.Ids).ToList()) is { Count: > 0 } ids ? ids : null, Games = setup?.Games.Where(g => g.EditionOf is null).Select(g => g.Name).ToList() is { Count: > 1 } gs ? gs : null,
            });
        }
        return l;
    }

    /// <summary>Everything the catalog says about one project, read from the copy on disk.</summary>
    public async Task<JsonElement?> Whole(string id) => await Task.Run<JsonElement?>(() =>
    {
        if (!File.Exists(Full)) return null; using var d = JsonDocument.Parse(File.ReadAllBytes(Full));
        foreach (var a in d.RootElement.GetProperty("apps").EnumerateArray()) if (S(a, "id") == id) return a.Clone(); return null;
    });
}
