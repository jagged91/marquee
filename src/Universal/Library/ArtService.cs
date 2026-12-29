using System.Collections.Concurrent;
using System.IO;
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
    /// <summary>When we last came up empty, so misses are retried weekly instead of on every scroll.</summary>
    public DateTime? Missed { get; set; }
}

/// <summary>
/// Finds artwork without API keys: Steam's local cache and CDN for PC games, the libretro thumbnail server for ROMs,
/// and the program's own icon for everything else. Work is driven by what's on screen.
/// </summary>
internal sealed class ArtService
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
    /// <summary>A picture the player chose. Finding artwork again never replaces it.</summary>
    public async Task Use(string id, string what, string from)
    {
        var data = File.Exists(from) ? await File.ReadAllBytesAsync(from) : Uri.TryCreate(from, UriKind.Absolute, out var u) && u.Scheme == "https" ? await Get2(from) : null;
        var rel = Store(id, $"{what}-own-{DateTime.Now:yyMMddHHmmss}", data, what == "hero" ? 1920 : 720) ?? throw new IOException("That picture couldn't be read.");
        var a = index.GetValueOrDefault(id) ?? new(); var n = new Art { Cover = what == "cover" ? rel : a.Cover, Hero = what == "hero" ? rel : a.Hero, Icon = a.Icon }; index[id] = n; dirty = 1; Flush(); Ready?.Invoke(id, n);
    }
    public void Forget(string id) { index.TryRemove(id, out _); dirty = 1; Want([id]); }
    /// <summary>Other pictures that might suit: from Steam, or libretro for ROMs.</summary>
    public async Task<List<object>> Options(Entry e, string what)
    {
        var l = new List<object>(); void Add(string? u, string from) { if (u != null) l.Add(new { url = u, from }); }
        if (e.Kind == Kind.Rom)
        {
            if (lib.Systems.FirstOrDefault(s => s.Id == e.System) is not { } sys) return l; var map = await Db(sys.Db); var key = Titles.Key(e.CustomName ?? e.Name);
            foreach (var n in map.Where(k => k.Key == key || key.Length > 6 && (k.Key.StartsWith(key) || k.Key.EndsWith(key))).SelectMany(k => k.Value).Take(8)) foreach (var t in what == "cover" ? ["Named_Boxarts", "Named_Titles"] : new[] { "Named_Snaps", "Named_Titles" }) Add($"https://thumbnails.libretro.com/{Uri.EscapeDataString(sys.Db)}/{t}/{Uri.EscapeDataString(n)}.png", n);
            return l;
        }
        if (Meta?.Invoke(e.Id) is { } m) { Add(what == "cover" ? m.Cover : m.Hero, m.From ?? "Store"); if (what == "hero") foreach (var s in m.Shots ?? []) Add(s, "Screenshot"); }
        var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://store.steampowered.com/api/storesearch/?cc=us&l=en&term=" + Uri.EscapeDataString(e.CustomName ?? e.Name));
        var ids = j.GetProperty("items").EnumerateArray().Take(6).Select(i => i.GetProperty("id").GetInt32().ToString()).ToList(); if (ids.Count == 0) return l;
        foreach (var (id, it) in await SteamStore.Items(ids)) { var x = await SteamStore.Read(id, it); var n = it.GetProperty("name").GetString()!; Add(what == "cover" ? x.Cover : x.Hero, n); if (what == "hero") foreach (var s in (x.Shots ?? []).Take(3)) Add(s, n); }
        return l;
    }
    /// <summary>Copies remote pictures into the cache so the interface never has to load anything from the internet itself.</summary>
    public static async Task<List<string?>> Local(IEnumerable<string> urls, int side = 960) => [.. await Task.WhenAll(urls.Select(async u =>
    {
        var id = Util.Hash(u); var rel = $"web/{id[..2]}/{id}-{side}.jpg"; if (File.Exists(Path.Combine(Paths.Art, rel))) return rel;
        try { return Store("web/" + id[..2] + "/" + id, side.ToString(), await Get2(u), side, rel); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { return null; }
    }))];
    public void Flush() { if (Interlocked.Exchange(ref dirty, 0) == 1) try { Json.Save(IndexPath, new Dictionary<string, Art>(index)); } catch (Exception e) { Log.Warn("art index: " + e.Message); } }
    public Art? Get(string id) => index.GetValueOrDefault(id);

    /// <summary>Most recent requests win: if you scroll past a thousand games, the ones you stopped on load first.</summary>
    public void Want(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            if (index.TryGetValue(id, out var a) && (a.Cover != null || a.Missed > DateTime.Now.AddDays(-7))) continue;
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
                if (lib.Get(id) is { } e)
                {
                    var a = new Art { Icon = Icon(e) };
                    try { await Find(e, a); } catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or JsonException or NotSupportedException) { Log.Warn($"art {e.Name}: {ex.Message}"); }
                    if (a.Cover is null) a.Missed = DateTime.Now;
                    index[id] = a; dirty = 1; Ready?.Invoke(id, a);
                }
            }
            catch (Exception ex) { Log.Error("art " + id, ex); }
            finally { queued.TryRemove(id, out _); }
        }
    }

    async Task Find(Entry e, Art a)
    {
        if (e.EffectiveKind is Kind.Launcher or Kind.Emulator or Kind.App or Kind.Tool && e.SteamAppId is null) return;
        if (e.Kind == Kind.Rom)
        {
            if (settings.ArtOnline) await Libretro(e, a); if (Meta?.Invoke(e.Id) is { } own) { if (own.Cover != null) a.Cover ??= Store(e.Id, "cover", await Get2(own.Cover), 720); if (own.Hero != null) a.Hero ??= Store(e.Id, "hero", await Get2(own.Hero), 1920); } return;
        }
        if (settings.ArtOnline && (Meta?.Invoke(e.Id) ?? Owned.Seeds.GetValueOrDefault(e.Id)) is { } m && (e.Source != "steam" || m.SteamId != null))
        {
            if (m.Cover != null) a.Cover = Store(e.Id, "cover", await Get2(m.Cover), 720); if (m.Hero != null) a.Hero = Store(e.Id, "hero", await Get2(m.Hero), 1920);
            if (a.Cover != null && a.Hero != null) return;
        }
        var app = e.SteamAppId;
        if (app is null && settings.ArtOnline) app = await SteamSearch(e.CustomName ?? e.Name);
        if (app is null) return;
        if (Stores.SteamDir is { } dir && Path.Combine(dir, "appcache", "librarycache", app) is var c && Directory.Exists(c))
        {
            string? L(string pat) => Directory.EnumerateFiles(c, pat, SearchOption.AllDirectories).FirstOrDefault();
            if (L("library_600x900*.jpg") is { } lc) a.Cover = Store(e.Id, "cover", await File.ReadAllBytesAsync(lc), 720);
            if (L("library_hero.jpg") is { } lh) a.Hero = Store(e.Id, "hero", await File.ReadAllBytesAsync(lh), 1920);
        }
        if (!settings.ArtOnline) return;
        const string cdn = "https://shared.steamstatic.com/store_item_assets/steam/apps/";
        a.Cover ??= Store(e.Id, "cover", await Get2($"{cdn}{app}/library_600x900.jpg"), 720);
        a.Hero ??= Store(e.Id, "hero", await Get2($"{cdn}{app}/library_hero.jpg"), 1920);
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
    internal static async Task<string?> SteamSearch(string name)
    {
        await steamGate.WaitAsync();
        try
        {
            var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://store.steampowered.com/api/storesearch/?cc=us&l=en&term=" + Uri.EscapeDataString(name));
            await Task.Delay(250);
            var want = Titles.Key(name); var items = j.GetProperty("items").EnumerateArray().Select(i => (Id: i.GetProperty("id").GetInt32().ToString(), Key: Titles.Key(i.GetProperty("name").GetString()!))).ToList();
            // Only near-exact matches: wrong box art is worse than a clean generated tile.
            return items.FirstOrDefault(i => i.Key == want).Id ?? (want.Length >= 8 ? items.FirstOrDefault(i => (i.Key.StartsWith(want) || want.StartsWith(i.Key)) && Math.Abs(i.Key.Length - want.Length) <= 18 && i.Key.Length >= 8).Id : null);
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

    async Task Libretro(Entry e, Art a)
    {
        var sys = lib.Systems.FirstOrDefault(s => s.Id == e.System); if (sys is null) return;
        var map = await Db(sys.Db); var key = Titles.Key(e.CustomName ?? e.Name);
        if (!map.TryGetValue(key, out var names))
        {
            // "Zelda - A Link to the Past" vs "The Legend of Zelda - A Link to the Past": accept a unique long suffix/prefix.
            if (key.Length < 7) return;
            var near = map.Where(kv => kv.Key.Length <= key.Length + 24 && (kv.Key.EndsWith(key) || kv.Key.StartsWith(key))).Take(3).ToList();
            if (near.Count != 1) return; names = near[0].Value;
        }
        var stem = e.Files is { Count: > 0 } ? Path.GetFileNameWithoutExtension(e.Files[0].Path) : "";
        var best = names.OrderByDescending(n => n.Equals(stem, StringComparison.OrdinalIgnoreCase)).ThenByDescending(Titles.Preference).First();
        string U(string t) => $"https://thumbnails.libretro.com/{Uri.EscapeDataString(sys.Db)}/{t}/{Uri.EscapeDataString(best)}.png";
        a.Cover = Store(e.Id, "cover", await Get2(U("Named_Boxarts")), 640);
        a.Hero = Store(e.Id, "hero", await Get2(U("Named_Snaps")), 960);
    }

    // ---------- images ----------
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
        rel ??= $"{id[..2]}/{id}-{what}.{ext}"; var path = Path.Combine(Paths.Art, rel); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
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
