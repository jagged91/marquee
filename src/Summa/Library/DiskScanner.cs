using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Summa.Core;

namespace Summa.Library;

internal sealed class KnownPrograms
{
    public Dictionary<string, string> Launchers { get; set; } = [];
    public Dictionary<string, string> Ports { get; set; } = [];
    List<(Regex, string)>? l, p;
    static List<(Regex, string)> C(Dictionary<string, string> d) => [.. d.Select(kv => (new Regex(kv.Key, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), kv.Value))];
    public string? Launcher(string exe) => (l ??= C(Launchers)).FirstOrDefault(x => x.Item1.IsMatch(exe)).Item2;
    public string? Port(string exe) => (p ??= C(Ports)).FirstOrDefault(x => x.Item1.IsMatch(exe)).Item2;
}

/// <summary>
/// Walks every fixed drive once, collecting programs and ROMs together. Programs are grouped by the folder they
/// were installed to so a game with fourteen .exe files shows up as one game, not fourteen.
/// </summary>
internal sealed class DiskScanner(IReadOnlyList<SystemDef> systems, IReadOnlyList<EmuDef> emus, KnownPrograms known, Settings settings)
{
    public sealed record Exe(string Path, long Size);
    public sealed record RomHit(string System, string Path, string Stem, string? Title = null, bool InSystemFolder = false);

    readonly ConcurrentBag<Exe> exes = [];
    readonly ConcurrentBag<RomHit> roms = [];
    readonly ConcurrentDictionary<string, string> manifests = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, byte> romRoots = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentBag<string> systemFiles = [];
    /// <summary>Files that look like a console's own start-up files. Only their names and sizes were looked at.</summary>
    public IEnumerable<string> SystemFiles => systemFiles;
    long folders; public long Folders => folders; public int RomCount => roms.Count; public int ExeCount => exes.Count;
    public string Current { get; private set; } = "";
    public IEnumerable<RomHit> Roms => roms;
    public IEnumerable<string> RomRoots => romRoots.Keys;

    readonly Dictionary<string, SystemDef> byFolder = systems.SelectMany(s => s.Folders.Select(f => (f, s))).GroupBy(x => x.f, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().s, StringComparer.OrdinalIgnoreCase);

    /// <summary>Extensions that mean one console and nothing else, so they count wherever they're found.</summary>
    static readonly Dictionary<string, string> Distinct = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nes"] = "nintendo_nes", ["sfc"] = "nintendo_super_nes", ["smc"] = "nintendo_super_nes", ["z64"] = "nintendo_64", ["n64"] = "nintendo_64", ["v64"] = "nintendo_64", ["gba"] = "nintendo_gameboyadvance",
        ["gbc"] = "nintendo_gameboycolor", ["gb"] = "nintendo_gameboy", ["nds"] = "nintendo_ds", ["3ds"] = "nintendo_3ds", ["cci"] = "nintendo_3ds", ["nsp"] = "nintendo_switch", ["nsz"] = "nintendo_switch",
        ["xci"] = "nintendo_switch", ["xcz"] = "nintendo_switch", ["wbfs"] = "nintendo_wii", ["wua"] = "nintendo_wiiu", ["wux"] = "nintendo_wiiu", ["wud"] = "nintendo_wiiu", ["cxi"] = "nintendo_3ds", ["cia"] = "nintendo_3ds", ["3dsx"] = "nintendo_3ds", ["gdi"] = "sega_dreamcast", ["fds"] = "nintendo_famicom_disk",
        ["a26"] = "atari_2600", ["a78"] = "atari_7800", ["lnx"] = "atari_lynx", ["pce"] = "nec_turbografx_16", ["ngc"] = "snk_neogeopocket_color", ["wsc"] = "bandai_wonderswan_color", ["32x"] = "sega_32x", ["gg"] = "sega_gamegear", ["sms"] = "sega_mastersystem",
    };
    static readonly HashSet<string> DiscExts = new(StringComparer.OrdinalIgnoreCase) { "iso", "rvz", "gcm", "gcz", "ciso", "cue" };

    static readonly HashSet<string> SkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "Windows.old", "$WinREAgent", "$SysReset", "Recovery", "PerfLogs", "Config.Msi", "MSOCache", "WindowsApps", "WpSystem", "WinSxS", "node_modules", ".git", ".svn", ".vs", ".cargo", ".rustup", ".nuget", ".gradle", ".m2", ".npm", ".cache", ".conda", ".docker", ".vscode",
        "__pycache__", "site-packages", "venv", ".venv", "msys64", "cygwin64", "Windows Kits", "Reference Assemblies", "Package Cache", "Common Files", "dotnet", "Microsoft SDKs", "MSBuild", "Temp", "tmp", "Installer", "Crashpad", "GPUCache", "Code Cache", "Windows Defender", "WindowsPowerShell", "Windows NT", "Windows Mail", "Internet Explorer",
        "ModifiableWindowsApps", "EdgeUpdate", "EdgeWebView", "EdgeCore", "NVIDIA Corporation", "MobileSync", "WUDownloadCache", "inetpub", "drivers", "DriverStore", "Uninstall Information", "OneDriveTemp", "msdownld.tmp", "$WINDOWS.~BT", "$Windows.~WS", "User Data", "Service Worker", "IndexedDB", "_CommonRedist", "CommonRedist", "Redist", "Redistributables", "DirectXRedist", "__Installer", "XboxGames", "AMD", "Drivers", "NVIDIA",
    };
    static readonly HashSet<string> SkipInRoms = new(StringComparer.OrdinalIgnoreCase) { "media", "images", "videos", "manuals", "downloaded_media", "saves", "states", "savestates", "bios", "firmware", "textures", "Load", "cheats", "graphicPacks", "gameProfiles", "controllerProfiles", "shaderCache", "mlc01", "nand", "sys", "system", "patches", "CFG", "scripts", "NVDATA" };

    public void Walk(IEnumerable<string> roots, HashSet<string> ownedDirs, CancellationToken ct)
    {
        var skipFull = new HashSet<string>(ownedDirs, StringComparer.OrdinalIgnoreCase) { Paths.Data.TrimEnd('\\') };
        foreach (var e in settings.ExcludedFolders) skipFull.Add(Util.Norm(e));
        // Leaving a folder out also counts when the search would have started there, or somewhere inside it.
        roots = [.. roots.Where(r => !settings.ExcludedFolders.Any(e => Util.Under(Util.Norm(r), Util.Norm(e))))];
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var s in new[] { "Packages", "Microsoft", "Temp", "NVIDIA", "Comms", "ConnectedDevicesPlatform" }) skipFull.Add(Path.Combine(local, s));
        skipFull.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft"));
        // One worker group per drive: parallel seeks on the same disk only slow a hard drive down.
        Task.WaitAll([.. roots.GroupBy(r => Path.GetPathRoot(r) ?? r, StringComparer.OrdinalIgnoreCase).Select(g => Task.Factory.StartNew(() =>
        {
            var stack = new ConcurrentStack<(string Dir, SystemDef? Sys, int Depth)>(g.Select(r => (r, SystemOf(r), 0)));
            var active = 0;
            Task.WaitAll([.. Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
            {
                while (!ct.IsCancellationRequested)
                {
                    Interlocked.Increment(ref active);
                    if (stack.TryPop(out var x)) { try { Visit(x.Dir, x.Sys, x.Depth, stack, skipFull); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } Interlocked.Decrement(ref active); }
                    else { Interlocked.Decrement(ref active); if (Volatile.Read(ref active) == 0 && stack.IsEmpty) return; Thread.Sleep(2); }
                }
            }, TaskCreationOptions.LongRunning))]);
        }, TaskCreationOptions.LongRunning))]);
    }

    /// <summary>Looks inside a single folder, even one of ours that a normal scan leaves alone.</summary>
    public void WalkOnly(string dir)
    {
        var stack = new ConcurrentStack<(string, SystemDef?, int)>([(dir, null, 0)]);
        while (stack.TryPop(out var x)) try { Visit(x.Item1, x.Item2, x.Item3, stack, []); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    SystemDef? SystemOf(string dir)
    {
        for (var d = new DirectoryInfo(dir); d?.Parent != null; d = d.Parent) if (byFolder.TryGetValue(d.Name, out var s) && RomParent(d.Parent.Name)) return s;
        return null;
    }
    static bool RomParent(string n) => n.Contains("rom", StringComparison.OrdinalIgnoreCase) || n.Equals("games", StringComparison.OrdinalIgnoreCase) || n.Contains("emulat", StringComparison.OrdinalIgnoreCase) || n.Contains("consoles", StringComparison.OrdinalIgnoreCase);

    static readonly EnumerationOptions Opt = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };
    void Visit(string dir, SystemDef? sys, int depth, ConcurrentStack<(string, SystemDef?, int)> stack, HashSet<string> skip)
    {
        if (Interlocked.Increment(ref folders) % 64 == 0) Current = dir;
        List<FileInfo> files = []; List<DirectoryInfo> dirs = [];
        foreach (var i in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Opt))
            if (i is FileInfo f) files.Add(f); else dirs.Add((DirectoryInfo)i);

        if (TitleFolder(dir, files, dirs, sys)) return;

        foreach (var f in files)
        {
            var ext = f.Extension.TrimStart('.').ToLowerInvariant();
            if (ext == "exe") { if (f.Length > 40_000) exes.Add(new(f.FullName, f.Length)); }
            else if (f.Name.Equals("recomplauncher.json", StringComparison.OrdinalIgnoreCase)) manifests[dir] = f.FullName;
        }
        CollectRoms(dir, files, sys); CollectSystemFiles(dir, files);

        if (depth > 24) return;
        foreach (var d in dirs)
        {
            if (SkipNames.Contains(d.Name) || d.Name.StartsWith('.') || (d.Attributes & FileAttributes.ReparsePoint) != 0 || skip.Contains(d.FullName)) continue;
            if (sys != null && SkipInRoms.Contains(d.Name)) { if (d.Name.ToLowerInvariant() is "bios" or "firmware" or "system" or "sys") try { CollectSystemFiles(d.FullName, [.. d.EnumerateFiles("*", Opt)]); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } continue; }
            var next = sys;
            if (byFolder.TryGetValue(d.Name, out var s) && (sys is null ? RomParent(Path.GetFileName(dir)) : s != sys && RomParent(Path.GetFileName(dir)))) next = s;
            stack.Push((d.FullName, next, depth + 1));
        }
    }

    // ---------- games that are folders rather than files ----------
    bool TitleFolder(string dir, List<FileInfo> files, List<DirectoryInfo> dirs, SystemDef? sys)
    {
        bool D(string n) => dirs.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        FileInfo? F(string n) => files.FirstOrDefault(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (D("code") && D("content") && D("meta"))
        {
            var rpx = SafeFirst(Path.Combine(dir, "code"), "*.rpx"); if (rpx is null) return false;
            string? title = null, id = null;
            try { var x = XDocument.Load(Path.Combine(dir, "meta", "meta.xml")).Root!; title = x.Element("longname_en")?.Value.Replace("\n", " "); id = x.Element("title_id")?.Value; } catch { }
            if (id is null || !(id.StartsWith("0005000E", StringComparison.OrdinalIgnoreCase) || id.StartsWith("0005000C", StringComparison.OrdinalIgnoreCase))) Hit("nintendo_wiiu", rpx, Path.GetFileName(dir), title);
            return true;
        }
        if (D("PS3_GAME"))
        {
            var sfo = Probe.Sfo(Path.Combine(dir, "PS3_GAME", "PARAM.SFO")); var boot = Path.Combine(dir, "PS3_GAME", "USRDIR", "EBOOT.BIN");
            if (File.Exists(boot)) { Hit("sony_playstation3", boot, Path.GetFileName(dir), sfo.GetValueOrDefault("TITLE")); return true; }
        }
        if (F("PARAM.SFO") is { } p && D("USRDIR") && dir.Contains(@"dev_hdd0\game", StringComparison.OrdinalIgnoreCase))
        {
            var sfo = Probe.Sfo(p.FullName); var boot = Path.Combine(dir, "USRDIR", "EBOOT.BIN");
            if (File.Exists(boot) && sfo.GetValueOrDefault("CATEGORY") is "HG") Hit("sony_playstation3", boot, Path.GetFileName(dir), sfo.GetValueOrDefault("TITLE"));
            return true;
        }
        if (F("eboot.bin") is { } eb && D("sce_sys"))
        {
            var sfo = Probe.Sfo(Path.Combine(dir, "sce_sys", "param.sfo")); var vita = sfo.GetValueOrDefault("TITLE_ID")?.StartsWith("PCS") == true;
            if (sfo.GetValueOrDefault("CATEGORY") is not ("gp" or "ac")) Hit(vita ? "sony_vita" : "sony_playstation4", eb.FullName, Path.GetFileName(dir), sfo.GetValueOrDefault("TITLE"));
            return true;
        }
        if (F("default.xex") is { } xex) { Hit("xbox360", xex.FullName, Path.GetFileName(dir)); return true; }
        if (Path.GetFileName(dir).ToUpperInvariant() is "00007000" or "000D0000" && files.Where(f => f.Extension.Length == 0).FirstOrDefault(f => Probe.IsXboxPackage(f.FullName)) is { } pkg)
        {
            Hit("xbox360", pkg.FullName, Path.GetFileName(Path.GetDirectoryName(dir)!), Probe.XboxPackageTitle(pkg.FullName)); return true;
        }
        return false;
    }
    static string? SafeFirst(string dir, string pat) { try { return Directory.EnumerateFiles(dir, pat).FirstOrDefault(); } catch { return null; } }

    void CollectSystemFiles(string dir, List<FileInfo> files)
    {
        if (systemFiles.Count > 4000 || Emulation.Backends.OffLimits(dir)) return; var home = SystemFolder.IsMatch(dir);
        foreach (var f in files) if (LooksLikeSystemFile(f.Name, f.Length, home)) systemFiles.Add(f.FullName);
    }
    static readonly Regex SystemFolder = new(@"\\[^\\]*(bios|firmware)[^\\]*$|\\(system|sys)(\\[^\\]+)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>Names as the emulators know them, the update file for the PlayStation 3, and anything of the right sort in a folder for such files.</summary>
    internal static bool LooksLikeSystemFile(string name, long size, bool home)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant(); if (ext == ".pup") return size > 10 << 20; if (size is < 256 or > 24 << 20 || ext is not (".bin" or ".rom" or ".bios" or ".img" or ".dat" or ".pce" or ".min" or ".zip" or ".ic1" or ".nv" or "")) return false;
        return home && ext.Length > 0 || ext != ".zip" && Regex.IsMatch(name, @"^(scph|ps2|ps-?\d{2}|psxonpsp|ps1_rom|bios|gba_bios|gbc?_bios|dmg_boot|disksys|sega_?(101|100)|mpr-?\d|saturn|dc_(boot|flash)|flash|syscard|gexpress|pcfx|mcpx|complex|cerbios|evox|xbox|bootrom|lynxboot|7800 bios|5200|atari|coleco|exec|grom|o2rom|kick|neocd|front-?sp1|top-?sp1|neo-?geo|panafz|goldstar|sanyo|firmware|bios[79]|dsi_)", RegexOptions.IgnoreCase) && (size & 255) == 0;
    }

    // ---------- games that are files ----------
    void CollectRoms(string dir, List<FileInfo> files, SystemDef? sys)
    {
        HashSet<string>? tracks = null;
        foreach (var f in files.Where(f => f.Extension.ToLowerInvariant() is ".cue" or ".gdi" or ".m3u" or ".ccd"))
        {
            tracks ??= new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (f.Length > 200_000) continue;
                var ext = f.Extension.ToLowerInvariant();
                foreach (var line in File.ReadLines(f.FullName))
                    if (ext == ".m3u") { if (!line.StartsWith('#')) tracks.Add(Path.GetFileName(line.Trim())); }
                    else if (Regex.Match(line, "\"([^\"]+)\"") is { Success: true } m) tracks.Add(m.Groups[1].Value);
                    else if (ext == ".gdi" && line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: >= 5 } parts) tracks.Add(parts[4]);
                if (ext == ".ccd") { tracks.Add(Path.ChangeExtension(f.Name, ".img")); tracks.Add(Path.ChangeExtension(f.Name, ".sub")); }
            }
            catch { }
        }
        foreach (var f in files)
        {
            var ext = f.Extension.TrimStart('.').ToLowerInvariant(); var stem = Path.GetFileNameWithoutExtension(f.Name);
            if (ext.Length == 0 || f.Length == 0 || tracks?.Contains(f.Name) == true || Titles.IsAddOn(stem) || stem.StartsWith('.')) continue;
            string? found = null;
            if (sys != null && sys.Exts.Contains(ext))
            {
                if (IsBios(stem)) continue;
                found = sys.Id;
                if (ext is "bin" or "md" && sys.Id is "sega_genesis" && !Probe.LooksLikeRom(f.FullName, ext, f.Length)) found = null;
                // Shared GameCube/Wii folders are common; the header knows better than the folder name.
                if (ext is "iso" or "rvz" or "gcm" && sys.Id is "nintendo_gamecube" or "nintendo_wii") found = Probe.DiscSystem(f.FullName) ?? found;
            }
            else if (Distinct.TryGetValue(ext, out var d) && !AddOnFolder.IsMatch(dir) && !AppData.IsMatch(dir) && !BaseRom.IsMatch(stem) && Probe.LooksLikeRom(f.FullName, ext, f.Length) && !IsBios(stem)) found = d;
            else if (sys is null && DiscExts.Contains(ext) && f.Length > (ext == "cue" ? 10 : 20_000_000))
                found = Probe.DiscSystem(ext == "cue" ? FirstTrack(f.FullName) ?? f.FullName : f.FullName);
            if (found != null) Hit(found, f.FullName, stem, null, sys != null);
        }
    }
    static readonly Regex AddOnFolder = new(@"\\[^\\]*\b(dlc|updates?)\b[^\\]*(\\|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex AppData = new(@"^[a-z]:\\(ProgramData|Users\\[^\\]+\\AppData)\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex BaseRom = new(@"^(base|baserom.*|update.*|[a-z0-9]+\.(us|eu|jp|pal|ntsc)(\.\w+)?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled); // inputs that decomps build from
    static bool IsBios(string s) => s.StartsWith("[BIOS]", StringComparison.OrdinalIgnoreCase) || s.ToLowerInvariant() is "neogeo" or "gba_bios" or "bios" or "gbc_bios" or "bios7" or "bios9" or "pgm" or "qsound" || Regex.IsMatch(s, @"^scph\d+", RegexOptions.IgnoreCase);
    static string? FirstTrack(string cue)
    {
        try { var m = Regex.Match(File.ReadAllText(cue), "FILE \"([^\"]+)\""); var p = Path.Combine(Path.GetDirectoryName(cue)!, m.Groups[1].Value); return m.Success && File.Exists(p) ? p : null; } catch { return null; }
    }
    void Hit(string system, string path, string stem, string? title = null, bool inFolder = false)
    {
        roms.Add(new(system, path, stem, string.IsNullOrWhiteSpace(title) ? null : title.Trim(), inFolder));
        romRoots.TryAdd(Path.GetDirectoryName(path)!, 0);
    }

    // ---------- programs ----------
    static readonly Regex NotMain = new(@"(^|[\W_])(unins|uninst|uninstall|setup|install|installer|updater?|patcher|crash|crashpad|report|reporter|bugreport|redist|vcredist|vc_redist|dxsetup|dotnetfx|oalinst|helper|service|svc|daemon|elevat\w*|squirrel|cefprocess|cefsharp|webhelper|webengineprocess|subprocess|notification|diagnostics?|benchmark|config(uration|tool)?|settings|register|activation|cleanup|dedicated|server|editor|sdk|test|cli|cmd|console|debug|convert(er)?|extract(or)?|precompile|dumper|agent|handler|sender|proxy|stub|shim|host|createdump)([\W_]|\d|$)|crashhandler|crashreport|^unins|^vc_?redist|^ue4prereq|^ueprereq|^7z|^ffmpeg|^ffprobe|^python|^node\.exe|^git|^curl|^wget|^aria2|easyanticheat|^eac|^be(service|client)|unitycrash|^notification_helper|^dxwebsetup|^quicksfv", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly HashSet<string> Inner = new(StringComparer.OrdinalIgnoreCase) { "bin", "bin32", "bin64", "binaries", "win32", "win64", "x64", "x86", "x86_64", "release", "debug", "retail", "build", "dist", "out", "exe", "game", "app", "current", "program", "system", "windows", "win", "win-x64", "publish", "net8.0-windows", "wingdk", "client", "shipping", "resources", "portable" };
    static readonly Regex Versioned = new(@"^(app-)?v?\d+(\.\d+)+[\w.-]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    readonly HashSet<string> containers = new(StringComparer.OrdinalIgnoreCase);
    bool IsContainer(string dir)
    {
        if (containers.Count == 0) foreach (var c in Containers()) containers.Add(c);
        if (Path.GetPathRoot(dir)?.TrimEnd('\\') == dir.TrimEnd('\\') || containers.Contains(dir)) return true;
        return Path.GetFileName(dir).ToLowerInvariant() is "games" or "program files" or "program files (x86)" or "emulators" or "emulation" or "apps" or "programs" or "downloads" or "desktop" or "documents" or "projects" or "tools" or "launchers" or "common" or "portable apps" or "backups" or "ports" or "roms" or "new folder" or "misc";
    }
    static IEnumerable<string> Containers()
    {
        foreach (var f in new[] { Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments })
            yield return Environment.GetFolderPath(f);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
    }

    internal string RootOf(string exe)
    {
        var dir = Path.GetDirectoryName(exe)!;
        while (Path.GetDirectoryName(dir) is { } up && !IsContainer(dir) && !IsContainer(up))
        {
            var n = Path.GetFileName(dir);
            if (Inner.Contains(n) || Versioned.IsMatch(n)) { if (n.Equals("binaries", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(Path.GetDirectoryName(up) ?? up, "Engine")) && Path.GetDirectoryName(up) is { } proj && !IsContainer(proj)) { return proj; } dir = up; }
            else break;
        }
        return dir;
    }

    public List<Entry> Programs(HashSet<string> alreadyKnownExes, IReadOnlyCollection<string> ownedDirs)
    {
        var groups = new Dictionary<string, List<Exe>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in exes)
        {
            if (alreadyKnownExes.Contains(e.Path) || Backup.IsMatch(e.Path)) continue;
            var root = RootOf(e.Path);
            (groups.TryGetValue(root, out var l) ? l : groups[root] = []).Add(e);
        }
        // A folder inside another program's folder is part of that program, unless it holds something we recognise.
        var roots = groups.Keys.OrderBy(k => k.Length).ToList(); var top = new List<string>(); var owned = new HashSet<string>(ownedDirs, StringComparer.OrdinalIgnoreCase);
        var knownDirs = alreadyKnownExes.Select(RootOf).Where(d => !IsContainer(d)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in roots)
        {
            var nested = false;
            for (var d = r; d != null && !nested; d = Path.GetDirectoryName(d)) nested = !IsContainer(d) && ((d != r && tops.Contains(d)) || knownDirs.Contains(d) || owned.Contains(d));
            if (nested && (!groups[r].Any(e => Special(Path.GetFileName(e.Path))) || SameProgramAbove(r, groups))) continue;
            tops.Add(r); top.Add(r);
        }
        var found = new ConcurrentBag<Entry>();
        Parallel.ForEach(top, new ParallelOptions { MaxDegreeOfParallelism = 8 }, r =>
        {
            try
            {
                // Loose exes dropped straight into Downloads, Desktop and the like stand on their own.
                if (IsContainer(r)) { foreach (var e in groups[r]) if (Describe(r, [e], true) is { } one) found.Add(one); }
                else if (Describe(r, groups[r], false) is { } entry) found.Add(entry);
            }
            catch (Exception e) { Log.Warn($"describe {r}: {e.Message}"); }
        });
        return [.. found];
    }
    /// <summary>Old PC backups are full of dead programs. ROMs in them still work, so those are kept.</summary>
    static readonly Regex Backup = new(@"\\[^\\]*(backup|windows\.old|old pc)[^\\]*\\", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static bool SameProgramAbove(string r, Dictionary<string, List<Exe>> groups)
    {
        var names = groups[r].Select(e => Path.GetFileName(e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var d = Path.GetDirectoryName(r); d != null; d = Path.GetDirectoryName(d)) if (groups.TryGetValue(d, out var up) && up.Any(e => names.Contains(Path.GetFileName(e.Path)))) return true;
        return false;
    }
    bool Special(string exe) => known.Launcher(exe) != null || known.Port(exe) != null || EmulatorFor(exe) != null;
    public EmuDef? EmulatorFor(string exe) => emuRx.FirstOrDefault(x => x.Rx.IsMatch(exe)).Def;
    readonly List<(Regex Rx, EmuDef Def)> emuRx = [.. emus.SelectMany(e => e.Profiles.Select(p => p.Exe).Distinct().Select(x => (new Regex(x, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), e))).Where(x => x.e.Id is not "localeemulator")];

    Entry? Describe(string root, List<Exe> all, bool loose)
    {
        if (manifests.TryGetValue(root, out var mf) && FromManifest(root, mf) is { } recomp) return recomp;
        var folder = Path.GetFileName(root);
        var folderKey = Titles.Key(Titles.FromFolder(folder));

        foreach (var e in all.OrderBy(e => e.Path.Length))
        {
            var fn = Path.GetFileName(e.Path);
            if (EmulatorFor(fn) is { } emu && (emu.Id != "model2emulator" || File.Exists(Path.Combine(Path.GetDirectoryName(e.Path)!, "EMULATOR.INI")))) return Make(e, emu.Name, Kind.Emulator, root, loose) is var x ? With(x, y => y.EmulatorId = emu.Id) : null;
            if (known.Launcher(fn) is { } ln) return Make(e, ln, Kind.Launcher, root, loose);
        }
        foreach (var e in all) if (known.Port(Path.GetFileName(e.Path)) is { } pn) return Make(e, pn, Kind.Port, root, loose);

        if (loose && Regex.IsMatch(root, @"\\(downloads?|temp|desktop|documents)$", RegexOptions.IgnoreCase)) return null; // installers and one-off downloads
        if (Regex.IsMatch(root, @"redist|gameinput|online services|anti-?cheat|javelin|driver|chipset|\\bios\\|advanced threat", RegexOptions.IgnoreCase)) return null;
        var usable = all.Where(e => !NotMain.IsMatch(Path.GetFileNameWithoutExtension(e.Path))).ToList();
        if (usable.Count == 0) return null;
        var game = !loose && IsGame(root, all);
        Exe? best = null; double bestScore = double.MinValue; FileVersionInfo? bestInfo = null; var bestSub = 0;
        foreach (var e in usable.OrderByDescending(e => e.Size).Take(12))
        {
            var sub = Probe.ExeSubsystem(e.Path); if (sub is not (2 or 3)) continue;
            FileVersionInfo? v = null; try { v = FileVersionInfo.GetVersionInfo(e.Path); } catch { }
            var key = Titles.Key(Path.GetFileNameWithoutExtension(e.Path));
            var score = (sub == 2 ? 40 : 0) + Math.Log2(e.Size / 50_000.0 + 1) * 2 - (e.Path.Count(c => c == '\\') - root.Count(c => c == '\\')) * 4;
            if (key.Length > 2 && folderKey.Length > 2 && (folderKey.Contains(key) || key.Contains(folderKey))) score += 25;
            if (v?.ProductName is { Length: > 2 } pn && Titles.Key(pn) is { Length: > 2 } pk && (folderKey.Contains(pk) || pk.Contains(folderKey))) score += 8;
            if (game && Regex.IsMatch(e.Path, @"-Shipping\.exe$", RegexOptions.IgnoreCase)) score -= 6; // prefer the bootstrap next to the root
            if (score > bestScore) { bestScore = score; best = e; bestInfo = v; bestSub = sub; }
        }
        if (best is null) return null;
        if (!game && Regex.IsMatch($"{bestInfo?.FileDescription} {bestInfo?.ProductName}", @"setup|install|sfx|\bdriver|\bservice\b|\$\(|<", RegexOptions.IgnoreCase)) return null;
        var name = PickName(best, bestInfo, folder, loose || IsContainer(root), game);
        if (!game && bestSub == 3) return null; // command-line tools have no place on a TV
        if (game && Regex.IsMatch(folder + name, "recomp|decomp|-port\\b", RegexOptions.IgnoreCase)) return Make(best, name, Kind.Port, root, loose);
        return Make(best, name, game ? Kind.Game : Kind.Tool, root, loose);
    }
    static Entry With(Entry e, Action<Entry> f) { f(e); return e; }

    static string PickName(Exe e, FileVersionInfo? v, string folder, bool loose, bool game)
    {
        var stem = Path.GetFileNameWithoutExtension(e.Path); var prod = Stores.Trim(v?.ProductName ?? "");
        var bad = prod.Length is < 3 or > 60 || prod.Contains('\\') || Regex.IsMatch(prod, @"^(unity|unreal|bootstrap|microsoft|electron|application|product|todo|game|java|qt|autoit|nw\.?js|godot|adobe|gamemaker|windows|.*operating system)", RegexOptions.IgnoreCase) || prod.Contains(".exe", StringComparison.OrdinalIgnoreCase) || Matching.Maker().IsMatch(prod);
        if (loose) return !bad ? prod : Titles.FromFolder(stem);
        // Game installers name folders better than developers fill in version info.
        if (game && !Titles.IsGeneric(folder) && !Versioned.IsMatch(folder)) return !bad && Titles.Key(prod) == Titles.Key(folder) ? prod : Titles.FromFolder(folder);
        return !bad ? prod : Titles.IsGeneric(folder) || Versioned.IsMatch(folder) ? Titles.FromFolder(stem) : Titles.FromFolder(folder);
    }

    static readonly string[] EngineFiles = ["UnityPlayer.dll", "steam_api64.dll", "steam_api.dll", "GameAssembly.dll", "data.win", "nw.pak", "EOSSDK-Win64-Shipping.dll", "bink2w64.dll", "binkw32.dll", "bink2w32.dll", "GalaxyCSharpGlue.dll", "Galaxy64.dll", "Galaxy.dll", "nvngx_dlss.dll", "amd_fidelityfx_dx12.dll", "PhysX3_x64.dll", "goggame.sdb", "steam_appid.txt", "MicrosoftGame.config", "oo2core_9_win64.dll", "oo2core_8_win64.dll", "oo2core_7_win64.dll", "oo2core_5_win64.dll", "XInput1_3.dll", "xinput1_3.dll", "fmod64.dll", "fmodex.dll", "fmodex64.dll", "bass.dll", "SDL2.dll", "SDL3.dll", "OpenAL32.dll"];
    static readonly HashSet<string> WeakFiles = new(StringComparer.OrdinalIgnoreCase) { "SDL2.dll", "SDL3.dll", "OpenAL32.dll", "bass.dll", "fmod64.dll", "nvngx_dlss.dll", "XInput1_3.dll" };
    static bool IsGame(string root, List<Exe> all)
    {
        var score = 0;
        var inGames = Regex.IsMatch(root, @"\\(games|xboxgames|gog games|gog galaxy\\games|epic games|ea games|riot games|my games)\\[^\\]", RegexOptions.IgnoreCase) || Regex.IsMatch(root, @"^[a-z]:\\games\\", RegexOptions.IgnoreCase);
        if (inGames) score += 2;
        foreach (var dir in all.Select(e => Path.GetDirectoryName(e.Path)!).Append(root).Distinct(StringComparer.OrdinalIgnoreCase).Take(8))
        {
            foreach (var f in EngineFiles) if (File.Exists(Path.Combine(dir, f))) score += WeakFiles.Contains(f) ? 1 : 3;
            try
            {
                if (Directory.EnumerateDirectories(dir, "*_Data").Any(d => File.Exists(Path.Combine(d, "globalgamemanagers")) || File.Exists(Path.Combine(d, "mainData")) || File.Exists(Path.Combine(d, "data.unity3d")))) score += 4;
                if (Directory.EnumerateFiles(dir, "*.pck").Any() || Directory.EnumerateFiles(dir, "goggame-*.info").Any()) score += 3;
                if (!inGames && File.Exists(Path.Combine(dir, "resources", "app.asar")) || !inGames && File.Exists(Path.Combine(dir, "Qt6Core.dll")) || !inGames && File.Exists(Path.Combine(dir, "Qt5Core.dll"))) score -= 2;
            }
            catch { }
        }
        if (Directory.Exists(Path.Combine(root, "Engine", "Binaries"))) score += 4;
        return score >= 2;
    }

    /// <summary>Shortcut names are sometimes just the exe name ("bg3"); the folder usually knows better.</summary>
    public string BetterName(string name, string exe)
    {
        var folder = Titles.FromFolder(Path.GetFileName(RootOf(exe)));
        return !IsContainer(RootOf(exe)) && Titles.Key(name) == Titles.Key(Path.GetFileNameWithoutExtension(exe)) && Titles.Key(folder).Length > Titles.Key(name).Length + 2 && !Titles.IsGeneric(folder) ? folder : name;
    }
    public bool LooksLikeGame(string exe) { var r = RootOf(exe); return !IsContainer(r) && IsGame(r, [new(exe, 0)]); }

    static Entry Make(Exe e, string name, string kind, string root, bool loose) =>
        new() { Id = Util.Hash("exe:" + e.Path), Name = name, Kind = kind, Source = "pc", InstallDir = loose ? null : root, Launch = new() { Target = e.Path, Cwd = Path.GetDirectoryName(e.Path) } };

    /// <summary>recomplauncher.json is a published manifest format that names the game and its start program.</summary>
    static Entry? FromManifest(string root, string file)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file)); var j = doc.RootElement;
            if (!j.TryGetProperty("start", out var start) || !start.TryGetProperty("program", out var pg)) return null;
            var names = pg.ValueKind == JsonValueKind.String ? [pg.GetString()!] : pg.EnumerateArray().Select(x => x.GetString()!).ToArray();
            var exe = names.Where(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Select(n => Path.GetFullPath(Path.Combine(root, n))).FirstOrDefault(p => Util.Under(p, root) && File.Exists(p));
            if (exe is null) return null;
            var args = start.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
            if (args.Any(x => x.Contains("{input:"))) args = []; // needs a file chosen in its own setup screen
            var line = string.Join(' ', args.Select(x => x.Replace("{install}", root)).Select(x => x.Contains(' ') ? $"\"{x}\"" : x));
            return new Entry { Id = Util.Hash("exe:" + exe), Name = j.GetProperty("name").GetString()!, Kind = Kind.Port, Source = "pc", InstallDir = root, Launch = new() { Target = exe, Args = line.Length > 0 ? line : null, Cwd = root } };
        }
        catch { return null; }
    }
}
