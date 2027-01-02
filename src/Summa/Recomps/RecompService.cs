using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;
using Summa.Shell;
using Summa.Store;

namespace Summa.Recomps;

/// <summary>A recomp on this PC: where it is, what the player picked for it, and whether it's been built.</summary>
internal sealed class Copy
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Game { get; set; } = ""; public string? System { get; set; } public string Repo { get; set; } = ""; public string Tag { get; set; } = ""; public string Dir { get; set; } = ""; public string? Exe { get; set; }
    public DateTime Installed { get; set; } public bool Verified { get; set; }
    /// <summary>Installed by RecompLauncher. Summa starts and configures it, but never updates or deletes it.</summary>
    public bool Theirs { get; set; }
    public Dictionary<string, string> Inputs { get; set; } = []; public Dictionary<string, string> Picks { get; set; } = []; public Dictionary<string, bool> Options { get; set; } = [];
    /// <summary>Pack game to the release it was last prepared for.</summary>
    public Dictionary<string, string> Built { get; set; } = []; public Dictionary<string, string> Edition { get; set; } = []; public List<string> Good { get; set; } = [];
    public string? SavesSeen { get; set; } public bool Skipped { get; set; }
    /// <summary>How RecompLauncher starts it: "own" when the game's own window comes first.</summary>
    public string How { get; set; } = "";
}

/// <summary>
/// Everything about recompiled and decompiled games: finding them, matching them with the games you own, installing,
/// setting them up from the couch, starting, configuring and keeping their saves. Summa never supplies any game files.
/// </summary>
internal sealed class RecompService
{
    readonly LibraryService lib; readonly Settings settings; readonly List<Copy> copies; readonly Dictionary<string, Job> jobs = new(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, CancellationTokenSource> cancels = new(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim two = new(2);
    public RecompCatalog Catalog { get; }
    public static string Root => Path.Combine(Paths.Data, "recomps"); static string DbPath => Path.Combine(Paths.Data, "recomps.json"); static string About(string id) => Path.Combine(Root, ".setup", id + ".json");
    public event Action<Job>? Changed; public Func<string> Pad = () => "xbox"; public Action<Entry, string>? Trouble;
    public RecompService(LibraryService l, Settings s) { lib = l; settings = s; Catalog = new(l.Systems); copies = Json.Load<List<Copy>>(DbPath) ?? []; }
    void Save() { lock (copies) Json.Save(DbPath, copies, true); }
    public Copy? Have(string id) { lock (copies) return copies.FirstOrDefault(c => c.Id == id); }
    public List<Copy> All { get { lock (copies) return [.. copies]; } }
    public IEnumerable<Job> Jobs { get { lock (jobs) return [.. jobs.Values]; } }
    static string Key(string id) => "recomp:" + id;

    // ---------- browsing ----------
    readonly object ownGate = new(); (int Count, Dictionary<string, string> Map)? own;
    /// <summary>Games the player already has a copy of, as "system|title" to the library entry.</summary>
    Dictionary<string, string> Owned()
    {
        lock (ownGate)
        {
            var roms = lib.All.Where(e => e.Kind == Kind.Rom && e.System != null).ToList(); if (own is { } o && o.Count == roms.Count) return o.Map;
            var m = new Dictionary<string, string>(); foreach (var e in roms) m.TryAdd(e.System + "|" + Titles.Key(e.Name), e.Id); own = (roms.Count, m); return m;
        }
    }
    string? OwnedAs(Recomp r) { if (r.System is null) return null; var m = Owned(); foreach (var g in r.Games is { } gs ? [r.Game, .. gs] : new[] { r.Game }) if (m.TryGetValue(r.System + "|" + Titles.Key(g), out var id)) return id; return null; }
    public string? RomFor(Entry e) => e.Origin is { } o && Owned().TryGetValue(o + "|" + Titles.Key(Have(e.Recomp ?? "")?.Game ?? e.Name), out var id) ? id : null;
    /// <summary>The PC versions there are of a ROM, best first.</summary>
    public List<object> For(Entry rom) { if (rom.System is null) return []; var k = Titles.Key(rom.Name); return [.. Catalog.Offered.Where(r => r.System == rom.System && (Titles.Key(r.Game) == k || r.Games?.Any(g => Titles.Key(g) == k) == true) && !r.Keys).OrderByDescending(Rank).Take(6).Select(Brief)]; }
    double Rank(Recomp r) => (Have(r.Id) != null ? 1e9 : 0) + (r.Pick ? 1e6 : 0) + (r.Easy ? 3e4 : 0) + r.Players * 20 + Math.Min(r.Downloads, 1_000_000) * 0.1 - (r.Status == "ended" ? 1e5 : 0);

    public object Brief(Recomp r) => new { r.Id, r.Name, r.Game, r.System, r.Origin, r.Blurb, r.Downloads, r.Released, r.Easy, r.Keys, r.Genre, r.Size, r.Author, owned = OwnedAs(r), installed = Have(r.Id) != null, repo = Key(r.Id), color = lib.Systems.FirstOrDefault(s => s.Id == r.System)?.Color };
    public async Task<object> Front()
    {
        var all = (await Catalog.Now()).Where(r => !r.Unlisted).ToList(); var ok = all.Where(r => !r.Keys && r.Status != "ended").ToList();
        // One tile per game: the recommended project stands for the others.
        List<Recomp> Best(IEnumerable<Recomp> l, int n) => [.. l.GroupBy(r => r.Origin + Titles.Key(r.Game)).Select(g => g.MaxBy(Rank)!).Take(n)];
        var mine = Best(ok.Where(r => OwnedAs(r) != null).OrderByDescending(Rank), 40);
        return new
        {
            count = all.Count(r => !r.Keys), installed = All.Select(c => Catalog.Get(c.Id) is { } r ? Brief(r) : new { c.Id, c.Name, c.Game, c.System, installed = true, repo = Key(c.Id) }),
            updates = Updates().Select(u => new { u.C.Id, u.C.Name, from = u.C.Tag, to = u.R.Tag, repo = Key(u.C.Id) }),
            owned = mine.Select(Brief), popular = Best(ok.OrderByDescending(r => r.Players + r.Downloads / 400.0), 24).Select(Brief), easy = Best(ok.Where(r => r.Easy).OrderByDescending(Rank), 24).Select(Brief), fresh = Best(ok.Where(r => r.Added > DateTime.UtcNow.AddDays(-45)).OrderByDescending(r => r.Added), 24).Select(Brief),
            consoles = ok.GroupBy(r => r.System ?? "other").Select(g => new { id = g.Key, name = Catalog.NameOf(g.Key) ?? "Other", count = g.Count() }).OrderByDescending(g => g.count), genres = ok.Where(r => r.Genre != null).GroupBy(r => r.Genre!).OrderByDescending(g => g.Count()).Select(g => g.Key), theirs = TheirLibrary().Count(t => Have(t.Id) is null),
        };
    }
    public async Task<object> Browse(string? system, string? genre, string? q, string sort, bool easy)
    {
        var l = (await Catalog.Now()).Where(r => !r.Keys && !r.Unlisted); if (system != null) l = l.Where(r => (r.System ?? "other") == system); if (genre != null) l = l.Where(r => r.Genre == genre); if (easy) l = l.Where(r => r.Easy);
        if (q is { Length: > 0 }) { var w = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); l = l.Where(r => w.All(x => $"{r.Game} {r.Name} {r.Author} {string.Join(' ', r.Games ?? [])}".Contains(x, StringComparison.OrdinalIgnoreCase))); }
        l = sort switch { "new" => l.OrderByDescending(r => r.Added), "updated" => l.OrderByDescending(r => r.Released), "name" => l.OrderBy(r => r.Game, StringComparer.OrdinalIgnoreCase), _ => l.OrderByDescending(r => (q is { Length: > 0 } && Titles.Key(r.Game) == Titles.Key(q) ? 1e12 : 0) + Rank(r)) };
        return l.Select(Brief).ToList();
    }
    public IEnumerable<Copy> Mine => All.Where(c => !c.Theirs);
    public IEnumerable<(Copy C, Recomp R)> Updates() => All.Where(c => !c.Theirs).Select(c => (c, r: Catalog.Get(c.Id)!)).Where(x => x.r != null && x.r.Tag != x.c.Tag && x.c.Installed < x.r.Released.ToLocalTime());
    /// <summary>Cover, hero, logo and icon addresses for the artwork service.</summary>
    public (string? Cover, string? Hero, string? Logo, string? Icon)? Art(string id) => Catalog.Get(id) is { } r ? (r.Cover, r.Hero, r.Logo, r.Icon) : null;

    /// <summary>The same for a console game, when somebody has made a PC version of it.</summary>
    public (string? Cover, string? Hero, string? Logo, string? Icon)? ArtOf(string system, string title) { var k = Titles.Key(title); return titles().TryGetValue(system + "|" + k, out var r) ? (r.Cover, r.Hero, r.Logo, r.Icon) : null; }
    (List<Recomp>? Of, Dictionary<string, Recomp> Map) byTitle; Dictionary<string, Recomp> titles() { var all = Catalog.Cached; if (!ReferenceEquals(byTitle.Of, all)) { var m = new Dictionary<string, Recomp>(); foreach (var r in all.Where(r => r.System != null && r.Games is null).OrderByDescending(r => r.Pick).ThenByDescending(r => r.Players)) m.TryAdd(r.System + "|" + Titles.Key(r.Game), r); byTitle = (all, m); } return byTitle.Map; }

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> origins = new(), games = new();
    /// <summary>The game a PC version is of, which is often not what the project calls itself: Ship of Harkinian is Ocarina of Time.</summary>
    public string GameOf(Entry e, string? repo)
    {
        if (e.RecompGame != null) return e.Name; if (e.Recomp is { } id && (Have(id)?.Game is { Length: > 0 } g ? g : Catalog.Get(id)?.Game) is { Length: > 0 } of) return of;
        if (!Catalog.Loaded && Catalog.Cached.Count == 0) return e.Name;
        return games.GetOrAdd(repo + "|" + e.Name, _ => { if (repo != null && Catalog.ByRepo(repo) is { } r) return r.Game; var k = Titles.Key(e.Name); var l = Catalog.Cached.Where(x => Titles.Key(x.Name) == k).Select(x => x.Game).Distinct().Take(2).ToList(); return l.Count == 1 ? l[0] : null; }) ?? e.Name;
    }
    /// <summary>The console a PC version came from, for ones found on the disk or got from the store.</summary>
    public string? OriginOf(string name, string? repo)
    {
        if (!Catalog.Loaded && Catalog.Cached.Count == 0) return null;
        return origins.GetOrAdd(repo + "|" + name, _ => { if (repo != null && Catalog.ByRepo(repo) is { } r) return r.System; var k = Titles.Key(name); var l = Catalog.Cached.Where(x => x.System != null && (Titles.Key(x.Name) == k || Titles.Key(x.Game) == k)).Select(x => x.System).Distinct().Take(2).ToList(); return l.Count == 1 ? l[0] : null; });
    }

    public async Task<object> Details(string id)
    {
        await Catalog.All(TimeSpan.FromHours(24)); var r = Catalog.Get(id); var have = Have(id); if (r is null && have is null) throw new IOException("That project is no longer in the list."); var a = await Catalog.Whole(id); var setup = await SetupFor(id);
        string? T(string k) => a is { } j && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0 ? v.GetString() : null; List<string> L(string k) => a is { } j && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)] : [];
        JsonElement? about = a is { } w && w.TryGetProperty("about", out var ab) && ab.ValueKind == JsonValueKind.Object ? ab : null; string? Ab(string k) => about is { } j && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var key = r is null ? "" : r.Origin + Titles.Key(r.Game);
        return new
        {
            item = r is null ? new { id, name = have!.Name, game = have.Game, system = have.System, installed = true, repo = Key(id) } : Brief(r), console = Catalog.NameOf(r?.System ?? have?.System), description = T("description"), features = L("features"), about = Ab("summary"), by = Ab("developer"), first = Ab("released"), genres = about is { } g && g.TryGetProperty("genres", out var gg) && gg.ValueKind == JsonValueKind.Array ? gg.EnumerateArray().Select(x => x.GetString()).Take(4) : null,
            repo = r?.Repo ?? have!.Repo, tag = r?.Tag, version = r?.Version, needs = T("needs"), scan = r?.Scan, r?.Reviewed, r?.Status, note = T("status_note"), minimum = setup?.Minimum ?? setup?.Notes, games = r?.Games, keys = r?.Keys == true,
            others = r is null ? [] : Catalog.Offered.Where(x => x.Id != id && x.Origin + Titles.Key(x.Game) == key && !x.Keys).OrderByDescending(Rank).Take(8).Select(Brief), state = have is null ? null : await State(id), entry = have is null ? null : Entries(have, setup).FirstOrDefault()?.Id,
        };
    }

    // ---------- installing ----------
    public void Cancel(string id) { lock (jobs) if (cancels.TryGetValue(id, out var c)) c.Cancel(); }
    static bool Busy(Job? j) => j is { Error: null } && j.Stage != "done";
    void Run(string id, string name, Func<Job, CancellationToken, Task> work)
    {
        Job job; CancellationTokenSource cts;
        lock (jobs) { if (Busy(jobs.GetValueOrDefault(id))) return; job = jobs[id] = new Job { Repo = Key(id), Name = name }; cts = cancels[id] = new(); }
        Changed?.Invoke(job);
        _ = Task.Run(async () =>
        {
            await two.WaitAsync();
            try { await work(job, cts.Token); job.Stage = "done"; }
            catch (OperationCanceledException) { job.Error = "Cancelled"; }
            catch (Exception e) { Log.Error("recomp " + id, e); job.Error = e is IOException or LaunchException ? e.Message : "That didn't finish. " + e.Message; }
            finally { two.Release(); Changed?.Invoke(job); }
        });
    }
    void Stage(Job j, string s) { j.Stage = s; Changed?.Invoke(j); }

    /// <summary>Downloads a release straight from the project's own GitHub page. An older tag goes back to that version.</summary>
    public void Install(string id, string? tag, Func<string, string, Task<Asset?>> older)
    {
        if (Paths.Testing) throw new IOException("Blocked while testing."); var r = Catalog.Get(id) ?? throw new IOException("That project is no longer in the list."); if (Policy.HandsOff(r.System)) throw new IOException("Summa doesn't install anything for Switch games."); if (r.Keys) throw new IOException("This one can't be set up without keys from a console, which Summa doesn't handle."); Policy.Check(r.Repo, null);
        if (Have(id) is { Theirs: true }) throw new IOException("RecompLauncher looks after this one. Update it there.");
        Run(id, r.Name, async (job, ct) =>
        {
            Stage(job, "finding"); var old = tag != null && tag != r.Tag; var a = old ? await older(r.Repo, tag!) ?? throw new IOException("That version has no Windows download.") : new Asset(r.File!, $"https://github.com/{r.Repo}/releases/download/{Uri.EscapeDataString(r.Tag)}/{Uri.EscapeDataString(r.File!)}", 0, r.Sha is { } h ? "sha256:" + h : null);
            var tmp = Path.Combine(Paths.Cache, "install", Guid.NewGuid().ToString("n")[..10]); var stage = Path.Combine(tmp, "files"); Directory.CreateDirectory(stage);
            try
            {
                Stage(job, "downloading"); var file = Path.Combine(tmp, StoreService.SafeName(a.Name)); await StoreService.Download(a, file, job, Changed, ct);
                Stage(job, "unpacking"); var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is ".zip" or ".7z" or ".rar" or ".gz" or ".tar" or ".tgz") StoreService.Extract(file, stage, ct); else if (ext == ".exe" && !StoreService.LooksLikeInstaller(file)) File.Move(file, Path.Combine(stage, StoreService.SafeName(a.Name))); else throw new IOException("This one comes with its own Windows setup program. Get it from its project page.");
                ct.ThrowIfCancellationRequested(); Stage(job, "installing"); await Task.Run(() => Settle(r, tag ?? r.Tag, StoreService.Flatten(stage), a.Digest != null), ct); job.EntryId = Entries(Have(id)!, await SetupFor(id)).FirstOrDefault()?.Id;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        });
    }
    internal void Settle(Recomp r, string tag, string from, bool verified)
    {
        var dir = Path.Combine(Root, r.Id); var c = Have(r.Id); if (c != null) { Fit.Sound(from, null, r.Name); Fit.Idle(dir, r.Name); Backup(c, "before updating"); } Directory.CreateDirectory(dir);
        var saves = c is null ? [] : SavePaths(c, null).ToList(); var list = Path.Combine(Root, ".setup", r.Id + ".files"); // what earlier versions of Summa wrote down
        var isNew = c is null; c ??= new() { Id = r.Id, Dir = dir }; Setup? setup = null; string? exe = null;
        Fit.Replace(from, dir, "recomp." + r.Id, f => f.StartsWith(@"recompdata\", StringComparison.OrdinalIgnoreCase) || saves.Any(s => Util.Under(Path.Combine(dir, f), s)) ? true : null, () =>
        {
            setup = Local(c) ?? SetupFor(r.Id).GetAwaiter().GetResult(); exe = setup is null ? null : new Places(dir, c.Inputs, "xbox").Program(setup.Program); exe ??= Main(dir, r) ?? throw new IOException("It downloaded fine, but there's no program inside that Summa can start.");
        }, File.Exists(list) ? File.ReadAllLines(list) : null);
        if (File.Exists(list)) File.Delete(list); c.Name = r.Name; c.Game = r.Game; c.System = r.System; c.Repo = r.Repo; c.Tag = tag; c.Verified = verified; c.Installed = DateTime.Now; c.Exe = exe;
        lock (copies) if (isNew) copies.Add(c); Save(); if (setup != null) { Editions(c, setup); AutoPick(c, setup); } AddEntries(c, setup);
    }
    /// <summary>The game's own program, for projects that don't say.</summary>
    string? Main(string dir, Recomp r)
    {
        var sc = new DiskScanner(lib.Systems, lib.Emulators, lib.Known, settings); sc.WalkOnly(dir); if (sc.Programs([], []).OrderBy(x => x.Launch.Target.Length).FirstOrDefault() is { } e) return e.Launch.Target;
        return Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(Path.GetFileName(f), "crash|setup|unins|redist|update|tool", RegexOptions.IgnoreCase)).OrderBy(f => f.Count(x => x == '\\')).ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault();
    }

    Setup? Local(Copy c)
    {
        try { var f = Path.Combine(c.Dir, "recomplauncher.json"); if (!File.Exists(f)) f = Directory.Exists(c.Dir) ? Directory.EnumerateFiles(c.Dir, "recomplauncher.json", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }).FirstOrDefault() ?? "" : ""; return f.Length > 0 ? Setup.Parse(File.ReadAllText(f)) : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>The release's own setup file, or the catalog's copy of it, which is kept so the game still starts without the internet.</summary>
    static bool HandsOff(string? system) => system?.StartsWith("nintendo_switch") == true;
    /// <summary>Keys and firmware are never asked for. Ones that want them, brought in from RecompLauncher, keep how they start and nothing else; before they're built there, their own window opens.</summary>
    public async Task<Setup?> SetupFor(string id) => await Whole(id) is { } s && Have(id) is { Theirs: true } t && (s.NeedsKeys || HandsOff(t.System) || Catalog.Get(id)?.Keys == true) ? StartOnly(s, s.Prepare is null || Finished(t, s)) : await Whole(id);
    internal static Setup? StartOnly(Setup s, bool built) { if (!built || s.Args.Concat(s.Env.Values).Any(a => a.Contains("{input:") || a.Contains("{game}"))) return null; s.Inputs.Clear(); s.Prepare = null; return s; }
    async Task<Setup?> Whole(string id)
    {
        if (Have(id) is { } c && Local(c) is { } own) return own; var kept = About(id); if (Have(id) != null && File.Exists(kept) && !(Catalog.Loaded && File.GetLastWriteTime(kept) < DateTime.Now.AddDays(-1))) return Setup.Parse(File.ReadAllText(kept));
        if (await Catalog.Whole(id) is { } a && RecompCatalog.Launcher(a) is { } l) { if (Have(id) != null) { Directory.CreateDirectory(Path.GetDirectoryName(kept)!); File.WriteAllText(kept, l.GetRawText()); } return Setup.Read(l); }
        return File.Exists(kept) ? Setup.Parse(File.ReadAllText(kept)) : null;
    }

    // ---------- in the library ----------
    static IEnumerable<Pack?> Tiles(Setup? s) { if (s is { Games.Count: > 1 } && s.Games.Count(g => g.EditionOf is null) > 1) foreach (var g in s.Games.Where(g => g.EditionOf is null)) yield return g; else yield return null; }
    IEnumerable<Entry> Entries(Copy c, Setup? s) => lib.All.Where(e => e.Recomp == c.Id);
    void AddEntries(Copy c, Setup? setup)
    {
        var want = new HashSet<string>();
        foreach (var g in Tiles(setup))
        {
            var id = c.Theirs && g is null ? Util.Hash("exe:" + c.Exe) : Util.Hash(Key(c.Id) + (g is null ? "" : "--" + g.Id)); want.Add(id);
            lib.Add(new Entry { Id = id, Name = g?.Name ?? c.Name, Kind = Kind.Port, Source = "recomp", Origin = RecompCatalog.Console(g?.Console) ?? c.System, Recomp = c.Id, RecompGame = g?.Id, InstallDir = c.Dir, Launch = new() { Type = "recomp", Target = c.Exe! } });
        }
        foreach (var e in lib.All.Where(e => e.Recomp == c.Id && !want.Contains(e.Id))) lib.Remove(e.Id); lib.FoldRecomps();
    }
    public async Task Uninstall(string id)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); lock (jobs) if (Busy(jobs.GetValueOrDefault(id))) throw new IOException("It's still being set up."); var setup = await SetupFor(id);
        foreach (var g in setup?.Games.Select(g => (string?)g.Id).Prepend(null) ?? [null]) Backup(c, "before uninstalling", g);
        if (!c.Theirs && Util.Under(c.Dir, Root) && !Util.Norm(c.Dir).Equals(Util.Norm(Root), StringComparison.OrdinalIgnoreCase) && Directory.Exists(c.Dir))
        {
            foreach (var d in Directory.EnumerateDirectories(c.Dir, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true, MaxRecursionDepth = 3 }).Where(d => new DirectoryInfo(d).LinkTarget != null).ToList()) Directory.Delete(d); // links to the player's own game folder, never the folder itself
            Files.FileService.Recycle([c.Dir]);
        }
        foreach (var e in lib.All.Where(e => e.Recomp == id)) lib.Remove(e.Id); lock (copies) copies.RemoveAll(x => x.Id == id); lock (jobs) jobs.Remove(id); Save(); if (c.Theirs && !settings.RecompsLeft.Contains(id)) { settings.RecompsLeft.Add(id); settings.Save(); }
    }

    // ---------- games installed by RecompLauncher ----------
    internal static string TheirFile { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.recomplauncher.app", "library.json");
    public static bool TheyreHere => File.Exists(TheirFile);
    /// <summary>A game in RecompLauncher's list. Own says the player turned its Easy Setup off, so the game's own window does the setting up. Ready says that was done for this very version.</summary>
    sealed record Their(string Id, string Name, string Repo, string Tag, string Dir, string Exe, Dictionary<string, string> Picked, bool Own, bool Ready);
    /// <summary>Only what's installed and where. Nothing about the account is read, and nothing there is ever changed.</summary>
    static List<Their> TheirLibrary()
    {
        var l = new List<Their>(); if (!TheyreHere) return l;
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(TheirFile)); if (!d.RootElement.TryGetProperty("installed", out var all) || all.ValueKind != JsonValueKind.Object) return l;
            foreach (var x in all.EnumerateObject())
            {
                string? S(string k) => x.Value.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null; if (S("path") is not { } p || !Directory.Exists(p)) continue;
                var exe = S("exe") is { } e ? Path.IsPathRooted(e) ? e : Path.Combine(p, e) : null; if (exe is null || !File.Exists(exe) || !Util.Under(Util.Norm(exe), Util.Norm(p))) continue;
                l.Add(new(x.Name, S("name") ?? x.Name, S("repo") ?? "", S("tag") ?? "", Util.Norm(p), Util.Norm(exe), x.Value.TryGetProperty("setup_inputs", out var si) && si.ValueKind == JsonValueKind.Object ? si.EnumerateObject().Where(v => v.Value.ValueKind == JsonValueKind.String).ToDictionary(v => v.Name, v => v.Value.GetString()!) : [], S("mode") == "own", S("set_up") is { Length: > 0 } up && up == S("tag")));
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Warn("RecompLauncher's library: " + e.Message); }
        return l;
    }
    /// <summary>The copies the player already chose there. Only the game itself, and only while the file is still where it was.</summary>
    internal static void Bring(Copy c, Setup s, Dictionary<string, string> picked) { foreach (var i in s.Inputs.Where(i => i.Copy)) if (picked.GetValueOrDefault(i.Id) is { } p && (File.Exists(p) || Directory.Exists(p)) && Copies.Problem(i, p) is null) c.Inputs[i.Id] = Util.Norm(p); }
    readonly SemaphoreSlim adopting = new(1);
    /// <summary>Takes in what RecompLauncher installed, and follows what it changed since. After a scan this happens by itself; then what the player took out of the library stays out.</summary>
    public async Task<int> Adopt(bool asked = true)
    {
        if (!TheyreHere) return 0; await adopting.WaitAsync();
        try
        {
            await Catalog.All(TimeSpan.FromHours(24)); var count = 0;
            foreach (var t in TheirLibrary())
            {
                var c = Have(t.Id); if (c is { Theirs: false }) continue; var isNew = c is null;
                if (isNew) { if (asked) settings.RecompsLeft.Remove(t.Id); else if (settings.RecompsLeft.Contains(t.Id) || settings.Removed.ContainsKey(Util.Hash("exe:" + t.Exe))) continue; }
                c ??= new() { Id = t.Id, Installed = DateTime.Now, Theirs = true }; var moved = isNew || c.Tag != t.Tag || c.Exe != t.Exe || c.Dir != t.Dir;
                if (moved) { var r = Catalog.Get(t.Id); (c.Name, c.Game, c.System, c.Repo, c.Tag, c.Dir, c.Exe) = (r?.Name ?? t.Name, r?.Game ?? t.Name, r?.System, t.Repo, t.Tag, t.Dir, t.Exe); } if (isNew) lock (copies) copies.Add(c);
                // Once the game's own window has built it for this version, it can start right away, from the same data RecompLauncher gives it.
                var whole = await Whole(t.Id); var done = whole?.Prepare is { Done.Count: > 0 } && Finished(c, whole); var how = t.Own && !(t.Ready && done) ? "own" : ""; if (how != c.How) { c.How = how; c.Skipped = how == "own"; } else if (!moved) continue;
                var s = await SetupFor(t.Id); if (s != null) { Editions(c, s); Bring(c, s, t.Picked); AutoPick(c, s); if (done) foreach (var g in Tiles(s)) c.Built[Lead(c, g?.Id) ?? ""] = c.Tag; }
                var was = Entries(c, s).ToList(); AddEntries(c, s); if (was.Count == 1 && Entries(c, s).ToList() is [var now] && now.Id != was[0].Id) lib.Update(now.Id, e => e.KeepUserData(was[0])); if (isNew) count++;
            }
            Save(); if (count > 0) Log.Info($"recomps from RecompLauncher: {count}"); return count;
        }
        finally { adopting.Release(); }
    }
    /// <summary>Around a scan. What came from RecompLauncher joins the games it was made from, and so do PC versions found on the drives. That takes the list of recomps, which a new install doesn't have yet.</summary>
    public async Task Follow(Task scan)
    {
        async Task Try(Func<Task> f) { try { await f(); } catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or TaskCanceledException or UnauthorizedAccessException) { Log.Warn("recomps after the scan: " + e.Message); } }
        var early = Try(() => Adopt(false)); await scan; await early;
        // Their own files may only have turned up now.
        foreach (var c in All.Where(c => c.Theirs && !c.Skipped && c.Inputs.Count == 0)) await Try(async () => { if (await SetupFor(c.Id) is { } s) { Editions(c, s); AutoPick(c, s); } }); Save();
        if (Catalog.Cached.Count == 0 && lib.All.Any(e => e.EffectiveKind == Kind.Port || e.Kind is Kind.App or Kind.Launcher or Kind.Tool && e.Source is "pc" or "startmenu")) await Try(() => Catalog.All());
        var ports = lib.All.Where(e => e.Recomp is null && e.Source is "pc" or "startmenu" && e.Kind is Kind.App or Kind.Launcher or Kind.Tool or Kind.Game && IsPort(Catalog.Cached, e.Name, e.Launch.Target)).Select(e => e.Id).ToList();
        if (ports.Count > 0) lib.UpdateMany(ports, e => e.Kind = Kind.Port);
    }

    /// <summary>Is a program from the disk one of the PC versions in the list? Its own name and its file's name both have to be the project's, because plenty of them are called after everyday things.</summary>
    internal static bool IsPort(IEnumerable<Recomp> all, string name, string target)
    {
        var k = Titles.Key(name); if (k.Length < 5) return false; var f = Titles.Key(Regex.Replace(Path.GetFileNameWithoutExtension(target), @"[-_ ]?v?\d+(\.\d+)+.*$", ""));
        return f == k && all.Any(r => r.System != null && Titles.Key(r.Name) == k);
    }

    // ---------- setting up ----------
    static string? Lead(Copy c, string? game) => game is not null && c.Edition.TryGetValue(game, out var e) ? e : game;
    void Editions(Copy c, Setup s) { foreach (var lead in s.Games.Where(g => g.EditionOf is null && s.Games.Any(x => x.EditionOf == g.Id))) if (!c.Edition.ContainsKey(lead.Id)) c.Edition[lead.Id] = s.Games.Where(g => g == lead || g.EditionOf == lead.Id).FirstOrDefault(g => s.Asked(g.Id, c.Inputs).Where(i => i.Copy).Any(i => Candidates(c, i, g).Count > 0))?.Id ?? lead.Id; }
    /// <summary>A pack of one game in several editions shows as one tile, so its game comes from the picked edition.</summary>
    string? GameOf(Copy c, Setup s, string? game) => Lead(c, game ?? s.Games.FirstOrDefault(g => g.EditionOf is null && c.Edition.ContainsKey(g.Id))?.Id);
    Places PlacesFor(Copy c, Setup s) => new(c.Dir, c.Inputs.Where(i => File.Exists(i.Value) || Directory.Exists(i.Value)).ToDictionary(i => i.Key, i => Unpacked(c, s, i.Key, i.Value)), Pad(), [.. s.Inputs.Where(i => Regex.IsMatch(i.Label, @"\.(cue|gdi|m3u)\b", RegexOptions.IgnoreCase)).Select(i => i.Id)]);
    static string Unpacked(Copy c, Setup s, string id, string path) => s.Inputs.FirstOrDefault(i => i.Id == id) is { Extract: not null } x && File.Exists(path) ? Target(c, x) : path;
    static string Target(Copy c, SetupInput i) => Path.GetFullPath(Path.Combine(c.Dir, i.Into ?? "game-files")) is var p && Util.Under(p, c.Dir) ? p : Path.Combine(c.Dir, "game-files");
    bool Finished(Copy c, Setup s) { var p = PlacesFor(c, s); return s.Prepare!.Done.All(d => p.At(d) is { } f && (File.Exists(f) || Directory.Exists(f))); }
    /// <summary>Does playing need the player's own file every time, or only the setup step?</summary>
    static bool PlaysFrom(Setup s, SetupInput i, string? game) => s.Args.Concat(s.Env.Values).Concat(s.Games.FirstOrDefault(g => g.Id == game)?.Args ?? []).Any(a => a.Contains($"{{input:{i.Id}}}") || i.Id == "game" && a.Contains("{game}")) || i.Id == "game" && s.Config.Any(f => f.GamePath != null) || i.Into != null || i.Destination != null;
    /// <summary>What still stands between the player and playing: "" when nothing does.</summary>
    string Missing(Copy c, Setup s, string? game)
    {
        if (c.Skipped) return ""; game = GameOf(c, s, game); var built = s.Prepare is null || c.Built.GetValueOrDefault(game ?? "") == c.Tag && Finished(c, s);
        foreach (var i in s.Asked(game, c.Inputs)) if (!i.Optional && !(c.Inputs.TryGetValue(i.Id, out var p) && (File.Exists(p) || Directory.Exists(p))) && (s.Prepare is null || PlaysFrom(s, i, game) || !built && !(s.Prepare.KeepsCopy && Finished(c, s)))) return "input";
        if (!built) return "prepare"; return s.Inputs.Any(i => i.Extract != null && c.Inputs.TryGetValue(i.Id, out var f) && File.Exists(f) && !File.Exists(Path.Combine(Target(c, i), ".unpacked"))) ? "prepare" : "";
    }
    public string Missing(Entry e) => e.Recomp is { } id && Have(id) is { } c && SetupFor(id).GetAwaiter().GetResult() is { } s ? Missing(c, s, e.RecompGame) : "";

    public async Task<object> State(string id, string? tile = null)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id); if (s is null) return new { id, c.Name, c.Tag, c.Theirs, c.Verified, own = true, missing = "", copy = Hint(c), saves = false, settings = 0 };
        var game = GameOf(c, s, tile); var lead = s.Games.FirstOrDefault(g => g.Id == game)?.EditionOf ?? game; var editions = s.Games.Where(g => g.Id == lead || g.EditionOf == lead && lead != null).ToList();
        return await Task.Run(() => new
        {
            id, c.Name, c.System, c.Tag, c.Theirs, c.Verified, own = false, c.Skipped, missing = Missing(c, s, tile), game, copy = Hint(c),
            inputs = s.Asked(game, c.Inputs).Select(i => new { i.Id, i.Label, i.Help, i.Role, i.Optional, folder = i.Formats.All(f => f.Folder), either = i.Formats.Any(f => f.Folder) && i.Formats.Any(f => !f.Folder), ext = i.Formats.Where(f => !f.Folder).SelectMany(f => f.Ext), path = c.Inputs.GetValueOrDefault(i.Id), gone = c.Inputs.TryGetValue(i.Id, out var p) && !File.Exists(p) && !Directory.Exists(p), good = c.Good.Contains(i.Id), checkable = i.Dumps.Count > 0, other = c.Inputs.TryGetValue(i.Id, out var q) && !c.Good.Contains(i.Id) && Copies.Other(i, q), found = Candidates(c, i, s.Games.FirstOrDefault(g => g.Id == game)).Take(6) }).ToList(),
            editions = editions.Count > 1 ? editions.Select(g => new { g.Id, g.Name, system = RecompCatalog.Console(g.Console), console = Catalog.NameOf(RecompCatalog.Console(g.Console)), on = g.Id == game }) : null, lead,
            prepare = s.Prepare is null ? null : new { s.Prepare.Label, options = s.Prepare.Options.Select(o => new { o.Id, o.Label, o.Note, on = c.Options.GetValueOrDefault(o.Id, o.Default) }) },
            saves = (s.Games.FirstOrDefault(g => g.Id == game)?.Saves ?? s.Saves) is { Count: > 0 }, settings = s.Settings.Count, actions = s.Actions.Where(a => a.Open != null && s.Folders.ContainsKey(a.Open) || a.Clear != null).Select(a => new { a.Id, a.Label, a.Help, clear = a.Clear != null }),
        });
    }
    string? Hint(Copy c) => c.System is { } sys && Owned().TryGetValue(sys + "|" + Titles.Key(c.Game), out var e) ? lib.Get(e)?.Files?[0].Path : null;

    public async Task<object> PickInput(string id, string input, string? path, string? tile)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id) ?? throw new IOException("This one sets itself up."); var i = s.Inputs.FirstOrDefault(x => x.Id == input) ?? throw new IOException("It doesn't ask for that any more.");
        if (path is null) c.Inputs.Remove(input); else { path = await Task.Run(() => Loose(Util.Norm(path), i)); if (await Task.Run(() => Copies.Problem(i, path)) is { } no) throw new IOException(no); if (c.Inputs.Any(x => x.Key != input && x.Value.Equals(path, StringComparison.OrdinalIgnoreCase))) throw new IOException("That's already picked for something else here."); c.Inputs[input] = path; }
        c.Good.Remove(input); c.Built.Clear(); c.Skipped = false; try { File.Delete(Path.Combine(Target(c, i), ".unpacked")); } catch (IOException) { }
        Save(); return await State(id, tile);
    }
    public async Task<object> PickEdition(string id, string lead, string edition, string? tile) { var c = Have(id)!; c.Edition[lead] = edition; if (await SetupFor(id) is { } s) AutoPick(c, s); Save(); return await State(id, tile); }
    public void SetOption(string id, string option, bool on) { var c = Have(id)!; c.Options[option] = on; c.Built.Clear(); Save(); }
    /// <summary>Play without Summa's help: the game's own window asks for whatever it needs.</summary>
    public void Skip(string id) { var c = Have(id)!; c.Skipped = true; Save(); }
    void AutoPick(Copy c, Setup s)
    {
        foreach (var g in s.Games.Count > 0 ? s.Games.Select(g => (Pack?)g) : new Pack?[] { null }) foreach (var i in s.Asked(g?.Id, c.Inputs)) if (!c.Inputs.ContainsKey(i.Id) && i.Copy && Candidates(c, i, g) is { Count: > 0 } fit && fit.FirstOrDefault(f => f.Sure && !f.Other) is { } first)
            try { var p = Loose(first.Path, i); if (Copies.Problem(i, p) is null && !c.Inputs.ContainsValue(p)) c.Inputs[i.Id] = p; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("recomp copy: " + e.Message); }
        Save();
    }

    static readonly string[] Packed = [".zip", ".7z", ".rar"];
    /// <summary>A copy kept in a zip is unpacked first when the game can't open zips itself.</summary>
    static string Loose(string path, SetupInput i)
    {
        if (!Packed.Contains(Path.GetExtension(path).ToLowerInvariant()) || !File.Exists(path) || i.Formats.Any(f => f.Ext.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant()))) return path;
        var dir = Path.Combine(Root, ".copies", Util.Hash(path + new FileInfo(path).LastWriteTimeUtc.Ticks)); if (!Directory.Exists(dir)) { var tmp = dir + ".part"; if (Directory.Exists(tmp)) Directory.Delete(tmp, true); StoreService.Extract(path, tmp, default); Directory.Move(tmp, dir); }
        return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => i.Takes(f, false)).OrderBy(f => Path.GetExtension(f).ToLowerInvariant() is ".cue" or ".gdi" ? 0 : 1).ThenByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? throw new IOException("There's nothing in that archive this game can use.");
    }
    internal sealed record Found(string Path, string Name, bool Other = false, [property: JsonIgnore] bool Sure = false);
    readonly Dictionary<string, Copies.Id?> ids = new(StringComparer.OrdinalIgnoreCase);
    Copies.Id? IdOf(string p) { lock (ids) if (ids.TryGetValue(p, out var x)) return x; var id = Copies.Read(p); lock (ids) return ids[p] = id; }
    /// <summary>The player's own copies that fit, from the library first and then from folders beside it.</summary>
    internal List<Found> Candidates(Copy c, SetupInput i, Pack? g)
    {
        if (i.Role is not ("game" or "disc")) return []; var system = RecompCatalog.Console(g?.Console) ?? c.System; var key = Titles.Key(g?.Name ?? c.Game); var l = new List<Found>(); var title = g?.Name ?? c.Game; bool Id(string p) => i.Check.Ids.Count > 0 && IdOf(p) is { } x && Copies.Fits(x.Text, i.Check.Ids); var roms = lib.All.Where(e => e.Kind == Kind.Rom && e.Files != null && (system is null || e.System == system)).ToList();
        bool Fits(string p) => (Packed.Contains(Path.GetExtension(p).ToLowerInvariant()) || i.Takes(p, false)) && (i.Check.Ids.Count == 0 && i.DiscNo == 0 || IdOf(p) is not { } id || (i.Check.Ids.Count == 0 || Copies.Fits(id.Text, i.Check.Ids)) && (i.DiscNo == 0 || id.Disc == 0 || id.Disc == i.DiscNo));
        foreach (var e in roms.Where(e => Titles.Key(e.Name) is var k && (k == key || Copies.Same(i, title, e.Name) || key.Length > 7 && k.StartsWith(key) || k.Length > 7 && key.StartsWith(k))).OrderByDescending(e => Titles.Key(e.Name) == key)) foreach (var f in e.Files!) if (Fits(f.Path)) l.Add(new(f.Path, Path.GetFileName(f.Path), Sure: Copies.Same(i, title, e.Name) || Id(f.Path)));
        if (l.Count == 0 && i.Check.Ids.Count > 0) foreach (var e in roms.Take(4000)) foreach (var f in e.Files!.Take(3)) if (i.Takes(f.Path, false) && IdOf(f.Path) is { } id && Copies.Fits(id.Text, i.Check.Ids) && (i.DiscNo == 0 || id.Disc == 0 || id.Disc == i.DiscNo)) l.Add(new(f.Path, Path.GetFileName(f.Path), Sure: true));
        if (i.Formats.Any(f => f.Folder)) foreach (var d in Folders(system)) if (Copies.Problem(i, d) is null && (i.Check.Ids.Count > 0 && IdOf(d) is { } id ? Copies.Fits(id.Text, i.Check.Ids) : Titles.Key(Path.GetFileName(d)).Contains(key))) l.Add(new(d, Path.GetFileName(d), Sure: Id(d) || Copies.Same(i, title, Path.GetFileName(d))));
        return [.. l.DistinctBy(f => f.Path.ToLowerInvariant()).Select(f => f with { Other = Copies.Other(i, f.Path) }).OrderBy(f => f.Other).ThenByDescending(f => f.Sure).ThenByDescending(f => Regex.IsMatch(f.Name, @"\((USA|World|U)\b", RegexOptions.IgnoreCase)).ThenBy(f => Packed.Contains(Path.GetExtension(f.Path).ToLowerInvariant()))];
    }
    (DateTime At, Dictionary<string, List<string>> Map) dirs;
    /// <summary>Extracted games: folders inside a folder named for their console.</summary>
    List<string> Folders(string? system)
    {
        if (system is null || system.StartsWith("nintendo_switch") || lib.Systems.FirstOrDefault(s => s.Id == system) is not { } def) return []; lock (ids) { if (dirs.Map is null || dirs.At < DateTime.Now.AddMinutes(-10)) dirs = (DateTime.Now, []); if (dirs.Map.TryGetValue(system, out var hit)) return hit; }
        var names = def.Folders.ToHashSet(StringComparer.OrdinalIgnoreCase); var roots = settings.ExtraFolders.Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).SelectMany(d => new[] { "Games", "ROMs", @"Emulation\roms", @"Emulation\ROMs" }.Select(n => Path.Combine(d.RootDirectory.FullName, n)))).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase); var opt = new EnumerationOptions { IgnoreInaccessible = true }; var l = new List<string>();
        foreach (var r in roots) foreach (var con in Directory.EnumerateDirectories(r, "*", opt).Prepend(r).Where(d => names.Contains(Path.GetFileName(d).Replace(" ", "").Replace("-", "")))) foreach (var d in Directory.EnumerateDirectories(con, "*", opt).Take(2000)) { l.Add(d); l.AddRange(Directory.EnumerateDirectories(d, "*", opt).Take(20)); }
        lock (ids) return dirs.Map[system] = l;
    }

    // ---------- building ----------
    /// <summary>Checks the copy, unpacks it when the project asks for that, and runs the project's own setup step.</summary>
    public async Task Build(string id, string? tile)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id) ?? throw new IOException("This one sets itself up."); if (Paths.Testing && !Paths.TestBuilds) throw new IOException("Blocked while testing.");
        Run(id, c.Name, async (job, ct) =>
        {
            var game = GameOf(c, s, tile); var asked = s.Asked(game, c.Inputs);
            foreach (var i in asked.Where(i => i.Dumps.Count > 0 && c.Inputs.ContainsKey(i.Id) && !c.Good.Contains(i.Id)))
            {
                var p = Disc.DataTrack(c.Inputs[i.Id]); if (!File.Exists(p)) continue; var size = new FileInfo(p).Length; job.Total = 1000; Stage(job, "checking"); long told = 0;
                var crc = await Task.Run(() => Copies.Crc(p, x => { job.Done = (long)(x * 1000); if (Environment.TickCount64 - told > 250) { told = Environment.TickCount64; Changed?.Invoke(job); } }, ct), ct); if (i.Dumps.Any(d => d.Crc == crc.ToString("x") && (d.Size == 0 || d.Size == size))) c.Good.Add(i.Id); Log.Info($"recomp copy crc32={crc:x8} known={c.Good.Contains(i.Id)}");
            }
            foreach (var i in asked.Where(i => i.Extract != null && c.Inputs.TryGetValue(i.Id, out var f) && File.Exists(f)))
            {
                var to = Target(c, i); if (File.Exists(Path.Combine(to, ".unpacked"))) continue; var src = c.Inputs[i.Id]; Room(to, new FileInfo(src).Length); job.Total = 1000; Stage(job, "copying"); long told = 0; if (new DirectoryInfo(to) is { Exists: true, LinkTarget: not null }) Directory.Delete(to);
                await Task.Run(() => { using var d = Disc.Open(src) ?? throw new IOException("That disc image couldn't be opened."); d.Extract(to, x => { job.Done = (long)(x * 1000); if (Environment.TickCount64 - told > 250) { told = Environment.TickCount64; Changed?.Invoke(job); } }, ct); File.WriteAllText(Path.Combine(to, ".unpacked"), src); }, ct);
            }
            if (s.Prepare is { } pr) { await Step(job, c, s, pr, game, ct); c.Built[game ?? ""] = c.Tag; }
            c.Exe = new Places(c.Dir, c.Inputs, Pad()).Program(s.Program) ?? c.Exe; Save(); AddEntries(c, s); job.EntryId = lib.All.FirstOrDefault(e => e.Recomp == id && (tile is null || e.RecompGame == tile))?.Id;
        });
    }
    static void Room(string dir, long need) { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!); if (d.AvailableFreeSpace < need + (1L << 30)) throw new IOException($"Not enough free space on {d.Name}. This needs about {(need + (1L << 30)) / 1_000_000_000.0:0.#} GB."); }

    async Task Step(Job job, Copy c, Setup s, Prepare pr, string? game, CancellationToken ct)
    {
        var at = PlacesFor(c, s); var exe = at.Program(pr.Program) ?? throw new IOException("Its setup program is missing from this release."); Room(c.Dir, 0); var tmp = Path.Combine(c.Dir, ".recomplauncher-tmp"); try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { } Directory.CreateDirectory(tmp); Directory.CreateDirectory(at.Data);
        var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in at.Fill(pr.Args).Concat(at.Fill(pr.Options.Where(o => c.Options.GetValueOrDefault(o.Id, o.Default)).SelectMany(o => o.Args)))) info.ArgumentList.Add(a);
        Env(info, at, pr.Env); foreach (var k in new[] { "TEMP", "TMP", "TMPDIR" }) info.Environment[k] = tmp;
        var started = DateTime.UtcNow; var last = new Queue<string>(); var log = Path.Combine(at.Data, "setup.log"); (string Id, string Why)? wrong = null; var heard = Environment.TickCount64; job.Total = 0; job.Done = 0; job.Note = pr.Label; Stage(job, "preparing"); long told = 0; await using var w = new StreamWriter(log, false) { AutoFlush = true }; var gate = new object();
        void Line(string? t)
        {
            if (t is null) return; heard = Environment.TickCount64; t = Regex.Replace(t, @"\x1b\[[0-9;?]*[A-Za-z]", "").TrimEnd(); if (t.Length == 0) return;
            lock (gate)
            {
                w.WriteLine(t); if (Regex.Match(t, @"^progress\s+([\d.]+)\s*(.*)$") is { Success: true } m && double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v)) { job.Total = 1000; job.Done = (long)(Math.Clamp(v, 0, 1) * 1000); if (m.Groups[2].Value.Trim() is { Length: > 0 } x) job.Note = x.Length > 140 ? x[..140] : x; if (Environment.TickCount64 - told > 200) { told = Environment.TickCount64; Changed?.Invoke(job); } return; }
                if (Regex.Match(t, @"^wrong-input\s+([\w-]+)\s*(.*)$") is { Success: true } b) { wrong = (b.Groups[1].Value, b.Groups[2].Value); return; }
                last.Enqueue(t); while (last.Count > 6) last.Dequeue();
            }
        }
        using var tree = new ProcessTree(); using var p = Process.Start(info) ?? throw new IOException("Its setup step didn't start."); tree.Add(p); p.StandardInput.Close(); p.OutputDataReceived += (_, e) => Line(e.Data); p.ErrorDataReceived += (_, e) => Line(e.Data); p.BeginOutputReadLine(); p.BeginErrorReadLine(); Log.Info($"recomp setup step: {Path.GetFileName(exe)} for {c.Id}");
        try
        {
            while (!p.HasExited) { await Task.Delay(400, ct); if (Environment.TickCount64 - heard > 3_600_000) throw new IOException("Its setup step hasn't said anything for an hour, so it was stopped."); }
            await Task.WhenAny(p.WaitForExitAsync(ct), Task.Delay(3000, ct)); // the last lines; a program it left running can hold the pipe open
            if (p.ExitCode != 0)
            {
                if (wrong is { } x && s.Inputs.FirstOrDefault(i => i.Id == x.Id) is { } bad) { c.Inputs.Remove(x.Id); Save(); job.Input = x.Id; throw new IOException(x.Why.Length > 0 ? x.Why : $"That isn't the right file for {bad.Label}."); }
                string tail; lock (gate) tail = string.Join("\n", last); throw new IOException($"Its setup step stopped with code {p.ExitCode}." + (tail.Length > 0 ? "\n" + tail : ""));
            }
            // Some projects hand the real work to another program and return early.
            bool Fresh() => pr.Done.All(d => at.At(d) is { } f && (File.Exists(f) || Directory.Exists(f)) && Written(f) >= started.AddSeconds(-2)); var cpu = 0L; var idle = Environment.TickCount64; var already = job.Done >= 1000;
            while (pr.Done.Count > 0 && !already && !Fresh() && tree.Look() is { Running: > 0 } now) { if (now.Cpu != cpu || heard > idle) { cpu = now.Cpu; idle = Environment.TickCount64; } if (Environment.TickCount64 - idle > 600_000) break; await Task.Delay(1000, ct); }
            if (pr.Done.Count > 0 && !Finished(c, s)) { string tail; lock (gate) tail = string.Join("\n", last); throw new IOException("Its setup step finished, but the files it was making never appeared." + (tail.Length > 0 ? "\n" + tail : "")); }
            tree.Release();
        }
        catch { tree.Kill(); throw; }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
    static DateTime Written(string f) => File.Exists(f) ? File.GetLastWriteTimeUtc(f) : Directory.GetLastWriteTimeUtc(f);
    void Env(ProcessStartInfo info, Places at, Dictionary<string, string> extra)
    {
        info.Environment["RECOMPLAUNCHER"] = "1"; info.Environment["RECOMPLAUNCHER_VERSION"] = "1.0"; info.Environment["RECOMPLAUNCHER_MODE"] = "bigpicture"; info.Environment["RECOMPLAUNCHER_PAD"] = Pad(); info.Environment["RECOMPLAUNCHER_DATA"] = at.Data;
        foreach (var (k, v) in extra) if (Regex.IsMatch(k, "^[A-Za-z_][A-Za-z0-9_]*$") && !Regex.IsMatch(k, "^(PATH|PATHEXT|COMSPEC|SYSTEMROOT|WINDIR|TEMP|TMP)$", RegexOptions.IgnoreCase) && at.Fill(v) is { } x) info.Environment[k] = x;
    }

    // ---------- playing ----------
    public void Start(Entry e, Session session)
    {
        var c = Have(e.Recomp ?? "") ?? throw new LaunchException("This recomp isn't installed any more."); var s = SetupFor(c.Id).GetAwaiter().GetResult(); if (s != null && Missing(c, s, e.RecompGame) is { Length: > 0 }) throw new LaunchException("It needs setting up first.") { Setup = c.Id };
        var at = s is null ? new Places(c.Dir, c.Inputs, Pad()) : PlacesFor(c, s); var exe = s is null ? c.Exe : at.Program(s.Program) ?? c.Exe; if (exe is null || !File.Exists(exe)) throw new LaunchException("Its program is gone. Install it again from the store.");
        var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false }; Directory.CreateDirectory(at.Data); var game = s is null ? null : GameOf(c, s, e.RecompGame);
        if (s != null && !c.Skipped)
        {
            foreach (var i in s.Asked(game, c.Inputs)) if (c.Inputs.TryGetValue(i.Id, out var src)) Place(c, i, src);
            Write(c, s, at); var args = s.Args.Concat(s.Games.FirstOrDefault(g => g.Id == game)?.Args ?? []); foreach (var a in at.Fill(args).Concat(at.Fill(SettingArgs(c, s)))) info.ArgumentList.Add(a);
        }
        Env(info, at, s?.Env ?? []); session.Dirs.Add(c.Dir); session.ExePath = exe; session.OwnDiscord = s?.OwnDiscord == true;
        if (!string.IsNullOrWhiteSpace(e.ExtraArgs)) foreach (var a in Split(e.ExtraArgs)) info.ArgumentList.Add(a);
        Process p; try { p = Process.Start(info) ?? throw new LaunchException("It didn't start."); }
        catch (System.ComponentModel.Win32Exception x) when (x.NativeErrorCode == 740) { try { p = Process.Start(new ProcessStartInfo(exe, string.Join(' ', info.ArgumentList.Select(Quote))) { WorkingDirectory = info.WorkingDirectory, UseShellExecute = true })!; } catch (System.ComponentModel.Win32Exception) { throw new LaunchException("Windows asked for permission and the request was declined."); } }
        catch (System.ComponentModel.Win32Exception x) { throw new LaunchException("Windows couldn't start it: " + x.Message); }
        session.RootPid = (uint)p.Id; _ = Watch(p, e, s);
    }
    internal static string Quote(string a) => a.Length > 0 && !a.Any(x => x is ' ' or '\t' or '"') ? a : "\"" + Regex.Replace(a, @"(\\*)(""|$)", m => m.Groups[1].Value + m.Groups[1].Value + (m.Groups[2].Length > 0 ? "\\\"" : "")) + "\"";
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern nint CommandLineToArgvW(string s, out int n);
    static List<string> Split(string line) { var p = CommandLineToArgvW("x " + line, out var n); if (p == 0) return []; try { return [.. Enumerable.Range(1, Math.Max(0, n - 1)).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * nint.Size))!)]; } finally { Marshal.FreeHGlobal(p); } }
    async Task Watch(Process p, Entry e, Setup? s)
    {
        try { using (p) { await p.WaitForExitAsync(); var code = p.ExitCode.ToString(); if (s?.ExitCodes.GetValueOrDefault(code) is { } why && why != "ok") Trouble?.Invoke(e, why); Log.Info($"recomp {e.Name} closed with {code}"); } } catch (Exception x) when (x is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    /// <summary>Puts a picked file where the project wants it: a link when it's on the same drive, a copy otherwise.</summary>
    static void Place(Copy c, SetupInput i, string src)
    {
        if (i.Extract != null && File.Exists(src)) return; if (i.Into is null && i.Destination is null) return; string In(string p) { var f = Path.GetFullPath(Path.Combine(c.Dir, p)); return Util.Under(f, c.Dir) && f.Length > c.Dir.Length ? f : throw new LaunchException("Its setup file points outside its own folder."); }
        if (Directory.Exists(src))
        {
            if (i.Into is null) return; var to = In(i.Into); if (Util.Under(src, to)) return; var d = new DirectoryInfo(to); if (d.LinkTarget is { } was) { if (Util.Norm(was).Equals(Util.Norm(src), StringComparison.OrdinalIgnoreCase)) return; d.Delete(); } else if (d.Exists) { if (d.EnumerateFileSystemInfos().Any()) return; d.Delete(); }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!); using var mk = Process.Start(new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", to, src }, UseShellExecute = false, CreateNoWindow = true }); mk?.WaitForExit(10_000); return;
        }
        var file = i.Destination != null ? In(i.Destination) : Path.Combine(In(i.Into!), i.Name ?? Path.GetFileName(src)); var a = new FileInfo(src); if (new FileInfo(file) is { Exists: true } b && b.Length == a.Length && b.LastWriteTimeUtc == a.LastWriteTimeUtc) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.Delete(file); if (i.Destination is null && CreateHardLinkW(file, src, 0)) return; File.Copy(src, file, true); File.SetLastWriteTimeUtc(file, a.LastWriteTimeUtc);
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool CreateHardLinkW(string to, string from, nint sec);

    // ---------- settings ----------
    Config? Open(Setup s, Places at, string id) => s.Config.FirstOrDefault(f => f.Id == id) is { } c && at.Pick(c.File) is { } p ? new Config(p, c.Format) : null;
    /// <summary>What the project asks to have in its settings file before every start.</summary>
    static void Write(Copy c, Setup s, Places at)
    {
        foreach (var f in s.Config)
            try
            {
                if (at.Pick(f.File) is not { } p) continue; var cfg = new Config(p, f.Format); string? V(string v) => at.Fill(v) is { } x ? x == v ? v : Escape(f.Format, x) : null;
                if (cfg.IsNew) foreach (var (k, v) in f.New) if (V(v) is { } x) cfg.Set(k, x); foreach (var (k, v) in f.Ensure) if (cfg.Get(k) is null or "" or "\"\"" && V(v) is { } x) cfg.Set(k, x); foreach (var (k, v) in f.Always) if (V(v) is { } x) cfg.Set(k, x);
                if (f.GamePath is { } g && at.Fill("{input:game}") is { } path) cfg.Set(g, f.Format == "ini" ? path : JsonSerializer.Serialize(path, Json.Opt)); cfg.Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"recomp settings {c.Id}: {e.Message}"); }
    }
    static string Escape(string format, string v) => format != "ini" && v.Contains('\\') ? Regex.Replace(v, @"\\+", @"\\") : v;
    static List<string> SettingArgs(Copy c, Setup s)
    {
        var l = new List<string>(); foreach (var x in s.Settings.Where(x => x.In == "args")) { if (!c.Picks.TryGetValue(x.Id, out var v)) { if (x.Choices.Count > 0) l.AddRange(x.Choices[0].Args); continue; } l.AddRange(x.Slider is { } sl ? x.Args.Select(a => a.Replace("{value}", v)) : (x.Choices.FirstOrDefault(o => o.Label == v) ?? x.Choices[0]).Args); }
        return l;
    }
    public async Task<object> Settings(string id)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id); if (s is null) return Array.Empty<object>(); var at = PlacesFor(c, s); var files = new Dictionary<string, Config?>(); var l = new List<object>();
        Config? F(string f) { if (!files.TryGetValue(f, out var x)) { try { x = Open(s, at, f); } catch (IOException e) { Log.Warn(e.Message); x = null; } files[f] = x; } return x; }
        foreach (var x in s.Settings)
        {
            string? Now(string k) => F(x.In)?.Get(k) ?? s.Config.FirstOrDefault(f => f.Id == x.In)?.New.GetValueOrDefault(k) ?? x.Defaults.GetValueOrDefault(k); if (x.In != "args" && F(x.In) is null) continue; var on = x.When.All(w => Now(w.Key) is { } v && w.Value.Any(o => Config.Same(v, o)));
            if (x.Slider is { } sl) { var t = x.In == "args" ? c.Picks.GetValueOrDefault(x.Id) : Now(sl.Key); var v = double.TryParse(t?.Trim('"'), System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.TryParse(x.Defaults.GetValueOrDefault(sl.Key), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : sl.Min; l.Add(new { x.Id, x.Label, x.Help, x.Group, advanced = x.Advanced || s.AdvancedGroups.Contains(x.Group ?? ""), on, min = sl.Min, max = sl.Max, step = sl.Step, value = v, text = Printf.Num(sl.Format, v) }); continue; }
            var at2 = x.In == "args" ? Math.Max(0, x.Choices.FindIndex(o => o.Label == c.Picks.GetValueOrDefault(x.Id))) : x.Choices.FindIndex(o => o.Set.Count > 0 && o.Set.All(k => Now(k.Key) is { } v && Config.Same(v, k.Value)));
            l.Add(new { x.Id, x.Label, x.Help, x.Group, advanced = x.Advanced || s.AdvancedGroups.Contains(x.Group ?? ""), on, choices = x.Choices.Select(o => o.Label), pick = at2, raw = at2 < 0 && x.Choices[0].Set.Keys.FirstOrDefault() is { } k0 ? Now(k0)?.Trim('"') : null });
        }
        return l;
    }
    public async Task<object> SetSetting(string id, string setting, int? choice, double? value)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id) ?? throw new IOException("This one has its own settings."); var x = s.Settings.First(o => o.Id == setting); var at = PlacesFor(c, s); var t = value is { } v && x.Slider is { } sl ? Printf.Num(sl.Format, Math.Clamp(v, sl.Min, sl.Max)) : null;
        if (x.In == "args") { c.Picks[setting] = t ?? x.Choices[choice!.Value].Label; Save(); return await Settings(id); }
        var f = Open(s, at, x.In) ?? throw new IOException("Its settings file can't be found."); if (f.IsNew) foreach (var (k, n) in s.Config.First(o => o.Id == x.In).New) if (at.Fill(n) is { } y) f.Set(k, y);
        if (t != null) f.Set(x.Slider!.Key, f.Get(x.Slider.Key)?.StartsWith('"') == true ? $"\"{t}\"" : t); else foreach (var (k, n) in x.Choices[choice!.Value].Set) f.Set(k, n); f.Save(); return await Settings(id);
    }
    static readonly Regex Helper = new(@"launch|config|setting|option|setup|updat|manager|builder|tool|editor", RegexOptions.IgnoreCase | RegexOptions.Compiled), NoHelper = new(@"^unins|uninstall|crash|redist|vc_?red|dxsetup|report|7z|ffmpeg|python|node$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Lazy<string?> TheirApp = new(() => new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles }.SelectMany(f => new[] { "RecompLauncher", @"Programs\RecompLauncher", "recomplauncher" }.Select(d => Path.Combine(Environment.GetFolderPath(f), d))).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*recomp*launcher*.exe")).FirstOrDefault(f => !NoHelper.IsMatch(Path.GetFileNameWithoutExtension(f))));
    /// <summary>What a rebuilt game brought along besides itself, and whether there's a newer one. Works for ones Summa only found, too.</summary>
    public object Tools(Entry e, string? repo, bool fromStore)
    {
        var c = Have(e.Recomp ?? ""); var dir = c?.Dir ?? e.InstallDir ?? Path.GetDirectoryName(e.Launch.Target); var main = c?.Exe ?? (e.Launch.Type == "exe" ? e.Launch.Target : null); if (!Directory.Exists(dir)) dir = null;
        var found = new List<string>(); if (dir != null) try { found = [.. Directory.EnumerateFiles(dir, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true }).Where(f => !f.Equals(main, StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(f) is var n && Helper.IsMatch(n) && !NoHelper.IsMatch(n)).Take(6)]; } catch (IOException) { }
        if (main != null && File.Exists(main)) found.Insert(0, main);
        var r = c != null ? Catalog.Get(c.Id) : repo != null ? Catalog.ByRepo(repo) : Match(e); var mine = c is { Theirs: false };
        var newer = c != null && r != null && r.Tag.Length > 0 && r.Tag != c.Tag && c.Installed < r.Released.ToLocalTime() && !c.Id.StartsWith("own-");
        return new { dir, programs = found.Select(f => new { path = f, name = Path.GetFileName(f), main = f == main }), version = c?.Tag is "own" or "" ? null : c?.Tag, latest = r?.Version ?? r?.Tag, update = newer, by = mine ? "summa" : c is { Theirs: true } && r != null ? "launcher" : r != null && !fromStore ? "store" : "none", launcher = TheirApp.Value, store = r?.Id };
    }
    Recomp? Match(Entry e) { var k = Titles.Key(e.Name); return Catalog.Cached.Where(x => Titles.Key(x.Name) == k && (e.Origin is null || x.System == e.Origin)).Take(2).ToList() is [var one] ? one : null; }
    /// <summary>Starts one of the programs from <see cref="Tools"/>, as it comes: none of our options, so its own menus open.</summary>
    public void RunTool(Entry e, string path)
    {
        var dir = Have(e.Recomp ?? "")?.Dir ?? e.InstallDir ?? Path.GetDirectoryName(e.Launch.Target)!; var full = Path.GetFullPath(path);
        if (!File.Exists(full) || !(Util.Under(full, dir) || full == TheirApp.Value)) throw new IOException("That program is gone.");
        if (Paths.Testing) { Log.Info($"test: would open {full}"); return; }
        try { using var _ = Process.Start(new ProcessStartInfo(full) { WorkingDirectory = Path.GetDirectoryName(full), UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception x) { throw new IOException(x.NativeErrorCode == 1223 ? "Windows asked for permission and the request was declined." : "Windows couldn't start it: " + x.Message); }
    }
    /// <summary>A folder to show in Files, or null once something was cleared.</summary>
    public async Task<string?> Act(string id, string action)
    {
        var c = Have(id) ?? throw new IOException("That isn't installed."); var s = await SetupFor(id) ?? throw new IOException("This one has nothing like that."); var a = s.Actions.First(x => x.Id == action); var at = PlacesFor(c, s);
        if (a.Open is { } o) { var p = at.Pick(s.Folders.GetValueOrDefault(o) ?? []) ?? throw new IOException("That folder can't be found."); Directory.CreateDirectory(p); return p; }
        var parts = a.Clear!.Split('/', 2); var dir = at.Pick(s.Folders.GetValueOrDefault(parts[0]) ?? []); if (dir != null && parts.Length > 1) dir = Path.GetFullPath(Path.Combine(dir, parts[1])); if (dir is null || !Util.Under(dir, c.Dir) || Util.Norm(dir).Equals(Util.Norm(c.Dir), StringComparison.OrdinalIgnoreCase)) throw new IOException("Summa only clears folders inside the game's own.");
        if (Directory.Exists(dir)) { Files.FileService.Recycle([dir]); Directory.CreateDirectory(dir); } return null;
    }

    // ---------- saves ----------
    static string SaveDir(Copy c, string? game) => Path.Combine(Root, ".saves", c.Id + (game is null ? "" : "--" + game));
    IEnumerable<string> SavePaths(Copy c, string? game) { var s = Local(c) ?? (File.Exists(About(c.Id)) ? Setup.Parse(File.ReadAllText(About(c.Id))) : null); if (s is null) yield break; var at = PlacesFor(c, s); foreach (var p in (s.Games.FirstOrDefault(g => g.Id == game)?.Saves ?? s.Saves ?? [])) if (at.At(p) is { } f) yield return f; }
    static readonly string[] NotSaves = [".exe", ".dll", ".iso", ".zip", ".7z", ".pak", ".bin.gz", ".pdb"];
    static IEnumerable<(int Slot, string Rel, FileInfo File)> SaveFiles(List<string> paths)
    {
        for (var i = 0; i < paths.Count; i++)
        {
            var p = paths[i]; var name = Path.GetFileName(p); var dir = Path.GetDirectoryName(p)!; IEnumerable<string> l = name.Contains('*') ? Directory.Exists(dir) ? Directory.EnumerateFiles(dir, name) : [] : File.Exists(p) ? [p] : Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }) : []; var from = Directory.Exists(p) ? p : dir;
            foreach (var f in l) { var rel = Path.GetRelativePath(from, f); if (rel.Split('\\')[..^1].Any(x => x.Equals("cache", StringComparison.OrdinalIgnoreCase) || x == ".recomplauncher-tmp")) continue; var info = new FileInfo(f); if (info.Length <= 64 << 20 && !NotSaves.Contains(info.Extension.ToLowerInvariant()) && info.Name != "setup.log") yield return (i, rel, info); }
        }
    }
    /// <summary>Copies the saves when they changed since the last copy. The newest ten are kept.</summary>
    public bool Backup(Copy c, string why, string? game = null)
    {
        try
        {
            var files = SaveFiles([.. SavePaths(c, game)]).Take(20_000).ToList(); if (files.Count == 0) return false; var sig = Util.Hash(string.Join("|", files.Select(f => $"{f.Slot}{f.Rel}{f.File.Length}{f.File.LastWriteTimeUtc.Ticks}"))); var dir = SaveDir(c, game); var mark = Path.Combine(dir, "last.txt"); if (File.Exists(mark) && File.ReadAllText(mark) == sig) return false;
            Directory.CreateDirectory(dir); var to = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip"); using (var z = ZipFile.Open(to + ".part", ZipArchiveMode.Create)) foreach (var f in files) { var e = z.CreateEntry($"{f.Slot}/{f.Rel.Replace('\\', '/')}"); e.LastWriteTime = f.File.LastWriteTime; using var o = e.Open(); using var i = new FileStream(f.File.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); i.CopyTo(o); }
            File.Move(to + ".part", to, true); File.WriteAllText(mark, sig); foreach (var old in Directory.GetFiles(dir, "*.zip").OrderDescending().Skip(10)) File.Delete(old); Log.Info($"recomp saves {c.Id}: {files.Count} files, {why}"); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"recomp saves {c.Id}: {e.Message}"); return false; }
    }
    /// <summary>After a session.</summary>
    public void Over(Entry e) { if (e.Recomp is { } id && Have(id) is { } c) { var s = SetupFor(id).GetAwaiter().GetResult(); Backup(c, "after playing", s is null ? null : GameOf(c, s, e.RecompGame) is { } g && s.Games.FirstOrDefault(x => x.Id == g)?.Saves != null ? g : null); } }
    string? SaveKey(Copy c, Setup? s, string? tile) => s is not null && GameOf(c, s, tile) is { } g && s.Games.FirstOrDefault(x => x.Id == g)?.Saves != null ? g : null;
    public async Task<object> Saves(string id, string? tile) { var c = Have(id)!; var dir = SaveDir(c, SaveKey(c, await SetupFor(id), tile)); return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.zip").OrderDescending().Select(f => new { name = Path.GetFileName(f), at = File.GetLastWriteTime(f), size = new FileInfo(f).Length }).ToList() : []; }
    public async Task Restore(string id, string? tile, string name)
    {
        var c = Have(id)!; var game = SaveKey(c, await SetupFor(id), tile); var f = Path.Combine(SaveDir(c, game), Path.GetFileName(name)); if (!File.Exists(f)) throw new IOException("That copy is gone."); var paths = SavePaths(c, game).ToList(); Backup(c, "before restoring", game);
        using var z = ZipFile.OpenRead(f); foreach (var e in z.Entries.Where(e => e.Name.Length > 0))
        {
            var cut = e.FullName.Split('/', 2); if (cut.Length < 2 || !int.TryParse(cut[0], out var slot) || slot >= paths.Count) continue; var p = paths[slot]; var folder = !Path.GetFileName(p).Contains('*') && !(File.Exists(p) || Path.HasExtension(p) && !Directory.Exists(p) && cut[1] == Path.GetFileName(p)); var root = folder ? p : Path.GetDirectoryName(p)!; var to = Path.GetFullPath(Path.Combine(root, cut[1])); if (!Util.Under(to, root)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!); e.ExtractToFile(to, true);
        }
        File.Delete(Path.Combine(SaveDir(c, game), "last.txt"));
    }
}
