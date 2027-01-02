using System.IO;
using Summa.Core;

namespace Summa.Library;

internal sealed class LibraryService
{
    /// <summary>Computers, whose games often do want a pointer.</summary>
    static readonly System.Text.RegularExpressions.Regex PointAndClick = new("dos|scumm|amiga|atari_st|mac|pc98|pc_98|windows|commodore|x68000|msx|zx|cdi|cd_i");
    readonly Settings settings; readonly object gate = new();
    readonly Dictionary<string, Entry> entries = [];
    public IReadOnlyList<SystemDef> Systems { get; }
    public IReadOnlyList<EmuDef> Emulators { get; }
    public KnownPrograms Known { get; }
    CancellationTokenSource? scan; Dictionary<string, Entry>? byExe; List<Entry>? byDir;
    static string DbPath => Path.Combine(Paths.Data, "library.json");

    public event Action? Changed;
    public event Action<object>? Progress;
    public bool Scanning => scan != null;

    public LibraryService(Settings s)
    {
        settings = s;
        Systems = Json.Load<List<SystemDef>>(Paths.Bundled("systems.json")) ?? [];
        Emulators = Json.Load<List<EmuDef>>(Paths.Bundled("emulators.json")) ?? [];
        Known = Json.Load<KnownPrograms>(Paths.Bundled("known.json")) ?? new();
        foreach (var e in Json.Load<List<Entry>>(DbPath) ?? []) entries[e.Id] = e;
        foreach (var e in Json.Load<List<Entry>>(AtticPath) ?? []) attic[e.Id] = e;
        // Turning the pointer on for a warning in front of a console game used to be kept for the game, and then the pointer had its controller.
        if (settings.Healed < 1) { foreach (var e in entries.Values.Where(e => e.Kind == Kind.Rom && e.Input == "mouse" && !PointAndClick.IsMatch(e.System ?? ""))) e.Input = "auto"; settings.Healed = 1; if (entries.Count > 0) { Save(); settings.Save(); } }
        Log.Info($"library: {entries.Count} entries");
    }

    /// <summary>Play time and notes for games that went away, in case they come back.</summary>
    readonly Dictionary<string, Entry> attic = []; static string AtticPath => Path.Combine(Paths.Data, "attic.json");
    void SaveAttic() { lock (AtticPath) Json.Save(AtticPath, attic.Values.ToList()); }
    static bool Worth(Entry e) => !e.Manual && (e.PlaySeconds > 0 || e.PlayCount > 0 || e.ExtraArgs != null || e.Emulator != null || e.Favorite || e.Hidden || e.Status != null || e.Notes != null || e.Edits != null || e.Score != null || e.CustomName != null || e.Lists != null || e.Actions != null || e.Hooks != null || e.Game != null);

    public List<Entry> All { get { lock (gate) return [.. entries.Values]; } }
    public Entry? Get(string id) { lock (gate) return entries.GetValueOrDefault(id); }
    public void Save() { List<Entry> l; lock (gate) l = [.. entries.Values]; lock (DbPath) Json.Save(DbPath, l); }
    void Touched() { byExe = null; byDir = null; Save(); Changed?.Invoke(); }

    public void Update(string id, Action<Entry> f) { lock (gate) { if (!entries.TryGetValue(id, out var e)) return; f(e); } Touched(); }
    public void UpdateMany(IEnumerable<string> ids, Action<Entry> f) { lock (gate) foreach (var id in ids) if (entries.TryGetValue(id, out var e)) f(e); Touched(); }
    public void Remove(string id) { lock (gate) entries.Remove(id); Touched(); }
    /// <summary>Takes something out of the library for good. Scans leave it out until it's put back in Settings.</summary>
    public void Banish(IEnumerable<string> ids) { lock (gate) foreach (var id in ids) if (entries.Remove(id, out var e)) { if (!e.Manual) settings.Removed[id] = e.CustomName ?? e.Name; if (Worth(e)) attic[id] = e; } settings.Save(); SaveAttic(); Touched(); }
    public Entry Add(Entry e)
    {
        lock (gate) { if (entries.TryGetValue(e.Id, out var old)) e.KeepUserData(old); if (e.Added == default) e.Added = DateTime.Now; entries[e.Id] = e; }
        Touched(); return e;
    }

    /// <summary>A scan can find another program in an imported recomp's folder. That's the same game, so it becomes the recomp's tile and hands over its playtime and favourite.</summary>
    internal void FoldRecomps()
    {
        lock (gate)
        {
            var mine = entries.Values.Where(e => e.Recomp != null && e.InstallDir != null).ToList(); if (mine.Count == 0) return;
            foreach (var e in entries.Values.Where(e => e.Recomp is null && !e.Manual && (e.Source is "pc" or "startmenu") && (e.Kind is Kind.Game or Kind.Port) && e.InstallDir != null).ToList())
            {
                var to = mine.Where(m => Util.Under(e.InstallDir!, m.InstallDir!)).ToList(); if (to.Count == 0) continue;
                if (to.Count == 1 && Worth(e) && !Worth(to[0])) to[0].KeepUserData(e); entries.Remove(e.Id);
            }
        }
        Touched();
    }

    /// <summary>Which library game does a running program belong to? Used for games started outside Summa.</summary>
    public Entry? GameByExe(string exe)
    {
        if (exe.Length == 0) return null;
        var map = byExe; var dirs = byDir;
        if (map is null || dirs is null)
        {
            var all = All; map = new(StringComparer.OrdinalIgnoreCase);
            foreach (var e in all) if (e.Launch.Type == "exe") map.TryAdd(e.Launch.Target, e);
            dirs = [.. all.Where(e => e.InstallDir != null && Kind.Playable(e.EffectiveKind))]; byExe = map; byDir = dirs;
        }
        if (map.TryGetValue(exe, out var hit)) return Kind.Playable(hit.EffectiveKind) || hit.Input != "auto" ? hit : null;
        return dirs.FirstOrDefault(e => Util.Under(exe, e.InstallDir!));
    }

    // ---------- scanning ----------
    public void CancelScan() { scan?.Cancel(); if (settings.SearchDue) { settings.SearchDue = false; settings.Save(); } }
    public async Task Scan(bool full)
    {
        if (Interlocked.CompareExchange(ref scan, new CancellationTokenSource(), null) != null) return;
        var ct = scan!.Token; var started = DateTime.Now;
        try { await Task.Run(() => DoScan(full, ct)); }
        catch (Exception e) { Log.Error("scan", e); }
        finally
        {
            scan = null; if (Interlocked.Exchange(ref missed, 0) == 1) try { await Task.Run(Refresh); } catch (Exception e) { Log.Error("stores after the scan", e); }
            Progress?.Invoke(new { running = false }); Changed?.Invoke(); Log.Info($"scan full={full} took {(DateTime.Now - started).TotalSeconds:0.0}s");
        }
    }

    /// <summary>Steam writes the moment of installing as the last time played. That isn't playing, so it's left out.</summary>
    public static DateTime? ReallyPlayed(DateTime? last, DateTime? unplayed) => last is { } l && unplayed is { } u && (l - u).Duration() < TimeSpan.FromMinutes(5) ? null : last;
    /// <summary>What the stores say: what's installed, and what belongs to the player but isn't.</summary>
    (List<Entry> Here, List<Entry> Owned, List<string> Skip) FromStores(bool only = false)
    {
        var store = Stores.All(only); var skip = LeaveOut(store, settings.StoresOff); store = Dedupe(store);
        if (settings.ImportPlaytime) { var t = Owned.SteamTimes(); foreach (var e in store) if (e.Source == "steam" && e.SteamAppId != null && t.TryGetValue(e.SteamAppId, out var x)) (e.StorePlay, e.StoreLast) = (x.Seconds, ReallyPlayed(x.Last, e.Unplayed)); }
        // Games you own but haven't installed. A title is listed once for each store it's in; Editions brings those together.
        static string At(Entry e) => e.Source + "|" + Titles.Key(e.Name);
        var here = store.Where(e => e.Installed && e.Kind == Kind.Game && e.Source != "startmenu").Select(At).ToHashSet(); var ids = store.Select(e => e.Id).ToHashSet();
        var others = Owned.All(settings.ArtOnline).Where(e => !ids.Contains(e.Id) && !Off(e.Source)).ToList(); foreach (var e in others.Where(e => e.Installed)) here.Add(At(e));
        if (settings.ImportPlaytime) { var t = Owned.SteamTimes(); foreach (var e in others) if (e.Source == "steam" && t.TryGetValue(e.SteamAppId!, out var x)) (e.StorePlay, e.StoreLast) = x; } else foreach (var e in others) e.StorePlay = 0;
        others = [.. others.Where(e => e.Installed || !here.Contains(At(e))).GroupBy(At).Select(g => g.OrderByDescending(e => e.Installed).First())];
        return (store, others, skip);
    }
    /// <summary>A store the player turned off in the set-up or in Settings.</summary>
    public bool Off(string store) => settings.StoresOff.Contains(store);
    /// <summary>Takes out what belongs to stores that are off, along with Start menu shortcuts to it. Says which folders a search of the drives has to walk past, or the same games come back as programs.</summary>
    internal static List<string> LeaveOut(List<Entry> all, List<string> off)
    {
        if (off.Count == 0) return [];
        var dirs = all.Where(e => off.Contains(e.Source) && e.Kind != Kind.Launcher && e.InstallDir != null).Select(e => e.InstallDir!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        all.RemoveAll(e => e.Kind != Kind.Launcher && (off.Contains(e.Source) || e.Source == "startmenu" && dirs.Any(d => Util.Under(e.Launch.Target, d)))); return dirs;
    }
    /// <summary>Somebody signed in to a store or changed which ones count while a scan was busy. It began with the old list, so the stores are asked again after it.</summary>
    int missed;
    readonly object refreshing = new();
    /// <summary>Asks only the stores again, which takes a second or two instead of a walk over the drives. Says whether anything came or went.</summary>
    public bool Refresh()
    {
        if (Scanning) { missed = 1; return false; }
        lock (refreshing)
        {
            var (store, others, _) = FromStores(true); List<Entry> now = [.. store, .. others]; static bool Theirs(Entry e) => !e.Manual && Stores.Names.Contains(e.Source); now.RemoveAll(e => !Theirs(e));
            lock (gate)
            {
                if (Scanning) { missed = 1; return false; } var was = entries.Values.Where(Theirs).Select(e => (e.Id, e.Installed)).ToHashSet(); if (was.SetEquals(now.Where(e => !settings.Removed.ContainsKey(e.Id)).Select(e => (e.Id, e.Installed)))) return false;
                Merge(now, e => !Theirs(e));
            }
        }
        FoldRecomps(); SaveAttic(); Touched(); return true;
    }

    void DoScan(bool full, CancellationToken ct)
    {
        if (full && !settings.SearchDue) { settings.SearchDue = true; settings.Save(); }
        Progress?.Invoke(new { running = true, full, stage = "stores", games = 0, folders = 0 });
        var (store, others, skip) = FromStores();
        lock (gate) Merge([.. store, .. others], e => e.Source is "pc" or "rom" || e.Manual || e.Source is "github" or "recomp");
        Touched();

        var scanner = new DiskScanner(Systems, Emulators, Known, settings);
        List<string> roots;
        if (full) roots = [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && Ready(d)).Select(d => d.RootDirectory.FullName), .. settings.ExtraFolders.Where(Directory.Exists)];
        else roots = [.. settings.ExtraFolders.Concat(QuickRoots()).Select(Util.Norm).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)];
        // Drop roots that sit inside other roots so nothing is walked twice.
        roots = [.. roots.Where(r => !roots.Any(o => !o.Equals(r, StringComparison.OrdinalIgnoreCase) && Util.Under(r, o)))];

        var owned = store.Where(e => e.InstallDir != null && e.Source is not "startmenu").Select(e => e.InstallDir!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in Stores.SteamLibraries()) owned.Add(Path.Combine(lib, "steamapps")); owned.UnionWith(Store.Direct.Unfinished()); owned.UnionWith(skip);
        using (new Timer(_ => Progress?.Invoke(new { running = true, full, stage = "disks", folders = scanner.Folders, roms = scanner.RomCount, exes = scanner.ExeCount, at = scanner.Current }), null, 400, 400))
            scanner.Walk(roots, owned, ct);
        if (ct.IsCancellationRequested) return; NoteSystemFiles(scanner.SystemFiles, full);

        Progress?.Invoke(new { running = true, full, stage = "sorting", folders = scanner.Folders, roms = scanner.RomCount, exes = scanner.ExeCount });
        Classify(store, scanner);
        var exes = store.Where(e => e.Launch.Type == "exe").Select(e => e.Launch.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var programs = scanner.Programs(exes, owned);
        // The same title from a store and from a folder is one game; the store copy launches more reliably.
        var titles = store.Where(e => Rank(e.Source) < 4 && e.Kind == Kind.Game).Select(e => Titles.Key(e.Name)).ToHashSet();
        store.RemoveAll(e => e.Source == "startmenu" && titles.Contains(Titles.Key(e.Name)));
        var have = store.Where(e => e.Kind is Kind.Game or Kind.Launcher).Select(e => Titles.Key(e.Name)).ToHashSet();
        programs = Dedupe([.. programs.Where(p => p.Kind is not (Kind.Game or Kind.Launcher) || !have.Contains(Titles.Key(p.Name)))]);
        programs = [.. programs.GroupBy(p => p.Kind == Kind.Launcher ? "launcher:" + p.Name : p.Id).Select(g => g.OrderBy(p => p.Launch.Target.Length).First())];
        Disambiguate([.. store, .. programs]);
        var ports = programs.Where(p => p.Kind is Kind.Port or Kind.Game && p.InstallDir != null).Select(p => p.InstallDir!).ToList();
        var roms = GroupRoms(scanner.Roms.Where(r => r.InSystemFolder || !ports.Any(d => Util.Under(r.Path, d)))); // a recomp's own data isn't a ROM collection
        lock (gate)
        {
            Merge([.. store, .. others], e => e.Source is "pc" or "rom" or "github" or "recomp" || e.Manual);
            bool Seen(Entry e) => roots.Any(r => Util.Under(Where(e), r));
            Merge([.. programs, .. roms], e => e.Manual || e.Source is not ("pc" or "rom") || !Seen(e) && StillThere(e));
        }
        FoldRecomps(); SaveAttic();
        if (full) { settings.LastFullScan = DateTime.Now; settings.SearchDue = false; settings.Save(); }
        Log.Info($"scan: {scanner.Folders} folders, {scanner.ExeCount} exes -> {programs.Count} programs, {scanner.RomCount} rom files -> {roms.Count} games");
        Touched();
    }
    static string SystemFilesPath => Path.Combine(Paths.Data, "system-files.json"); List<string>? systemFiles;
    /// <summary>Where the last searches saw what may be a console's start-up files. They're only offered when a game asks for one.</summary>
    public List<string> SystemFiles { get { lock (SystemFilesPath) return [.. systemFiles ??= Json.Load<List<string>>(SystemFilesPath) ?? []]; } }
    void NoteSystemFiles(IEnumerable<string> seen, bool full) { var was = full ? [] : SystemFiles; lock (SystemFilesPath) { systemFiles = [.. was.Concat(seen).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]; Json.Save(SystemFilesPath, systemFiles); } }
    static bool Ready(DriveInfo d) { try { return d.IsReady; } catch { return false; } }
    static string Where(Entry e) => e.Files?[0].Path ?? e.Launch.Target;
    static bool StillThere(Entry e) { var p = Where(e); var root = Path.GetPathRoot(p); return File.Exists(p) || (root is { Length: > 0 } && !Directory.Exists(root)); } // unplugged drive: keep it

    IEnumerable<string> QuickRoots()
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && Ready(d)))
            foreach (var n in new[] { "Games", "Emulation", "ROMs", "Emulators", "Ports" }) yield return Path.Combine(d.RootDirectory.FullName, n);
        foreach (var dir in All.Where(e => e.Kind == Kind.Rom && e.Files != null).Select(e => Path.GetDirectoryName(e.Files![0].Path)!).Distinct(StringComparer.OrdinalIgnoreCase)) yield return dir;
    }

    /// <summary>Replaces scanned entries while keeping favourites, playtime and everything else the player set.</summary>
    internal void Merge(List<Entry> fresh, Func<Entry, bool> keep)
    {
        var next = new Dictionary<string, Entry>();
        foreach (var e in entries.Values) if (keep(e)) next[e.Id] = e; else if (Worth(e)) attic[e.Id] = e;
        foreach (var e in fresh)
        {
            if (settings.Removed.ContainsKey(e.Id)) continue;
            if (entries.TryGetValue(e.Id, out var old) || attic.TryGetValue(e.Id, out old)) { if (old.Manual || old.Source is "github" or "recomp") { next[e.Id] = old; continue; } e.KeepUserData(old); }
            else { e.PlaySeconds = Math.Max(e.PlaySeconds, e.StorePlay); e.LastPlayed ??= e.StoreLast; }
            if (e.Added == default) e.Added = DateTime.Now;
            next[e.Id] = e; attic.Remove(e.Id);
        }
        entries.Clear(); foreach (var (k, v) in next) entries[k] = v;
    }

    /// <summary>Gives Start menu shortcuts a real category: many of them are launchers, emulators or games.</summary>
    void Classify(List<Entry> store, DiskScanner scanner)
    {
        foreach (var e in store.Where(e => e.Source == "startmenu"))
        {
            var fn = Path.GetFileName(e.Launch.Target);
            if (scanner.EmulatorFor(fn) is { } emu) { e.Kind = Kind.Emulator; e.EmulatorId = emu.Id; e.Name = emu.Name; }
            else if (Known.Launcher(fn) is { } l) { e.Kind = Kind.Launcher; e.Name = l; }
            else if (Known.Port(fn) != null) e.Kind = Kind.Port;
            else if (scanner.LooksLikeGame(e.Launch.Target)) { e.Kind = Kind.Game; e.Name = scanner.BetterName(e.Name, e.Launch.Target); }
        }
    }

    /// <summary>Two copies of Dolphin need telling apart: "Dolphin (PrimeHack)".</summary>
    static void Disambiguate(List<Entry> all)
    {
        foreach (var g in all.Where(e => e.Kind is Kind.Emulator or Kind.Port).GroupBy(e => e.Kind + e.Name).Where(g => g.Count() > 1))
            foreach (var e in g)
            {
                var folder = Path.GetFileName(Path.GetDirectoryName(e.Launch.Target)) ?? "";
                for (var d = Path.GetDirectoryName(e.Launch.Target); d != null && folder.ToLowerInvariant() is "pack" or "bin" or "us_pc" or "build" or "x64" or "release"; d = Path.GetDirectoryName(d)) folder = Path.GetFileName(Path.GetDirectoryName(d)) ?? "";
                if (folder.Length > 0 && Titles.Key(folder) != Titles.Key(e.Name)) e.Name += $" ({folder})";
            }
    }

    static int Rank(string s) => s switch { "steam" => 0, "epic" => 1, "gog" => 1, "xbox" => 1, "ea" => 2, "ubisoft" => 2, "battlenet" => 2, "amazon" or "itch" or "humble" or "rockstar" or "riot" or "legacy" => 2, "msstore" => 3, "startmenu" => 4, _ => 5 };
    static List<Entry> Dedupe(List<Entry> l)
    {
        var kept = new List<Entry>(); var ids = new HashSet<string>(); var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var dirs = new List<string>(); var emus = new HashSet<string>();
        foreach (var e in l.OrderBy(e => Rank(e.Source)).ThenBy(e => e.Launch.Args?.Length ?? 0).ThenBy(e => e.Launch.Target.Length))
        {
            if (!ids.Add(e.Id)) continue;
            if (e.Launch.Type == "exe" && !exes.Add(e.Launch.Target + (e.Launch.Args?.Contains("--app") == true ? e.Launch.Args : ""))) continue;
            if (e.Source is "startmenu" or "ea" or "ubisoft" && dirs.Any(d => Util.Under(e.InstallDir ?? e.Launch.Target, d))) continue; // the store already listed it
            if (e.Source is not ("startmenu" or "pc") && e.InstallDir is { Length: > 3 } dir) dirs.Add(dir);
            kept.Add(e);
        }
        return kept;
    }

    List<Entry> GroupRoms(IEnumerable<DiskScanner.RomHit> hits)
    {
        var list = new List<Entry>();
        foreach (var g in hits.GroupBy(h => (h.System, Key: Titles.Key(NameOf(h)))))
        {
            var ordered = g.DistinctBy(h => h.Path.ToLowerInvariant()).OrderByDescending(h => Titles.Preference(h.Stem)).ThenBy(h => Titles.DiscNumber(h.Stem) ?? 0).ThenBy(h => Rank2(h.Path)).ThenBy(h => h.Path.Length).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var best = ordered[0];
            list.Add(new Entry
            {
                Id = Util.Hash($"rom:{g.Key.System}:{g.Key.Key}"), Name = NameOf(best), Kind = Kind.Rom, Source = "rom", System = g.Key.System,
                Files = [.. ordered.Select(h => new RomFile { Path = h.Path, Label = Titles.VersionLabel(h.Stem) })], Launch = new() { Type = "rom", Target = best.Path },
            });
        }
        return list;
        static int Rank2(string p) => Path.GetExtension(p).ToLowerInvariant() switch { ".m3u" => 0, ".cue" or ".gdi" => 1, ".chd" => 2, _ => 3 };
        static string NameOf(DiskScanner.RomHit h)
        {
            if (h.Title != null) return h.Title;
            var n = Titles.Clean(h.Stem);
            return Titles.IsGeneric(n) ? Titles.Clean(Path.GetFileName(Path.GetDirectoryName(h.Path)) ?? n) : n;
        }
    }

    int sizing;
    /// <summary>How much room each game takes, worked out quietly after a scan.</summary>
    public async Task Measure()
    {
        if (Interlocked.Exchange(ref sizing, 1) == 1) return;
        try
        {
            var got = new Dictionary<string, long>();
            await Task.Run(() =>
            {
                foreach (var e in All.Where(e => e.Installed && e.Size == 0 && Kind.Playable(e.EffectiveKind)))
                    try
                    {
                        if (e.Files is { Count: > 0 } f) got[e.Id] = f.Sum(x => File.Exists(x.Path) ? new FileInfo(x.Path).Length : 0);
                        else if (e.InstallDir is { Length: > 3 } d && Directory.Exists(d)) got[e.Id] = new DirectoryInfo(d).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(x => x.Length);
                    }
                    catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            });
            if (got.Count > 0) { UpdateMany(got.Keys, e => e.Size = got[e.Id]); Log.Info($"measured {got.Count} games"); }
        }
        finally { sizing = 0; }
    }

    // ---------- emulators ----------
    public sealed record EmuChoice(string Key, string Name, string Exe, EmuProfile Profile, string? Core, string EmulatorId = "", bool Managed = false, string? OldKey = null)
    {
        /// <summary>Tells two copies of the same emulator apart.</summary>
        public string Folder => Path.GetDirectoryName(Exe)!;
    }
    static string Copy(string id, string exe) => $"{id}@{Util.Hash(exe.ToLowerInvariant())[..8]}";

    /// <summary>Does Summa have an emulator of its own for this system? Then only that is used, so nobody else's settings get in the way.</summary>
    public Func<string, bool> Supplied = _ => false;
    /// <summary>Every way to run a system, best first.</summary>
    public List<EmuChoice> EmulatorsFor(string system)
    {
        var def = Systems.FirstOrDefault(s => s.Id == system); var list = new List<(int Rank, EmuChoice C)>(); var own = Supplied(system);
        foreach (var e in All.Where(e => e.EffectiveKind == Kind.Emulator && e.EmulatorId != null && File.Exists(e.Launch.Target)))
        {
            var emu = Emulators.FirstOrDefault(x => x.Id == e.EmulatorId); if (emu is null) continue;
            var dir = Path.GetDirectoryName(e.Launch.Target)!; var pref = def?.Emulators.IndexOf(emu.Id) ?? -1; var rank = pref < 0 ? 50 : pref * 10;
            var managed = Emulation.Backends.Manages(emu.Id, e.Launch.Target); if (managed) rank -= 1000; else if (own && !Emulation.Backends.Owned(e.Launch.Target)) continue;
            if (emu.Id == "retroarch")
            {
                var i = 0;
                foreach (var core in def?.Cores ?? [])
                {
                    i++; if (!managed && !File.Exists(Path.Combine(dir, "cores", core + "_libretro.dll"))) continue; // ours fetches cores when they're needed
                    var exts = emu.Profiles.FirstOrDefault(p => p.Core == core)?.Exts ?? [];
                    list.Add((rank + i, new((managed ? "marquee:retroarch" : Copy("retroarch", e.Launch.Target)) + ":" + core, $"RetroArch{(managed ? " by Summa" : "")} ({core.Replace('_', ' ')})", e.Launch.Target, new(core, "", $"-f {(managed ? "--appendconfig marquee.cfg " : "")}-L \".\\cores\\{core}_libretro.dll\" \"{{ImagePath}}\"", [system], exts, [], core), core, emu.Id, managed, "retroarch:" + core)));
                }
                continue;
            }
            var fn = Path.GetFileName(e.Launch.Target);
            var prof = emu.Profiles.FirstOrDefault(p => p.Systems.Contains(system) && System.Text.RegularExpressions.Regex.IsMatch(fn, p.Exe, System.Text.RegularExpressions.RegexOptions.IgnoreCase) && p.Files.All(f => File.Exists(Path.Combine(dir, f))))
                    ?? emu.Profiles.FirstOrDefault(p => p.Systems.Contains(system) && System.Text.RegularExpressions.Regex.IsMatch(fn, p.Exe, System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (prof != null) list.Add((rank, new(managed ? "marquee:" + emu.Id : Copy(emu.Id, e.Launch.Target), managed ? emu.Name + " by Summa" : emu.Name, e.Launch.Target, !managed ? prof : emu.Id switch { "pcsx2" => prof with { Args = "-batch -nogui -fullscreen -fastboot -- \"{ImagePath}\"" }, "dolphin" => prof with { Args = $"-u \"{Emulation.Backends.DolphinUser}\" " + prof.Args }, _ => prof }, null, emu.Id, managed, emu.Id)));
        }
        if (!own) foreach (var c in settings.CustomEmulators.Where(c => c.Systems.Contains(system) && File.Exists(c.Exe))) list.Add((40, new(Copy("own", c.Exe), c.Name, c.Exe, new(c.Name, "", c.Args, [system], [], [], null), null, "own")));
        return [.. list.OrderBy(x => x.Rank).ThenByDescending(x => x.C.Exe.Split('\\')[^2].Contains(x.C.Name, StringComparison.OrdinalIgnoreCase)).ThenByDescending(x => Stamp(x.C.Exe)).Select(x => x.C)];
    }
    static DateTime Stamp(string p) { try { return File.GetLastWriteTime(p); } catch { return default; } }

    public EmuChoice? Pick(Entry e)
    {
        var all = EmulatorsFor(e.System ?? "");
        return Find(all, e.Emulator) ?? Find(all, settings.SystemEmulator.GetValueOrDefault(e.System ?? "")) ?? all.FirstOrDefault();
    }
    /// <summary>Choices saved before 0.3 name the emulator but not which copy.</summary>
    internal static EmuChoice? Find(List<EmuChoice> all, string? key) => key is null ? null : all.FirstOrDefault(c => c.Key == key) ?? all.FirstOrDefault(c => !c.Managed && c.OldKey == key);
    /// <summary>Summa ranks emulators it can vouch for. For the ones it stays out of, the player says which copy to use.</summary>
    public bool MustAsk(Entry e) => Store.Policy.HandsOff(e.System) && EmulatorsFor(e.System!) is { Count: > 1 } all && Find(all, e.Emulator) is null && Find(all, settings.SystemEmulator.GetValueOrDefault(e.System!)) is null;

    /// <summary>
    /// Looks for an emulator in the places people put them, in case it arrived since the last scan. Much quicker than searching the whole PC.
    /// </summary>
    public bool Hunt(string system)
    {
        if (Systems.FirstOrDefault(s => s.Id == system) is null || scan != null) return false;
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f); var user = F(Environment.SpecialFolder.UserProfile);
        var roots = QuickRoots().Where(r => r.Length > 3 && Path.GetDirectoryName(r)?.Length == 3).Concat([F(Environment.SpecialFolder.DesktopDirectory), Path.Combine(user, "Downloads"), F(Environment.SpecialFolder.MyDocuments), F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ApplicationData), Path.Combine(F(Environment.SpecialFolder.LocalApplicationData), "Programs"), .. settings.ExtraFolders])
            .Where(r => r.Length > 0).Select(Util.Norm).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
        roots = [.. roots.Where(r => !roots.Any(o => !o.Equals(r, StringComparison.OrdinalIgnoreCase) && Util.Under(r, o)))];
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20)); var scanner = new DiskScanner(Systems, Emulators, Known, settings); scanner.Walk(roots, [], limit.Token);
        var wanted = Emulators.Where(x => x.Profiles.Any(p => p.Systems.Contains(system))).Select(x => x.Id).ToHashSet(); var have = All.Select(e => e.Launch.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = scanner.Programs([], []).Where(e => e.EmulatorId is { } id && wanted.Contains(id) && !have.Contains(e.Launch.Target)).ToList();
        foreach (var e in fresh) Add(e);
        Log.Info($"looked for {system} emulators: {fresh.Count} new"); return fresh.Count > 0;
    }
}
