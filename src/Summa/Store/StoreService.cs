using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace Summa.Store;

internal sealed class CatalogItem
{
    public string Id { get; set; } = ""; public string Repo { get; set; } = ""; public string Name { get; set; } = ""; public string Kind { get; set; } = "game"; public string About { get; set; } = "";
    public List<string>? Systems { get; set; } public string? Asset { get; set; } public string? Url { get; set; } /// <summary>For projects that announce versions on their own site instead of GitHub.</summary>
    public string? Feed { get; set; } public List<string>? Extra { get; set; } public string? Exe { get; set; }
    public Dictionary<string, string>? Files { get; set; } public string? Needs { get; set; } public string? Args { get; set; } public string? Icon { get; set; } public string? Shot { get; set; } public int Players { get; set; } public bool Prerelease { get; set; } public bool Featured { get; set; }
    /// <summary>Homebrew is one file, pinned: its size, its Git checksum, who made it and the license that lets it be shared.</summary>
    public long Size { get; set; } public string? Blob { get; set; } public string? By { get; set; } public string? License { get; set; } public string? Page { get; set; }
}
/// <summary>The store's list, data/store.json. The one on GitHub is used when it's newer than the one that came with this version.</summary>
internal sealed class StoreList
{
    public int Format { get; set; } public int Version { get; set; } public List<CatalogItem> Items { get; set; } = [];
    public const int Known = 1;
    /// <summary>Only what this version understands and is willing to install.</summary>
    public static StoreList? Read(string text)
    {
        StoreList? l; try { l = JsonSerializer.Deserialize<StoreList>(text, Json.Opt); } catch (JsonException) { return null; }
        if (l is null || l.Format != Known) return null; l.Items = [.. l.Items.Where(Fine).DistinctBy(i => i.Repo, StringComparer.OrdinalIgnoreCase)]; return l;
    }
    static bool Fine(CatalogItem i)
    {
        static bool Web(string? u) => u is null || u.StartsWith("https://", StringComparison.Ordinal); var pic = i.Shot is null || Web(i.Shot) || Regex.IsMatch(i.Shot, @"^[a-z0-9-]+\.(jpg|png)$");
        if (i.Id.Length == 0 || i.Name.Length == 0 || Policy.Blocks(i.Repo, i.About) || i.Systems?.Any(Policy.HandsOff) == true || !Web(i.Url) || !Web(i.Icon) || !Web(i.Page) || !pic || i.Extra?.Any(u => !Web(u)) == true) return false;
        return i.Kind switch { "game" or "app" => StoreService.ParseRepo(i.Repo) == i.Repo, Homebrew => i.Repo == Homebrew + ":" + i.Repo[(i.Repo.IndexOf(':') + 1)..] && Regex.IsMatch(i.Repo, "^homebrew:[a-z0-9-]+$") && i.Systems is [_] && i.Size is > 0 and < 128 << 20 && i.Blob is { Length: 40 } && i.Url?.StartsWith("https://raw.githubusercontent.com/", StringComparison.Ordinal) == true, _ => false };
    }
    public const string Homebrew = "homebrew";
}
internal sealed record Asset(string Name, string Url, long Size, string? Digest);
internal sealed record Release(string Tag, string Name, string Notes, DateTime Date, List<Asset> Assets, bool Prerelease);
internal sealed class Installed { public string Repo { get; set; } = ""; public string Tag { get; set; } = ""; public string Dir { get; set; } = ""; public string? EntryId { get; set; } public string Name { get; set; } = ""; public DateTime ReleaseDate { get; set; } public string? Asset { get; set; } }
internal sealed class Job { public string Repo { get; set; } = ""; public string Name { get; set; } = ""; public string Stage { get; set; } = "queued"; public long Done { get; set; } public long Total { get; set; } public string? Error { get; set; } public string? EntryId { get; set; }
    /// <summary>What a setup step says it's doing, and the input it turned away.</summary>
    public string? Note { get; set; } public string? Input { get; set; }
    /// <summary>One of Summa's own emulators. Those come by themselves when a game needs them, so there's nothing to tell unless it goes wrong.</summary>
    public bool Quiet { get; set; } }

/// <summary>Installs software straight from its developers' GitHub releases: pick the Windows build, verify, unpack, configure, add to the library.</summary>
internal sealed class StoreService
{
    readonly LibraryService lib; readonly Settings settings; readonly Launcher launcher;
    readonly ConcurrentDictionary<string, Job> jobs = new(StringComparer.OrdinalIgnoreCase); readonly ConcurrentDictionary<string, CancellationTokenSource> cancels = new(StringComparer.OrdinalIgnoreCase);
    readonly List<Installed> installed; readonly SemaphoreSlim two = new(2);
    static string DbPath => Path.Combine(Paths.Data, "installed.json");
    public static string AppsDir => Path.Combine(Paths.Data, "apps");
    /// <summary>Emulators and the like, which come with Summa, and then everything in the store's own list.</summary>
    public List<CatalogItem> Catalog { get; private set; }
    readonly List<CatalogItem> own; int listed; static string ListPath => Path.Combine(Paths.Cache, "store.json");
    /// <summary>Something new from the store is in the library.</summary>
    public Action<Entry, CatalogItem>? Arrived; public event Action? Restocked;
    public event Action<Job>? JobChanged;
    public string? RepoOf(string entryId) { lock (installed) return installed.FirstOrDefault(i => i.EntryId == entryId)?.Repo; }
    public IEnumerable<Job> Jobs => jobs.Values; public List<Installed> InstalledList { get { lock (installed) return [.. installed]; } }

    public StoreService(LibraryService l, Launcher la, Settings s)
    {
        lib = l; launcher = la; settings = s;
        l.Supplied = s => Best(s) != null; own = Json.Load<List<CatalogItem>>(Paths.Bundled("catalog.json")) ?? []; Catalog = own; foreach (var f in new[] { Paths.Bundled("store.json"), ListPath }) if (File.Exists(f) && StoreList.Read(File.ReadAllText(f)) is { } x) Stock(x); installed = Json.Load<List<Installed>>(DbPath) ?? [];
    }

    bool Stock(StoreList l) { if (l.Version <= listed || l.Items.Count == 0) return false; listed = l.Version; Catalog = [.. own, .. l.Items]; return true; }
    /// <summary>Looks once a day for a newer list, so the store grows without a new version of Summa.</summary>
    public async Task Restock()
    {
        try
        {
            if (File.Exists(ListPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ListPath) < TimeSpan.FromHours(20)) return;
            using var r = await Net.Http.GetAsync($"https://raw.githubusercontent.com/{Home}/main/data/store.json"); if (!r.IsSuccessStatusCode) return;
            var text = await r.Content.ReadAsStringAsync(); if (StoreList.Read(text) is not { } l) return;
            Directory.CreateDirectory(Paths.Cache); await File.WriteAllTextAsync(ListPath, text); if (Stock(l)) { Log.Info($"store list {l.Version}, {l.Items.Count} items"); Restocked?.Invoke(); }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { Log.Warn("store list: " + e.Message); }
    }

    // ---------- GitHub ----------
    /// <summary>Set while the player is asking for updates, so saved answers are checked again. GitHub doesn't count the ones that haven't changed.</summary>
    static readonly AsyncLocal<bool> askNow = new();
    public static async Task<T> Now<T>(Func<Task<T>> ask) { askNow.Value = true; try { return await ask(); } finally { askNow.Value = false; } }
    sealed class Cached { public string? ETag { get; set; } public string Body { get; set; } = ""; public DateTime At { get; set; } }
    /// <summary>GitHub allows 60 anonymous calls an hour. Fresh answers are reused, and conditional requests that return 304 are free.</summary>
    static async Task<JsonElement> Api(string path, TimeSpan fresh)
    {
        if (askNow.Value && fresh > TimeSpan.FromMinutes(1)) fresh = TimeSpan.FromMinutes(1);
        var f = Path.Combine(Paths.Cache, "github", Util.Hash(path) + ".json"); var c = Json.Load<Cached>(f);
        if (c != null && DateTime.UtcNow - c.At < fresh) return JsonDocument.Parse(c.Body).RootElement;
        using var q = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/" + path);
        q.Headers.Accept.ParseAdd("application/vnd.github+json"); if (c?.ETag is { } tag) q.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(tag));
        HttpResponseMessage r;
        try { r = await Net.Http.SendAsync(q); } catch (HttpRequestException) when (c != null) { return JsonDocument.Parse(c.Body).RootElement; }
        using (r)
        {
            if (r.StatusCode == HttpStatusCode.NotModified && c != null) { c.At = DateTime.UtcNow; Json.Save(f, c); return JsonDocument.Parse(c.Body).RootElement; }
            if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                if (c != null) return JsonDocument.Parse(c.Body).RootElement;
                var at = r.Headers.TryGetValues("X-RateLimit-Reset", out var v) && long.TryParse(v.First(), out var u) ? DateTimeOffset.FromUnixTimeSeconds(u).LocalDateTime.ToShortTimeString() : "later";
                throw new IOException($"GitHub's hourly limit for anonymous requests is used up. Try again after {at}.");
            }
            if (r.StatusCode == HttpStatusCode.NotFound) throw new IOException(NotThere);
            if (r.StatusCode == HttpStatusCode.UnavailableForLegalReasons) throw new IOException("GitHub has taken this project down for legal reasons.");
            r.EnsureSuccessStatusCode();
            var body = await r.Content.ReadAsStringAsync(); Json.Save(f, new Cached { ETag = r.Headers.ETag?.ToString(), Body = body, At = DateTime.UtcNow });
            return JsonDocument.Parse(body).RootElement;
        }
    }

    static readonly Regex RepoRx = new(@"^(?:https?://(?:www\.)?github\.com/)?([A-Za-z0-9-]+/[A-Za-z0-9._-]+?)(?:\.git)?/?(?:[#?].*|/(?:releases|tree|blob|issues).*)?$");
    public static string? ParseRepo(string s) => RepoRx.Match(s.Trim()) is { Success: true } m && !m.Groups[1].Value.EndsWith("..") ? m.Groups[1].Value : null;

    public async Task<object> Search(string q)
    {
        if (ParseRepo(q) is { } direct) { Policy.Check(direct, null); var one = await Api("repos/" + direct, TimeSpan.FromHours(6)); Policy.Check(direct, About(one)); return new[] { Shape(one) }; }
        var r = await Api("search/repositories?per_page=30&q=" + Uri.EscapeDataString(q + " in:name,description,topics archived:false"), TimeSpan.FromHours(1));
        return r.GetProperty("items").EnumerateArray().Where(Allowed).Select(Shape).ToList();
    }
    static readonly Dictionary<string, string> Shelves = new() { ["recomp"] = "topic:recompilation stars:>40", ["decomp"] = "topic:decompilation topic:game stars:>60", ["emulators"] = "topic:emulator topic:windows stars:>200", ["opengames"] = "topic:open-source-game stars:>150", ["engines"] = "topic:game-engine-recreation stars:>50" };
    async Task<IEnumerable<JsonElement>> Found(string q) => (await Api("search/repositories?sort=stars&per_page=30&q=" + Uri.EscapeDataString(q + " archived:false"), TimeSpan.FromHours(24))).GetProperty("items").EnumerateArray();
    public async Task<object> Shelf(string id) => (await Found(Shelves[id])).Where(r => !r.GetProperty("name").GetString()!.StartsWith("awesome", StringComparison.OrdinalIgnoreCase)).Where(Allowed).Select(Shape).ToList();
    static string? About(JsonElement r) => r.TryGetProperty("description", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    /// <summary>Whether the recomp list knows a project as one that isn't offered, for names that don't say.</summary>
    public Func<string, bool>? Unlisted { get; set; }
    bool Allowed(JsonElement r) { var n = r.GetProperty("full_name").GetString()!; return !Policy.Blocks(n, About(r)) && !Policy.Unlisted(n, About(r)) && Unlisted?.Invoke(n) != true; }
    static object Shape(JsonElement r)
    {
        string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new { repo = S("full_name"), name = S("name"), about = S("description"), stars = r.GetProperty("stargazers_count").GetInt32(), avatar = r.GetProperty("owner").TryGetProperty("avatar_url", out var a) ? a.GetString() : null, license = r.TryGetProperty("license", out var l) && l.ValueKind == JsonValueKind.Object ? l.GetProperty("spdx_id").GetString() : null, pushed = S("pushed_at"), language = S("language") };
    }

    public async Task<List<Release>> Releases(string repo) => [.. (await Api($"repos/{repo}/releases?per_page=30", TimeSpan.FromHours(1))).EnumerateArray().Where(r => !r.GetProperty("draft").GetBoolean()).Select(Read)];
    static Release Read(JsonElement r) => new(r.GetProperty("tag_name").GetString()!, r.GetProperty("name").GetString() ?? "", r.GetProperty("body").GetString() ?? "", (r.TryGetProperty("published_at", out var d) && d.ValueKind == JsonValueKind.String ? d.GetDateTime() : default),
        [.. r.GetProperty("assets").EnumerateArray().Select(x => new Asset(x.GetProperty("name").GetString()!, x.GetProperty("browser_download_url").GetString()!, x.GetProperty("size").GetInt64(), x.TryGetProperty("digest", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null))], r.GetProperty("prerelease").GetBoolean());
    public async Task<Release?> Latest(string repo, bool prerelease = false)
    {
        if (Item(repo)?.Feed is { } feed) return await Announced(feed);
        var a = await Api($"repos/{repo}/releases?per_page=8", TimeSpan.FromHours(3));
        var all = a.EnumerateArray().Where(r => !r.GetProperty("draft").GetBoolean()).Select(r => new Release(r.GetProperty("tag_name").GetString()!, r.GetProperty("name").GetString() ?? "", r.GetProperty("body").GetString() ?? "", (r.TryGetProperty("published_at", out var d) && d.ValueKind == JsonValueKind.String ? d.GetDateTime() : default),
            [.. r.GetProperty("assets").EnumerateArray().Select(x => new Asset(x.GetProperty("name").GetString()!, x.GetProperty("browser_download_url").GetString()!, x.GetProperty("size").GetInt64(), x.TryGetProperty("digest", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null))], r.GetProperty("prerelease").GetBoolean())).ToList();
        if (prerelease || all.FirstOrDefault(r => !r.Prerelease) is not { } stable) { if (prerelease || all.Count == 0) return all.FirstOrDefault(); }
        else return stable;
        // Nothing but test versions lately. The finished one is further back, unless the project has never made one.
        try { return Read(await Api($"repos/{repo}/releases/latest", TimeSpan.FromHours(3))); } catch (IOException e) when (e.Message == NotThere) { return all[0]; }
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, Release R)> announced = new();
    /// <summary>Dolphin's own list of versions, which its updater reads too.</summary>
    static async Task<Release?> Announced(string feed)
    {
        if (announced.TryGetValue(feed, out var had) && DateTime.UtcNow - had.At < (askNow.Value ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(3))) return had.R;
        var r = ReadFeed(await Net.Http.GetStringAsync(feed)); announced[feed] = (DateTime.UtcNow, r); return r;
    }
    internal static Release ReadFeed(string text)
    {
        var j = JsonDocument.Parse(text).RootElement; var v = j.GetProperty("shortrev").GetString()!;
        return new(v, v, "", j.GetProperty("date").GetDateTime(), [.. j.GetProperty("artifacts").EnumerateArray().Select(a => a.GetProperty("url").GetString()!).Where(u => u.StartsWith("https://")).Select(u => new Asset(Path.GetFileName(new Uri(u).LocalPath), u, 0, null))], false);
    }
    const string NotThere = "GitHub has no public project with that name.";

    // ---------- choosing a download ----------
    internal static readonly Regex Never = new(@"arm64|aarch64|-dbg-|debug|\.pdb|symbols|source", RegexOptions.IgnoreCase);
    static readonly Regex OtherOs = new(@"linux|ubuntu|debian|fedora|macos|osx|darwin|apple|android|ios|switch|vita|wiiu|webos|freebsd|flatpak|appimage|\.dmg|\.deb|\.rpm|\.apk|\.tar\.|\.sha|\.sig|\.asc|\.txt|\.json|\.ya?ml|\.blockmap|\.zsync|\.jar|libretro", RegexOptions.IgnoreCase);
    static readonly string[] Types = [".zip", ".7z", ".exe", ".msi", ".rar"];
    internal static Asset? Choose(IEnumerable<Asset> assets, string? rx)
    {
        var ok = assets.Where(a => !Never.IsMatch(a.Name) && Types.Any(t => a.Name.EndsWith(t, StringComparison.OrdinalIgnoreCase))).ToList();
        if (rx != null) return ok.FirstOrDefault(a => Regex.IsMatch(a.Name, rx, RegexOptions.IgnoreCase));
        return ok.Where(a => !OtherOs.IsMatch(a.Name)).Select(a =>
        {
            var n = a.Name.ToLowerInvariant(); var s = 0;
            if (Regex.IsMatch(n, "win")) s += 30; if (Regex.IsMatch(n, "x64|x86_64|amd64|win64|64bit|64-bit")) s += 15; if (Regex.IsMatch(n, "win32|x86(?!_64)|32bit|i686") && !n.Contains("x64")) s -= 10;
            if (n.Contains("portable")) s += 12; if (n.EndsWith(".zip") || n.EndsWith(".7z")) s += 8; if (n.EndsWith(".msi")) s -= 4; if (Regex.IsMatch(n, "setup|installer")) s -= 3; if (Regex.IsMatch(n, "server|sdk|devel|headers|tools|patch|update")) s -= 20;
            return (a, s);
        }).Where(x => x.s > 0 || x.a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).OrderByDescending(x => x.s).ThenByDescending(x => x.a.Size).Select(x => x.a).FirstOrDefault();
    }

    public async Task<object> Details(string repo)
    {
        var item = Item(repo);
        if (item is { Kind: StoreList.Homebrew }) return new { info = new { repo, name = item.Name, about = item.About, stars = 0, license = item.License }, item, release = new { Tag = "", Name = "", Date = default(DateTime), notes = "" }, asset = new Asset(Path.GetFileName(item.Url!), item.Url!, item.Size, item.Blob), choices = Array.Empty<Asset>() };
        Policy.Check(repo, null); var raw = await Api("repos/" + repo, TimeSpan.FromHours(12)); Policy.Check(repo, About(raw)); var info = Shape(raw);
        var rel = await Latest(repo, item?.Prerelease == true); Asset? a = null;
        if (rel != null) a = item?.Url != null ? new(Path.GetFileName(Fill(item.Url, rel.Tag)), Fill(item.Url, rel.Tag), 0, null) : Choose(rel.Assets, item?.Asset);
        return new { info, item, release = rel is null ? null : new { rel.Tag, rel.Name, rel.Date, notes = rel.Notes.Length > 6000 ? rel.Notes[..6000] : rel.Notes }, asset = a, choices = rel?.Assets.Where(x => Types.Any(t => x.Name.EndsWith(t, StringComparison.OrdinalIgnoreCase)) && !Never.IsMatch(x.Name)).Take(20) };
    }
    static string Fill(string url, string tag) => url.Replace("{version}", tag.TrimStart('v')).Replace("{tag}", tag);

    /// <summary>What's installed and still there. Its folder can be deleted by hand.</summary>
    public List<Installed> Here => [.. InstalledList.Where(i => i.Dir.Length == 0 || Directory.Exists(i.Dir))];
    /// <summary>A later release with a download like the one that's installed. Never an older one, and never a test version in place of a finished one.</summary>
    public async Task<(Release R, Asset A)?> Newer(Installed i)
    {
        var item = Item(i.Repo); if (await Latest(i.Repo, item?.Prerelease == true) is not { } r || r.Date <= i.ReleaseDate.AddMinutes(1)) return null;
        return Pick(r, item, i.Asset) is { } a ? (r, a) : null;
    }
    static Asset? Pick(Release r, CatalogItem? item, string? was)
    {
        if (item?.Url != null) { var u = Fill(item.Url, r.Tag); return new(Path.GetFileName(new Uri(u).LocalPath), u, 0, null); }
        return Like(r.Assets, was) ?? Choose(r.Assets, item?.Asset);
    }
    /// <summary>The same download from another release: only version numbers in its name differ.</summary>
    internal static Asset? Like(IEnumerable<Asset> assets, string? was) => was is null ? null : assets.FirstOrDefault(a => Fit.Shape(a.Name) == Fit.Shape(was));

    public async Task<List<object>> Updates()
    {
        var list = new List<object>();
        foreach (var i in Here.Where(i => ParseRepo(i.Repo) != null))
            try { if (await Newer(i) is { } n) list.Add(new { i.Repo, i.Name, from = i.Tag, to = n.R.Tag }); }
            catch (Exception e) { Log.Warn($"update check {i.Repo}: {e.Message}"); }
        return list;
    }

    /// <summary>
    /// The emulators Summa looks after by itself: the best one for each system. They aren't in the store. One arrives when a
    /// game first needs it, which keeps Summa small and each of them current.
    /// </summary>
    public IEnumerable<(CatalogItem Item, List<string> Systems)> Engines() =>
        lib.Systems.Select(s => (s.Id, Best: Best(s.Id))).Where(x => x.Best != null).GroupBy(x => x.Best!).Select(g => (g.Key, g.Select(x => x.Id).ToList()));
    public CatalogItem? Item(string repo) => Catalog.FirstOrDefault(c => c.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));

    /// <summary>What to install when a game has nothing to run on: RetroArch where it's good at the system, otherwise the first emulator in the system's own ranking.</summary>
    public CatalogItem? Best(string system)
    {
        if (Policy.HandsOff(system) || lib.Systems.FirstOrDefault(s => s.Id == system) is not { } def) return null;
        var fits = Catalog.Where(c => c.Kind == "emulator" && (c.Systems?.Contains(system) == true || c.Id == "retroarch" && def.Cores.Count > 0)).ToList();
        return fits.OrderBy(c => Emulation.Backends.Supported.Contains(c.Id) && c.Systems?.Contains(system) == true ? 0 : 1).ThenBy(c => c.Id == "retroarch" ? 0 : 1).ThenBy(c => def.Emulators.IndexOf(c.Id) is >= 0 and var i ? i : 99).FirstOrDefault();
    }

    public const string Home = "jagged91/summa";
    /// <summary>A newer version of Summa itself, if there is one.</summary>
    public async Task<Release?> Newer() => await Latest(Home) is { } r && System.Version.TryParse(r.Tag.TrimStart('v'), out var v) && v > new System.Version(typeof(StoreService).Assembly.GetName().Version!.ToString(3)) ? r : null;
    /// <summary>Downloads and unpacks the new version, ready to take this one's place. It has to match GitHub's checksum.</summary>
    public async Task<string> FetchUpdate(Release r)
    {
        var a = Choose(r.Assets, @"win-x64\.zip$") ?? throw new IOException("That version has no Windows download."); if (a.Digest is null) throw new IOException("GitHub didn't publish a checksum for that version, so it wasn't downloaded.");
        var job = new Job { Repo = Home, Name = "Summa " + r.Tag, Stage = "downloading" }; jobs[Home] = job; var root = Path.Combine(Paths.Cache, "update"); var to = Path.Combine(root, "new"); if (Directory.Exists(to)) Directory.Delete(to, true); Directory.CreateDirectory(to);
        try { var f = Path.Combine(root, "summa.zip"); await Download(a, f, job, default); job.Stage = "unpacking"; JobChanged?.Invoke(job); await Task.Run(() => Extract(f, to, default)); File.Delete(f); }
        finally { jobs.TryRemove(Home, out _); JobChanged?.Invoke(new Job { Repo = Home, Name = job.Name, Stage = "done", Error = "Cancelled" }); }
        if (Unfit(to, r.Tag) is { } why) { Directory.Delete(to, true); throw new IOException($"The new version of Summa {why}, so it was thrown away."); }
        return to;
    }
    /// <summary>What's wrong with an unpacked copy of Summa, if anything.</summary>
    internal static string? Unfit(string dir, string tag)
    {
        foreach (var f in new[] { "Summa.exe", "Summa.dll", @"data\catalog.json", @"data\systems.json" }) if (!File.Exists(Path.Combine(dir, f))) return $"has no {Path.GetFileName(f)}";
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll")) if (Fit.Broken(f, Path.GetFileName(f) == "Summa.exe") is { } why) return $"is damaged: {Path.GetFileName(f)} {why}";
        var has = FileVersionInfo.GetVersionInfo(Path.Combine(dir, "Summa.dll")); return System.Version.TryParse(tag.TrimStart('v'), out var want) && (has.FileMajorPart, has.FileMinorPart, has.FileBuildPart) != (want.Major, want.Minor, Math.Max(0, want.Build)) ? $"says it's {has.FileMajorPart}.{has.FileMinorPart}.{has.FileBuildPart}, not {tag}" : null;
    }

    // ---------- installing ----------
    public void Cancel(string repo) { if (cancels.TryGetValue(repo, out var c)) c.Cancel(); }
    public void Install(string repo, string? assetName)
    {
        if (Paths.Testing && !Paths.TestStore) throw new IOException("Blocked while testing.");
        repo = Item(repo) is { Kind: StoreList.Homebrew } h ? h.Repo : ParseRepo(repo) ?? throw new IOException("That isn't a GitHub project address.");
        if (jobs.TryGetValue(repo, out var j) && j.Error is null && j.Stage != "done") return;
        var item = Catalog.FirstOrDefault(c => c.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        var job = jobs[repo] = new Job { Repo = repo, Name = item?.Name ?? repo.Split('/')[1], Quiet = item?.Kind == "emulator" }; var cts = cancels[repo] = new();
        _ = Task.Run(async () =>
        {
            await two.WaitAsync();
            try { if (item?.Kind == StoreList.Homebrew) await Bring(job, item, cts.Token); else await Do(job, item, assetName, cts.Token); if (job.EntryId is { } id && item != null && lib.Get(id) is { } e) Arrived?.Invoke(e, item); }
            catch (OperationCanceledException) { job.Error = "Cancelled"; }
            catch (Exception e) { Log.Error("install " + repo, e); job.Error = e is IOException or LaunchException ? e.Message : "The download didn't finish. " + e.Message; }
            finally { two.Release(); JobChanged?.Invoke(job); }
        });
        JobChanged?.Invoke(job);
    }

    /// <summary>A homebrew game: one file for a console, which the console's emulator then plays.</summary>
    async Task Bring(Job job, CatalogItem item, CancellationToken ct)
    {
        void Stage(string s) { job.Stage = s; JobChanged?.Invoke(job); }
        var dir = Path.Combine(AppsDir, item.Repo.Replace(':', '.')); var tmp = Path.Combine(Paths.Cache, "install", Guid.NewGuid().ToString("n")[..10]); Directory.CreateDirectory(tmp);
        try
        {
            var name = SafeName(item.Name) + Path.GetExtension(new Uri(item.Url!).LocalPath).ToLowerInvariant(); var f = Path.Combine(tmp, name);
            Stage("downloading"); await Download(new(name, item.Url!, item.Size, null), f, job, ct);
            if (GitHash(await File.ReadAllBytesAsync(f, ct)) != item.Blob) throw new IOException("The file doesn't match its published checksum, so it was thrown away.");
            Stage("installing"); Directory.CreateDirectory(dir); var to = Path.Combine(dir, name); File.Move(f, to, true);
            var e = new Entry { Id = Util.Hash("exe:" + to), Name = item.Name, Kind = Kind.Rom, Source = "github", System = item.Systems![0], InstallDir = dir, Files = [new() { Path = to }], Launch = new() { Type = "rom", Target = to } };
            lib.Add(e); job.EntryId = e.Id; Remember(job, new("", "", "", DateTime.Now, [], false), dir, e.Id, name); Stage("done");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
    /// <summary>The checksum Git keeps for a file.</summary>
    internal static string GitHash(byte[] b) { using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA1); h.AppendData(System.Text.Encoding.ASCII.GetBytes($"blob {b.Length}\0")); h.AppendData(b); return Convert.ToHexStringLower(h.GetHashAndReset()); }

    async Task Do(Job job, CatalogItem? item, string? assetName, CancellationToken ct)
    {
        void Stage(string s) { job.Stage = s; JobChanged?.Invoke(job); }
        Stage("finding"); if (item is null) Policy.Check(job.Repo, About(await Api("repos/" + job.Repo, TimeSpan.FromHours(12))));
        var rel = await Latest(job.Repo, item?.Prerelease == true) ?? throw new IOException("This project hasn't published any releases.");
        List<Asset> files;
        if (item?.Url != null) files = [.. new[] { item.Url }.Concat(item.Extra ?? []).Select(u => Fill(u, rel.Tag)).Select(u => new Asset(Path.GetFileName(new Uri(u).LocalPath), u, 0, null))];
        else if (assetName is null && Here.FirstOrDefault(i => i.Repo.Equals(job.Repo, StringComparison.OrdinalIgnoreCase)) is { } mine && Like(rel.Assets, mine.Asset) is { } same) files = [same, .. (item?.Extra ?? []).Select(u => new Asset(Path.GetFileName(new Uri(u).LocalPath), u, 0, null))];
        else files = [(assetName != null ? rel.Assets.FirstOrDefault(a => a.Name == assetName) : Choose(rel.Assets, item?.Asset)) ?? throw new IOException("The latest release has no Windows download."), .. (item?.Extra ?? []).Select(u => new Asset(Path.GetFileName(new Uri(u).LocalPath), u, 0, null))];

        var tmp = Path.Combine(Paths.Cache, "install", Guid.NewGuid().ToString("n")[..10]); var stage = Path.Combine(tmp, "files"); Directory.CreateDirectory(stage);
        try
        {
            var dir = Path.Combine(AppsDir, job.Repo.Replace('/', '.')); string? installer = null;
            foreach (var a in files)
            {
                Stage("downloading"); var f = Path.Combine(tmp, SafeName(a.Name)); await Download(a, f, job, ct);
                Stage("unpacking");
                var ext = Path.GetExtension(f).ToLowerInvariant();
                // What comes after the first goes next to the program, wherever in its archive that was.
                var into = a == files[0] ? stage : Flatten(stage);
                if (ext is ".zip" or ".7z" or ".rar") Extract(f, into, ct);
                else if (ext == ".msi" || Regex.IsMatch(a.Name, "setup|install", RegexOptions.IgnoreCase) || LooksLikeInstaller(f)) installer = f;
                else File.Copy(f, Path.Combine(into, SafeName(a.Name)), true);
            }
            if (installer != null) { if (Paths.Testing) throw new IOException("Setup programs are blocked while testing."); await RunInstaller(job, rel, installer, Stage, ct); return; }

            Stage("installing");
            var from = Flatten(stage); var had = Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any(); Directory.CreateDirectory(dir); ct.ThrowIfCancellationRequested();
            var before = InstalledList.FirstOrDefault(i => i.Repo.Equals(job.Repo, StringComparison.OrdinalIgnoreCase))?.EntryId is { } was && lib.Get(was)?.Launch.Target is { } target && Util.Under(target, dir) && File.Exists(target) ? Path.GetRelativePath(dir, target) : null;
            var program = before is null ? null : await Task.Run(() => Fit.Check(from, dir, before, item?.Exe, job.Name), ct);
            // Saves, settings and ROMs next to the program stay put.
            await Task.Run(() => Fit.Replace(from, dir, job.Repo), CancellationToken.None); if (item?.Id == "retroarch") Emulation.Backends.Updated(dir);
            // Only for a new copy: an update must not move where an existing one keeps its saves.
            if (!had) foreach (var (name, text) in item?.Files ?? []) { var p = Path.GetFullPath(Path.Combine(dir, name)); if (Util.Under(p, dir) && !File.Exists(p)) { Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); } }

            var entry = Identify(dir, item, job, program) ?? throw new IOException("It downloaded fine, but there's no program inside that Summa can start.");
            if (installed.FirstOrDefault(i => i.Repo.Equals(job.Repo, StringComparison.OrdinalIgnoreCase))?.EntryId is { } oldId && oldId != entry.Id && lib.Get(oldId) is { } old) { entry.KeepUserData(old); lib.Remove(oldId); }
            lib.Add(entry); job.EntryId = entry.Id; Remember(job, rel, dir, entry.Id, files[0].Name); Stage("done");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    void Remember(Job job, Release rel, string dir, string? entry, string asset)
    {
        lock (installed) { installed.RemoveAll(i => i.Repo.Equals(job.Repo, StringComparison.OrdinalIgnoreCase)); installed.Add(new() { Repo = job.Repo, Name = job.Name, Tag = rel.Tag, ReleaseDate = rel.Date, Dir = dir, EntryId = entry, Asset = asset }); Json.Save(DbPath, installed, true); }
    }

    internal static string SafeName(string n) => string.Concat(Path.GetFileName(n).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    Task Download(Asset a, string to, Job job, CancellationToken ct) => Download(a, to, job, JobChanged, ct);
    internal static async Task Download(Asset a, string to, Job job, Action<Job>? changed, CancellationToken ct)
    {
        using var r = await Net.Http.GetAsync(a.Url, HttpCompletionOption.ResponseHeadersRead, ct); r.EnsureSuccessStatusCode();
        job.Total = r.Content.Headers.ContentLength ?? a.Size; job.Done = 0;
        var drive = new DriveInfo(Path.GetPathRoot(Paths.Data)!); if (job.Total > 0 && drive.AvailableFreeSpace < job.Total * 4) throw new IOException($"Not enough free space on {drive.Name} for this download.");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buf = new byte[1 << 17]; long told = 0;
        await using (var o = File.Create(to)) await using (var i = await r.Content.ReadAsStreamAsync(ct))
            for (int n; (n = await i.ReadAsync(buf, ct)) > 0;)
            {
                await o.WriteAsync(buf.AsMemory(0, n), ct); sha.AppendData(buf, 0, n); job.Done += n;
                if (Environment.TickCount64 - told > 200) { told = Environment.TickCount64; changed?.Invoke(job); }
            }
        if (job.Total > 0 && job.Done != job.Total) throw new IOException("The connection dropped before the download finished.");
        var hash = Convert.ToHexString(sha.GetHashAndReset());
        if (a.Digest is { } d && d.StartsWith("sha256:") && !d[7..].Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new IOException("The file doesn't match its published checksum, so it was thrown away.");
        Log.Info($"downloaded {a.Name} sha256={hash} verified={a.Digest != null}");
    }

    internal static void Extract(string archive, string dest, CancellationToken ct)
    {
        if (archive.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) && WindowsTar(archive, dest, ct)) return;
        var root = Path.GetFullPath(dest) + "\\";
        string Target(string key) { var p = Path.GetFullPath(Path.Combine(dest, key.Replace('/', '\\'))); return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p : throw new IOException("The archive tries to write outside its folder, so it was rejected."); }
        using var a = ArchiveFactory.Open(archive, new ReaderOptions());
        // Checks each file against the size and checksum the archive gives for it, which the unpacker itself doesn't do for every format.
        var zip = a.Type == SharpCompress.Common.ArchiveType.Zip; var buf = new byte[1 << 17];
        void Write(SharpCompress.Common.IEntry e, Func<Stream> open)
        {
            if (e.IsDirectory || e.Key is null) return; var p = Target(e.Key); Directory.CreateDirectory(Path.GetDirectoryName(p)!); long size = 0; var crc = 0xFFFFFFFFu;
            using (var o = File.Create(p)) using (var i = open()) for (int n; (n = i.Read(buf)) > 0;) { o.Write(buf, 0, n); size += n; if (zip) crc = Util.CrcMore(crc, buf.AsSpan(0, n)); }
            if (zip && (size != e.Size || ~crc != (uint)e.Crc)) throw new IOException($"The archive is damaged: {Path.GetFileName(p)} doesn't match its checksum.");
        }
        if (a.Type == SharpCompress.Common.ArchiveType.SevenZip || a.IsSolid) { using var rd = a.ExtractAllEntries(); while (rd.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); Write(rd.Entry, rd.OpenEntryStream); } }
        else foreach (var e in a.Entries) { ct.ThrowIfCancellationRequested(); Write(e, e.OpenEntryStream); }
    }
    /// <summary>
    /// Windows' own unpacker. SharpCompress restarts a solid 7z from the top for every file, which turns RetroArch's 15,000 files
    /// from ten seconds into hours. Without -P, tar refuses absolute paths, "..", and writing through links.
    /// </summary>
    internal static bool WindowsTar(string archive, string dest, CancellationToken ct)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe"); if (!File.Exists(tar)) return false;
        Directory.CreateDirectory(dest); var s = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var x in new[] { "-xf", archive, "-C", dest }) s.ArgumentList.Add(x);
        using var p = Process.Start(s); if (p is null) return false;
        var err = p.StandardError.ReadToEndAsync(ct);
        try { p.WaitForExitAsync(ct).GetAwaiter().GetResult(); } catch (OperationCanceledException) { try { p.Kill(); p.WaitForExit(3000); } catch (InvalidOperationException) { } throw; }
        if (p.ExitCode == 0) return true;
        Log.Warn($"tar couldn't unpack {Path.GetFileName(archive)}: {err.GetAwaiter().GetResult().Trim()}"); return false;
    }
    internal static string Flatten(string d) { while (Directory.GetFiles(d).Length == 0 && Directory.GetDirectories(d) is [var only]) d = only; return d; }

    internal static bool LooksLikeInstaller(string exe)
    {
        try { var v = FileVersionInfo.GetVersionInfo(exe); var t = $"{v.FileDescription} {v.InternalName} {v.Comments} {v.OriginalFilename}"; if (Regex.IsMatch(t, @"setup|installer|inno|nullsoft|nsis", RegexOptions.IgnoreCase)) return true; } catch { }
        using var f = File.OpenRead(exe); var b = new byte[Math.Min(f.Length, 1 << 20)]; f.ReadExactly(b);
        return b.AsSpan().IndexOf("Inno Setup"u8) >= 0 || b.AsSpan().IndexOf("NullsoftInst"u8) >= 0;
    }

    async Task RunInstaller(Job job, Release rel, string file, Action<string> stage, CancellationToken ct)
    {
        // Some projects only ship a setup program. Run it on screen with the controller pointer, then pick up whatever it installed.
        stage("setup"); var before = lib.All.Select(e => e.Id).ToHashSet();
        var s = new ProcessStartInfo(file) { UseShellExecute = true }; if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) s = new("msiexec", $"/i \"{file}\"") { UseShellExecute = true };
        Process p; try { p = Process.Start(s) ?? throw new IOException("The setup program didn't start."); } catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new IOException("Setup needs permission from Windows, and the request was declined."); }
        using (p) { await p.WaitForExitAsync(ct); if (p.ExitCode != 0) throw new IOException("Setup was closed before it finished."); }
        stage("installing"); await Task.Delay(1500, ct); while (lib.Scanning) await Task.Delay(500, ct); await lib.Scan(false);
        var key = Titles.Key(job.Name); var fresh = lib.All.Where(e => !before.Contains(e.Id)).ToList();
        var hit = fresh.FirstOrDefault(e => Titles.Key(e.Name).Contains(key) || key.Contains(Titles.Key(e.Name))) ?? fresh.FirstOrDefault() ?? lib.All.FirstOrDefault(e => Titles.Key(e.Name) == key);
        job.EntryId = hit?.Id; Remember(job, rel, "", hit?.Id, Path.GetFileName(file)); stage("done");
    }

    Entry? Identify(string dir, CatalogItem? item, Job job, string? program)
    {
        var exe = program is null ? null : Path.Combine(dir, program);
        if (exe is null && item?.Exe != null) exe = Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories).Where(f => Regex.IsMatch(Path.GetFileName(f), item.Exe, RegexOptions.IgnoreCase)).OrderBy(f => f.Length).FirstOrDefault();
        var sc = new DiskScanner(lib.Systems, lib.Emulators, lib.Known, settings);
        Entry? e = null;
        if (exe is null) { sc.WalkOnly(dir); e = sc.Programs([], []).OrderBy(x => x.Launch.Target.Length).FirstOrDefault(); if (e is null) return null; exe = e.Launch.Target; }
        var emu = sc.EmulatorFor(Path.GetFileName(exe));
        return new Entry
        {
            Id = Util.Hash("exe:" + exe), Name = item?.Name ?? e?.Name ?? job.Name, Source = "github", InstallDir = dir, EmulatorId = emu?.Id ?? (item?.Kind == Kind.Emulator ? item.Id : null),
            Kind = item?.Kind ?? (emu != null ? Kind.Emulator : e?.Kind is null or Kind.Tool ? Kind.App : e.Kind), Launch = new() { Target = exe, Args = item?.Args, Cwd = Path.GetDirectoryName(exe) },
        };
    }

    public void Uninstall(string repo)
    {
        Installed? i; lock (installed) i = installed.FirstOrDefault(x => x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)); if (i is null) return;
        if (i.Dir.Length == 0) throw new IOException("This came with its own installer. Remove it from Windows Settings, Apps.");
        if (Util.Under(i.Dir, AppsDir) && !i.Dir.TrimEnd('\\').Equals(AppsDir, StringComparison.OrdinalIgnoreCase) && Directory.Exists(i.Dir)) { Files.FileService.Recycle([i.Dir]); Emulation.Presets.Forget(i.Dir); } Fit.Forget(i.Repo);
        if (i.EntryId != null) lib.Remove(i.EntryId);
        lock (installed) { installed.Remove(i); Json.Save(DbPath, installed, true); }
        jobs.TryRemove(repo, out _);
    }
}
