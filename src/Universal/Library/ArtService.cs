using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Universal.Core;

namespace Universal.Library;

internal sealed class Art
{
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public string? Icon { get; set; }
    /// <summary>The title as artwork, see-through.</summary>
    public string? Logo { get; set; }
    /// <summary>Which round of searching this came from. Older finds are topped up once, never thrown away.</summary>
    public int Round { get; set; }
    /// <summary>When we last came up empty, so misses are retried weekly instead of on every scroll.</summary>
    public DateTime? Missed { get; set; }
}

/// <summary>
/// Finds artwork without API keys: Steam's local cache and CDN for PC games, the libretro thumbnail server for ROMs,
/// the recomp catalog for PC versions of console games, and the program's own icon for everything else. SteamGridDB comes before all of them when the player has a key for it. Work is driven by what's on screen.
/// </summary>
internal sealed partial class ArtService
{
    readonly LibraryService lib; readonly Settings settings;
    readonly ConcurrentDictionary<string, Art> index; readonly ConcurrentDictionary<string, byte> queued = new();
    readonly PriorityQueue<string, int> queue = new(); readonly SemaphoreSlim signal = new(0);
    int order; int dirty;
    static string IndexPath => Path.Combine(Paths.Art, "index.json");
    public event Action<string, Art>? Ready;

    public ArtService(LibraryService l, Settings s)
    {
        lib = l; settings = s;
        index = new(Json.Load<Dictionary<string, Art>>(IndexPath) ?? []);
        for (var i = 0; i < 5; i++) _ = Task.Run(Worker);
        _ = Task.Run(async () => { while (true) { await Task.Delay(5000); Flush(); } });
    }
    public Func<string, Meta?>? Meta;
    /// <summary>One more place to ask when nothing else had a cover.</summary>
    public Func<Entry, Task<Meta?>>? More;
    /// <summary>Cover, wide picture, logo and icon for a recomp, by its catalog id; and the same for a console game that has one.</summary>
    public Func<string, (string? Cover, string? Hero, string? Logo, string? Icon)?>? Recomp; public Func<string, string, (string? Cover, string? Hero, string? Logo, string? Icon)?>? Console;
    public const int Now = 3;
    /// <summary>A picture the player chose. Finding artwork again never replaces it.</summary>
    public async Task Use(string id, string what, string from)
    {
        var data = File.Exists(from) ? await File.ReadAllBytesAsync(from) : Uri.TryCreate(from, UriKind.Absolute, out var u) && u.Scheme == "https" ? await Get2(from) : null;
        var name = $"{what}-own-{DateTime.Now:yyMMddHHmmss}"; var rel = (what == "logo" ? Logo(id, data, name) : Store(id, name, data, what == "hero" ? 3840 : 720)) ?? throw new IOException("That picture couldn't be read.");
        var a = index.GetValueOrDefault(id) ?? new(); var n = new Art { Cover = what == "cover" ? rel : a.Cover, Hero = what == "hero" ? rel : a.Hero, Logo = what == "logo" ? rel : a.Logo, Icon = a.Icon, Round = Now }; index[id] = n; dirty = 1; Flush(); Ready?.Invoke(id, n);
    }
    static bool Shows(Entry e) => !e.Hidden && e.Kind is Kind.Game or Kind.Rom or Kind.Port;
    public (int Games, int Missing) Count() { var l = lib.All.Where(Shows).ToList(); return (l.Count, l.Count(e => index.GetValueOrDefault(e.Id)?.Cover is null)); }
    /// <summary>Looks again for every game without a cover, even ones that came up empty lately.</summary>
    public void Missing() { var l = lib.All.Where(Shows).Where(e => index.GetValueOrDefault(e.Id)?.Cover is null).Select(e => e.Id).ToList(); foreach (var id in l) index.TryRemove(id, out _); Want(l); }
    /// <summary>With a new and better source, every game is looked up again as it comes into view. What it has stays until something is found.</summary>
    public void Again() { foreach (var (id, a) in index) if (!id.StartsWith("recomp:")) index[id] = new Art { Cover = a.Cover, Hero = a.Hero, Logo = a.Logo, Icon = a.Icon }; dirty = 1; }
    public void Forget(string id) { index.TryRemove(id, out _); dirty = 1; Want([id]); }
    /// <summary>These pictures belong to another game. New ones get new names, so nothing keeps showing the old ones.</summary>
    public void Wrong(string id) { if (index.TryGetValue(id, out var a)) foreach (var f in new[] { a.Cover, a.Hero, a.Logo, $"{id[..2]}/{id}-sharp.jpg" }) if (f != null && !f.Contains("-own-")) try { File.Delete(Path.Combine(Paths.Art, f)); } catch (IOException) { } renewed[id] = DateTime.Now.ToString("yyMMddHHmmss"); plain.TryRemove(id, out _); string? Own(string? f) => f?.Contains("-own-") == true ? f : null; index[id] = new Art { Cover = Own(a?.Cover), Hero = Own(a?.Hero), Logo = Own(a?.Logo) }; dirty = 1; Want([id]); }
    static readonly ConcurrentDictionary<string, string> renewed = new();
    /// <summary>Other pictures that might suit: from Steam, or libretro for ROMs.</summary>
    public async Task<List<object>> Options(Entry e, string what)
    {
        var l = new List<object>(); void Add(string? u, string from) { if (u != null) l.Add(new { url = u, from }); }
        try { foreach (var g in await Pictures(await GridId(e), what)) Add(g.Url, "SteamGridDB"); } catch (IOException) { }
        if ((e.Recomp is { } rid ? Recomp?.Invoke(rid) : Console?.Invoke(e.System ?? e.Origin ?? "", e.CustomName ?? e.Name)) is { } pc) Add(what switch { "cover" => pc.Cover, "hero" => pc.Hero, _ => pc.Logo }, "PC version");
        if (e.Kind == Kind.Rom)
        {
            if (lib.Systems.FirstOrDefault(s => s.Id == e.System) is not { } sys) return l; var map = await Db(sys.Db); var key = Titles.Key(e.CustomName ?? e.Name);
            foreach (var n in map.Where(k => k.Key == key || key.Length > 6 && (k.Key.StartsWith(key) || k.Key.EndsWith(key))).SelectMany(k => k.Value).Take(8)) foreach (var t in what switch { "cover" => ["Named_Boxarts", "Named_Titles"], "logo" => ["Named_Logos"], _ => new[] { "Named_Snaps", "Named_Titles" } }) Add($"https://thumbnails.libretro.com/{Uri.EscapeDataString(sys.Db)}/{t}/{Uri.EscapeDataString(n)}.png", n);
            return l;
        }
        if (Meta?.Invoke(e.Id) is { } m) { Add(what == "cover" ? m.Cover : m.Hero, m.From ?? "Store"); if (what == "hero") foreach (var s in m.Shots ?? []) Add(s, "Screenshot"); }
        var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://store.steampowered.com/api/storesearch/?cc=us&l=en&term=" + Uri.EscapeDataString(e.CustomName ?? e.Name));
        var ids = j.GetProperty("items").EnumerateArray().Take(6).Select(i => i.GetProperty("id").GetInt32().ToString()).ToList(); if (ids.Count == 0) return l;
        foreach (var (id, it) in await SteamStore.Items(ids)) { var x = await SteamStore.Read(id, it); var n = it.GetProperty("name").GetString()!; Add(what == "cover" ? x.Cover : x.Hero, n); if (what == "hero") foreach (var s in (x.Shots ?? []).Take(3)) Add(s, n); }
        return l;
    }
    /// <summary>Copies remote pictures into the cache so the interface never has to load anything from the internet itself.</summary>
    public static async Task<List<string?>> Local(IEnumerable<string> urls, int side = 960, bool clear = false) => [.. await Task.WhenAll(urls.Select(async u =>
    {
        if (u.Length == 0) return null; var id = Util.Hash(u); var kept = $"{id[..2]}/{id}-choice.png"; if (clear && File.Exists(Path.Combine(Paths.Art, kept))) return kept; var rel = $"web/{id[..2]}/{id}-{side}.jpg"; if (!clear && File.Exists(Path.Combine(Paths.Art, rel))) return rel;
        try { var data = u.StartsWith("https:") ? await Get2(u) : await File.ReadAllBytesAsync(Paths.Bundled(Path.GetFileName(u))); if (clear) return Logo(id, data, "choice"); return Store("web/" + id[..2] + "/" + id, side.ToString(), data, side, rel); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { return null; }
    }))];
    public void Flush() { if (Interlocked.Exchange(ref dirty, 0) == 1) try { Json.Save(IndexPath, new Dictionary<string, Art>(index)); } catch (Exception e) { Log.Warn("art index: " + e.Message); } }
    readonly ConcurrentDictionary<string, bool> plain = new();
    /// <summary>The wide picture good enough for a 4K screen. Only fetched for a game somebody stops on, as it's four times the size.</summary>
    public async Task<string?> Sharp(Entry e)
    {
        if (Get(e.Id)?.Hero is not { } now || now.Contains("-own-") || e.SteamAppId is not { } app) return null; var rel = $"{e.Id[..2]}/{e.Id}-sharp.jpg"; if (File.Exists(Path.Combine(Paths.Art, rel))) return rel;
        if (!settings.ArtOnline || !plain.TryAdd(e.Id, true)) return null;
        try { var data = await Get2($"https://shared.steamstatic.com/store_item_assets/steam/apps/{app}/library_hero_2x.jpg"); if (data is null) foreach (var (_, it) in await SteamStore.Items([$"{app}"])) if (SteamStore.Large(it) is { } u) data = await Get2(u); return Store(e.Id, "sharp", data, 3840, rel); }
        catch (Exception x) when (x is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { plain.TryRemove(e.Id, out _); return null; }
    }
    public Art? Get(string id) => index.GetValueOrDefault(id);

    /// <summary>Most recent requests win: if you scroll past a thousand games, the ones you stopped on load first.</summary>
    public void Want(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            if (index.TryGetValue(id, out var a) && a.Round >= Now && (a.Cover != null || a.Missed > DateTime.Now.AddDays(-7))) { if (id.StartsWith("recomp:") && a.Cover != null) Ready?.Invoke(id, a); continue; }
            if (!queued.TryAdd(id, 0)) continue;
            lock (queue) queue.Enqueue(id, -Interlocked.Increment(ref order));
            signal.Release();
        }
    }

    async Task Worker()
    {
        while (true)
        {
            await signal.WaitAsync();
            string id; lock (queue) id = queue.Dequeue();
            try
            {
                if (id.StartsWith("recomp:"))
                {
                    var a = new Art { Round = Now }; try { if (Recomp?.Invoke(id[7..]) is { } r && settings.ArtOnline) { a.Cover = Store(Util.Hash(id), "cover", r.Cover is { } c ? await Get2(c) : null, 720); a.Icon = a.Cover; } } catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException) { }
                    if (a.Cover is null) a.Missed = DateTime.Now; index[id] = a; dirty = 1; Ready?.Invoke(id, a);
                }
                else if (lib.Get(id) is { } e)
                {
                    var had = index.GetValueOrDefault(id); var a = new Art { Icon = Icon(e) ?? had?.Icon, Cover = had?.Cover, Hero = had?.Hero, Logo = had?.Logo, Round = Now };
                    try { await Find(e, a); } catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or JsonException or NotSupportedException) { Log.Warn($"art {e.Name}: {ex.Message}"); }
                    if (a.Cover is null && More != null && await More(e) is { Cover: { } box } m) try { a.Cover = Store(id, "cover", await Get2(box), 720); if (m.Hero != null) a.Hero ??= Store(id, "hero", await Get2(m.Hero), 1920); } catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException) { Log.Warn($"art {e.Name}: {ex.Message}"); }
                    if (a.Cover is null) a.Missed = DateTime.Now;
                    index[id] = a; dirty = 1; Ready?.Invoke(id, a);
                }
            }
            catch (Exception ex) { Log.Error("art " + id, ex); }
            finally { queued.TryRemove(id, out _); }
        }
    }

    /// <summary>The console a PC version came from.</summary>
    public Func<Entry, string?>? OriginOf { get; set; }
    [GeneratedRegex(@"\b(Recompiled|Recomp|Rebuilt|Decompiled|Decomp|PC Port|Port|Reforged)\b", RegexOptions.IgnoreCase)] private static partial Regex Rebuilt();
    async Task Find(Entry e, Art a)
    {
        if (e.EffectiveKind is Kind.Launcher or Kind.Emulator or Kind.App or Kind.Tool && e.SteamAppId is null) return;
        if (settings.ArtOnline) await Grid(e, a);
        if (e.Kind == Kind.Rom)
        {
            // The box it came in, then the wide artwork and logo made for its PC version. A screenshot of the game is the last resort for the backdrop.
            if (settings.ArtOnline && Console?.Invoke(e.System ?? "", e.CustomName ?? e.Name) is { } pc) { if (a.Hero is not { } h || !h.Contains("-own-") && !h.Contains("-sg") && pc.Hero != null) a.Hero = Store(e.Id, "wide", await Get2(pc.Hero), 1920) ?? a.Hero; if (pc.Logo != null) a.Logo ??= Logo(e.Id, await Get2(pc.Logo)); }
            if (settings.ArtOnline) await Libretro(e, a); if (Meta?.Invoke(e.Id) is { } own) { if (own.Cover != null) a.Cover ??= Store(e.Id, "cover", await Get2(own.Cover), 720); if (own.Hero != null) a.Hero ??= Store(e.Id, "hero", await Get2(own.Hero), 1920); } return;
        }
        if (e.Recomp is { } rid && settings.ArtOnline && Recomp?.Invoke(rid) is { } rc)
        {
            if (rc.Cover != null) a.Cover ??= Store(e.Id, "cover", await Get2(rc.Cover), 720); if (rc.Hero != null) a.Hero ??= Store(e.Id, "hero", await Get2(rc.Hero), 1920); if (rc.Logo != null) a.Logo ??= Logo(e.Id, await Get2(rc.Logo)); if (a.Cover != null) return;
        }
        if (e.Kind == Kind.Port && settings.ArtOnline && OriginOf?.Invoke(e) is { } from)
        {
            // Rebuilt by hand, or by something the catalog doesn't know: the original's box. The ribbon on it says it's the PC version.
            var plain = Rebuilt().Replace(Titles.Clean(e.CustomName ?? e.Name), "").Trim(' ', ':', '-');
            if (Console?.Invoke(from, plain) is { } pc) { if (pc.Cover != null) a.Cover ??= Store(e.Id, "cover", await Get2(pc.Cover), 720); if (pc.Hero != null) a.Hero ??= Store(e.Id, "hero", await Get2(pc.Hero), 1920); if (pc.Logo != null) a.Logo ??= Logo(e.Id, await Get2(pc.Logo)); }
            await Libretro(e, a, from, plain); return;
        }
        if (settings.ArtOnline && (Meta?.Invoke(e.Id) ?? Owned.Seeds.GetValueOrDefault(e.Id)) is { } m && (e.Source != "steam" || m.SteamId != null))
        {
            if (m.Cover != null) a.Cover ??= Store(e.Id, "cover", await Get2(m.Cover), 720); if (m.Hero != null) a.Hero ??= Store(e.Id, "hero", await Get2(m.Hero), 1920);
        }
        var app = e.SteamAppId ?? (settings.ArtOnline ? await SteamFor(e) : null);
        if (app is null) return;
        if (Stores.SteamDir is { } dir && Path.Combine(dir, "appcache", "librarycache", app) is var c && Directory.Exists(c))
        {
            string? L(string pat) => Directory.EnumerateFiles(c, pat, SearchOption.AllDirectories).FirstOrDefault();
            if (L("library_600x900*.jpg") is { } lc) a.Cover ??= Store(e.Id, "cover", await File.ReadAllBytesAsync(lc), 720);
            if (L("logo*.png") is { } ll) a.Logo ??= Logo(e.Id, await File.ReadAllBytesAsync(ll)); if (L("library_hero.jpg") is { } lh) a.Hero ??= Store(e.Id, "hero", await File.ReadAllBytesAsync(lh), 1920);
        }
        if (!settings.ArtOnline) return;
        const string cdn = "https://shared.steamstatic.com/store_item_assets/steam/apps/";
        a.Cover ??= Store(e.Id, "cover", await Get2($"{cdn}{app}/library_600x900.jpg"), 720);
        a.Hero ??= Store(e.Id, "hero", await Get2($"{cdn}{app}/library_hero.jpg"), 1920);
        a.Logo ??= Logo(e.Id, await Get2($"{cdn}{app}/logo.png"));
        if (a.Cover is null || a.Hero is null)
        {
            var d = await Net.Http.GetFromJsonAsync<JsonElement>($"https://store.steampowered.com/api/appdetails?appids={app}&filters=basic,screenshots");
            if (d.TryGetProperty(app, out var x) && x.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                if (a.Hero is null && data.TryGetProperty("screenshots", out var ss) && ss.GetArrayLength() > 0) a.Hero = Store(e.Id, "hero", await Get2(ss[0].GetProperty("path_full").GetString()!), 1920);
                if (a.Cover is null && data.TryGetProperty("header_image", out var h)) a.Cover = Store(e.Id, "cover", await Get2(h.GetString()!), 720);
            }
        }
    }

    static async Task<byte[]?> Get2(string url)
    {
        if (Path.IsPathRooted(url)) return File.Exists(url) ? await File.ReadAllBytesAsync(url) : null; if (!url.StartsWith("http")) return null;
        using var r = await Net.Http.GetAsync(url); return r.IsSuccessStatusCode ? await r.Content.ReadAsByteArrayAsync() : null;
    }

    static readonly SemaphoreSlim steamGate = new(1);
    /// <summary>The Steam page about this game: its own, the one the player picked, or the one with the same name.</summary>
    internal static async Task<string?> SteamFor(Entry e) => e.SteamAppId ?? (e.Match is { } m ? m == Matching.None ? null : m : await SteamSearch(e.CustomName ?? e.Name));
    internal static async Task<string?> SteamSearch(string name)
    {
        await steamGate.WaitAsync();
        try
        {
            var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://store.steampowered.com/api/storesearch/?cc=us&l=en&term=" + Uri.EscapeDataString(name));
            await Task.Delay(250);
            return Matching.Best(name, j.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("id").GetInt32().ToString(), i.GetProperty("name").GetString()!)));
        }
        finally { steamGate.Release(); }
    }

    // ---------- ROMs ----------
    readonly ConcurrentDictionary<string, Lazy<Task<Dictionary<string, List<string>>>>> dbs = new();
    /// <summary>One listing per system is fetched and cached, then matching happens locally. The server never sees file names it doesn't have.</summary>
    Task<Dictionary<string, List<string>>> Db(string db) => dbs.GetOrAdd(db, d => new(async () =>
    {
        var f = Path.Combine(Paths.Cache, "thumbs", d + ".txt");
        if (!File.Exists(f) || File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30))
            try
            {
                var html = await Net.Http.GetStringAsync($"https://thumbnails.libretro.com/{Uri.EscapeDataString(d)}/Named_Boxarts/");
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllLines(f, Regex.Matches(html, "href=\"([^\"]+)\\.png\"").Select(m => Uri.UnescapeDataString(m.Groups[1].Value)));
            }
            catch (Exception e) { Log.Warn($"thumbnail list {d}: {e.Message}"); if (!File.Exists(f)) { dbs.TryRemove(d, out _); return []; } }
        var map = new Dictionary<string, List<string>>();
        foreach (var n in File.ReadLines(f)) { var k = Titles.Key(n.Replace(" _ ", " & ")); // the server writes & as _
            if (!map.TryGetValue(k, out var l)) map[k] = l = []; l.Add(n); }
        return map;
    })).Value;

    async Task Libretro(Entry e, Art a, string? system = null, string? called = null)
    {
        var sys = lib.Systems.FirstOrDefault(s => s.Id == (system ?? e.System)); if (sys is null) return; called ??= e.CustomName ?? e.Name;
        var map = await Db(sys.Db); var key = Titles.Key(called);
        if (!map.TryGetValue(key, out var names))
        {
            // "Zelda - A Link to the Past" vs "The Legend of Zelda - A Link to the Past": accept a unique long suffix/prefix.
            if (key.Length < 7) return;
            var near = map.Where(kv => kv.Key.Length <= key.Length + 24 && (kv.Key.EndsWith(key) || kv.Key.StartsWith(key))).Take(3).ToList();
            if (near.Count != 1) { if (Closest(map, called) is not { } hit) return; names = hit; } else names = near[0].Value;
        }
        var stem = e.Files is { Count: > 0 } ? Path.GetFileNameWithoutExtension(e.Files[0].Path) : "";
        var best = names.OrderByDescending(n => n.Equals(stem, StringComparison.OrdinalIgnoreCase)).ThenByDescending(Titles.Preference).First();
        string U(string t) => $"https://thumbnails.libretro.com/{Uri.EscapeDataString(sys.Db)}/{t}/{Uri.EscapeDataString(best)}.png";
        a.Cover ??= Store(e.Id, "cover", await Get2(U("Named_Boxarts")), 720);
        // Another region's box beats no box, and a title screen beats an empty tile.
        foreach (var n in names.Where(n => n != best).OrderByDescending(Titles.Preference).Take(3)) if (a.Cover is null) a.Cover = Store(e.Id, "cover", await Get2($"https://thumbnails.libretro.com/{Uri.EscapeDataString(sys.Db)}/Named_Boxarts/{Uri.EscapeDataString(n)}.png"), 720);
        a.Cover ??= Store(e.Id, "cover", await Get2(U("Named_Titles")), 720); a.Hero ??= Store(e.Id, "hero", await Get2(U("Named_Snaps")), 960); a.Logo ??= Logo(e.Id, await Get2(U("Named_Logos")));
    }
    /// <summary>Same words in a different order or with a subtitle dropped. Numbers have to agree: a sequel's box is worse than none.</summary>
    internal static List<string>? Closest(Dictionary<string, List<string>> map, string name)
    {
        static HashSet<string> Words(string s) => [.. Regex.Matches(Titles.Clean(s).ToLowerInvariant().Replace("'", ""), "[a-z0-9]+").Select(m => m.Value).Where(w => w is not ("the" or "a" or "an" or "of" or "and" or "in" or "no"))];
        var want = Words(name); if (want.Count < 2) return null; var nums = want.Where(w => char.IsDigit(w[0])).ToHashSet(); (double Score, List<string> Names) best = (0, []), next = (0, []);
        foreach (var l in map.Values) { var has = Words(l[0]); if (!has.Where(w => char.IsDigit(w[0])).ToHashSet().SetEquals(nums)) continue; var same = want.Count(has.Contains); var score = same / (double)(want.Count + has.Count - same); if (score > best.Score) { next = best; best = (score, l); } else if (score > next.Score) next = (score, l); }
        return best.Score >= 0.72 && best.Score - next.Score > 0.08 ? best.Names : null;
    }

    // ---------- SteamGridDB ----------
    static readonly SemaphoreSlim gridGate = new(2);
    async Task<JsonElement?> Sgdb(string path)
    {
        await gridGate.WaitAsync();
        try { using var q = new HttpRequestMessage(HttpMethod.Get, "https://www.steamgriddb.com/api/v2/" + path); q.Headers.Authorization = new("Bearer", settings.GridKey); using var r = await Net.Http.SendAsync(q); if ((int)r.StatusCode is 401 or 403) throw new IOException("SteamGridDB didn't accept that key."); if (!r.IsSuccessStatusCode) return null; var j = await r.Content.ReadFromJsonAsync<JsonElement>(); return j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d : null; }
        finally { gridGate.Release(); }
    }
    public async Task<bool> TryKey(string key) { var was = settings.GridKey; settings.GridKey = key; try { return await Sgdb("search/autocomplete/zelda") != null; } finally { settings.GridKey = was; } }
    /// <summary>Which of its games this is: by Steam id, or by name. Several can share a name, and then the year decides.</summary>
    async Task<string?> GridId(Entry e)
    {
        if (settings.GridKey is not { Length: > 0 }) return null; if ((e.SteamAppId ?? (e.Match == Matching.None ? null : e.Match)) is { } app) return "steam/" + app;
        var name = e.CustomName ?? e.Name; if (e.Kind == Kind.Port) name = Rebuilt().Replace(Titles.Clean(name), "").Trim(' ', ':', '-');
        if (await Sgdb("search/autocomplete/" + Uri.EscapeDataString(name)) is not { } found) return null; var key = Titles.Key(name); var year = Editions.YearOf(Meta?.Invoke(e.Id)?.Released);
        var l = found.EnumerateArray().Where(g => Titles.Key(g.GetProperty("name").GetString() ?? "") == key).Select(g => (Id: g.GetProperty("id").GetInt32(), Year: g.TryGetProperty("release_date", out var d) && d.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(d.GetInt64()).Year : (int?)null)).ToList();
        return l.Count == 0 ? null : "game/" + (year is null ? l[0] : l.OrderBy(x => x.Year is { } y ? Math.Abs(y - year.Value) : 100).First()).Id;
    }
    async Task<List<(string Url, string Thumb)>> Pictures(string? game, string what)
    {
        if (game is null) return [];
        return await Sgdb(what switch { "cover" => $"grids/{game}?dimensions=600x900&types=static&nsfw=false&humor=false", "hero" => $"heroes/{game}?types=static&nsfw=false&humor=false", _ => $"logos/{game}?types=static&nsfw=false&humor=false" }) is { } d ? [.. d.EnumerateArray().Take(12).Select(x => (x.GetProperty("url").GetString()!, x.TryGetProperty("thumb", out var t) ? t.GetString()! : x.GetProperty("url").GetString()!))] : [];
    }
    /// <summary>Its pictures replace any others, except the ones the player chose.</summary>
    async Task Grid(Entry e, Art a)
    {
        if (settings.GridKey is not { Length: > 0 }) return; static bool Own(string? f) => f?.Contains("-own-") == true;
        try
        {
            if (await GridId(e) is not { } g) return;
            if (!Own(a.Cover) && await Pictures(g, "cover") is [var c, ..]) a.Cover = Store(e.Id, "cover-sg", await Get2(c.Url), 720) ?? a.Cover;
            if (!Own(a.Hero) && await Pictures(g, "hero") is [var h, ..]) a.Hero = Store(e.Id, "hero-sg", await Get2(h.Url), 1920) ?? a.Hero;
            if (!Own(a.Logo) && await Pictures(g, "logo") is [var l, ..]) a.Logo = Logo(e.Id, await Get2(l.Url), "logo-sg") ?? a.Logo;
        }
        catch (Exception x) when (x is IOException or HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("SteamGridDB: " + x.Message); }
    }

    // ---------- images ----------
    /// <summary>Kept as PNG so it stays see-through. Pictures with a solid background aren't logos.</summary>
    static string? Logo(string id, byte[]? data, string what = "logo")
    {
        if (data is null || data.Length < 200) return null;
        try
        {
            using var ms = new MemoryStream(data); BitmapSource src = new FormatConvertedBitmap(BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0); var k = Math.Min(1.0, 800.0 / Math.Max(src.PixelWidth, src.PixelHeight)); if (k < 1) src = new TransformedBitmap(src, new ScaleTransform(k, k));
            var buf = new byte[src.PixelWidth * 4 * src.PixelHeight]; src.CopyPixels(buf, src.PixelWidth * 4, 0); var clear = 0; for (var i = 3; i < buf.Length; i += 4) if (buf[i] < 20) clear++; if (clear < buf.Length / 4 / 20) return null;
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(src)); return Write(id, what, "png", enc);
        }
        catch (Exception e) { Log.Warn($"logo {id}: {e.Message}"); return null; }
    }
    static string? Store(string id, string what, byte[]? data, int maxSide, string? rel = null)
    {
        if (data is null || data.Length < 200) return null;
        try
        {
            using var ms = new MemoryStream(data);
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var k = Math.Min(1.0, maxSide / (double)Math.Max(frame.PixelWidth, frame.PixelHeight));
            BitmapSource src = k < 1 ? new TransformedBitmap(frame, new ScaleTransform(k, k)) : frame;
            if (src.Format != PixelFormats.Bgr24) src = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0);
            var enc = new JpegBitmapEncoder { QualityLevel = 88 }; enc.Frames.Add(BitmapFrame.Create(src));
            return Write(id, what, "jpg", enc, rel);
        }
        catch (Exception e) { Log.Warn($"image {id} {what}: {e.Message}"); return null; }
    }
    static string Write(string id, string what, string ext, BitmapEncoder enc, string? rel = null)
    {
        rel ??= $"{id[..2]}/{id}-{what}{(renewed.TryGetValue(id, out var r) && what.Split('-')[0] is "cover" or "hero" or "logo" or "wide" && !what.Contains("-own-") ? "-" + r : "")}.{ext}"; var path = Path.Combine(Paths.Art, rel); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var o = File.Create(path); enc.Save(o); return rel;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int flags, out nint hbm); }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, Stride; public short Planes, Bpp; public nint Bits; }
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string p, nint bc, in Guid iid, out IShellItemImageFactory f);
    [DllImport("gdi32")] static extern int GetObject(nint h, int n, out BITMAP b);
    [DllImport("gdi32")] static extern bool DeleteObject(nint h);

    static string? Icon(Entry e)
    {
        try
        {
            if (e.LocalArt is { } la && File.Exists(la)) { var enc0 = new PngBitmapEncoder(); enc0.Frames.Add(BitmapFrame.Create(new Uri(la), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)); return Write(e.Id, "icon", "png", enc0); }
            var target = e.Launch.Type switch { "exe" => e.Launch.Target, "aumid" => @"shell:AppsFolder\" + e.Launch.Target, _ => null };
            if (target is null) return null;
            SHCreateItemFromParsingName(target, 0, typeof(IShellItemImageFactory).GUID, out var f);
            // Old programs only have a small icon, which the shell centres in a big empty frame. Ask again at its real size.
            return Render(e, f, 256) ?? Render(e, f, 48);
        }
        catch { return null; }
    }
    static string? Render(Entry e, IShellItemImageFactory f, int side)
    {
        {
            if (f.GetImage(new SIZE { W = side, H = side }, 4 /* icon only */, out var hbm) != 0) return null;
            try
            {
                GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var b); if (b.Bpp != 32 || b.Bits == 0) return null;
                var buf = new byte[b.Stride * b.Height]; Marshal.Copy(b.Bits, buf, 0, buf.Length);
                if (side > 48)
                {
                    var solid = false; int lo = b.Width / 10, hi = b.Width * 3 / 10;
                    for (var y = lo; y < b.Height - lo && !solid; y++) for (var x = lo; x < b.Width - lo; x++) if ((x < hi || x >= b.Width - hi || y < hi || y >= b.Height - hi) && buf[y * b.Stride + x * 4 + 3] > 24) { solid = true; break; }
                    if (!solid) return null;
                }
                // Shell DIBs are bottom-up.
                var flip = new byte[buf.Length]; for (var y = 0; y < b.Height; y++) Array.Copy(buf, y * b.Stride, flip, (b.Height - 1 - y) * b.Stride, b.Stride);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Pbgra32, null, flip, b.Stride)));
                return Write(e.Id, "icon", "png", enc);
            }
            finally { DeleteObject(hbm); }
        }
    }
}
