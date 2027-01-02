using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;
using Summa.Store;

namespace Summa.Emulation;

/// <summary>A key the emulator listens for. We write its config, so we know what every key does.</summary>
internal sealed record Command(string Id, ushort[] Keys);
internal sealed record SaveState(int Slot, DateTime At, string Path, string? Shot);

/// <summary>
/// Emulators that Summa runs itself: installed into its own folder, configured before each launch,
/// and driven from the quick menu. Copies the player installed aren't used, so their settings can't get in the way and aren't changed.
///
/// Control goes through keyboard shortcuts. RetroArch's network commands would listen on every network interface,
/// and its stdin commands don't work on Windows.
///
/// There is deliberately no backend for Nintendo Switch emulators. See docs/EMULATORS.md.
/// </summary>
internal sealed partial class Backends(LibraryService lib, Settings settings)
{
    public static readonly string[] Supported = ["retroarch", "pcsx2", "dolphin", "cemu"];
    public static bool Owned(string exe) => Util.Under(exe, StoreService.AppsDir);
    public static bool Manages(string emulator, string exe) => Supported.Contains(emulator) && Owned(exe);

    static string Saves(string id) => Path.Combine(Paths.Data, "saves", id);     // outside the emulator's folder, so uninstalling it keeps them
    static string States(string id) => Path.Combine(Paths.Data, "states", id);
    static string Bios => Path.Combine(Paths.Data, "bios");

    public event Action<string>? Working;
    public void Say(string t) => Working?.Invoke(t);

    static readonly Command[] RetroArchKeys = [new("save", [0x71]), new("load", [0x73]), new("fast", [0x20]), new("reset", [0x48])];
    static readonly Command[] Pcsx2Keys = [new("save", [0x70]), new("load", [0x72]), new("fast", [0x09]), new("menu", [0x1B])];
    static readonly Command[] DolphinKeys = [new("save", [0x10, 0x70]), new("load", [0x70])]; // its usual Shift+F1 and F1
    public static Command[] Commands(string emulator, bool hardcore = false) { var all = emulator switch { "retroarch" => RetroArchKeys, "pcsx2" => Pcsx2Keys, "dolphin" => DolphinKeys, _ => [] }; return hardcore ? [.. all.Where(c => c.Id != "load")] : all; }
    /// <summary>RetroAchievements' strict mode doesn't allow going back to a save. Choosing one to start from leaves it off for that time.</summary>
    public bool Hardcore(int? slot) => settings.RaHardcore && settings.RaToken is { Length: > 0 } && slot is null;

    /// <summary>Gets everything in place for one launch: core, BIOS, folders, controller, shortcuts. Returns where it will keep its log, if that's wanted.</summary>
    public string? Prepare(LibraryService.EmuChoice c, int? slot, bool? resume = null, Dictionary<string, string>? retro = null, List<(string Key, string Value)>? chosen = null)
    {
        var dir = Path.GetDirectoryName(c.Exe)!;
        var hard = Hardcore(slot); var logs = c.EmulatorId is "retroarch" or "pcsx2" && settings.RaToken is { Length: > 0 } ? Path.Combine(dir, "logs") : null;
        if (logs != null) try { Directory.CreateDirectory(logs); File.Delete(Path.Combine(logs, c.EmulatorId == "pcsx2" ? "emulog.txt" : "retroarch.log")); } catch (IOException) { } // last time's
        if (c.EmulatorId == "retroarch") RetroArch(dir, c.Core!, slot, resume ?? settings.ResumeGames, retro, chosen ?? [], hard, logs); else if (c.EmulatorId == "pcsx2") Pcsx2(dir, chosen ?? [], hard); else if (c.EmulatorId == "dolphin") Dolphin(chosen ?? []);
        return logs;
    }

    // ---------- RetroArch ----------
    const string Bot = "https://buildbot.libretro.com/";
    void RetroArch(string dir, string core, int? slot, bool keep, Dictionary<string, string>? retro, List<(string Key, string Value)> chosen, bool hard, string? logs)
    {
        EnsureCore(dir, core);
        var info = CoreInfo.Load(Path.Combine(dir, "info", core + "_libretro.info"));
        if (SystemFiles.TryGetValue(core, out var zip)) EnsureSystemFiles(zip);
        if (PlaceFirmware(info).Count > 0) throw new LaunchException("This game needs a file from your own console.") { Needs = Needs(info) };
        QuietGuideButton(dir);

        string saves = Saves("retroarch"), states = States("retroarch"); Directory.CreateDirectory(saves); Directory.CreateDirectory(states); Directory.CreateDirectory(Bios);
        // The console's own choices go into a file made for this launch. RetroArch's files per core and per game stay as they are, and are only read when nothing was chosen.
        var own = Path.Combine(dir, "marquee.opt"); if (chosen.Count > 0) File.WriteAllText(own, ConsoleOptions.CoreFile(ConsoleOptions.Kept(dir, core), chosen), new UTF8Encoding(false));
        var core_ = new[] { ("global_core_options", chosen.Count > 0 ? "true" : "false"), ("core_options_path", chosen.Count > 0 ? own.Replace('\\', '/') : ""), ("game_specific_options", chosen.Count > 0 ? "false" : "true") };
        File.WriteAllText(Path.Combine(dir, "marquee.cfg"), RetroArchConfig(saves, states, Bios, keep && !hard, !hard && (slot is null ? keep : slot < 0), RetroOptions.Lines(retro ?? RetroOptions.Merge(settings.Retro, null), retro != null && RetroOptions.Shader(retro, dir) != null).Concat(core_).Concat(logs is null ? [] : RetroAchievements.RetroArch(settings, hard, logs))), new UTF8Encoding(false));
    }

    internal static string RetroArchConfig(string saves, string states, string bios, bool keep, bool resume, IEnumerable<(string, string)>? options = null)
    {
        static string P(string p) => p.Replace('\\', '/'); static string B(bool b) => b ? "true" : "false";
        var kv = new (string, string)[]
        {
            ("savefile_directory", P(saves)), ("savestate_directory", P(states)), ("system_directory", P(bios)),
            ("sort_savefiles_enable", "true"), ("sort_savestates_enable", "true"),
            ("savestate_auto_index", "true"), ("savestate_max_keep", "12"), ("savestate_thumbnail_enable", "true"), ("savestate_auto_save", B(keep)), ("savestate_auto_load", B(resume)),
            ("video_fullscreen", "true"), ("video_windowed_fullscreen", "true"), ("pause_nonactive", "true"), ("quit_press_twice", "false"), ("menu_show_start_screen", "false"), ("notification_show_save_state", "false"),
            // Nothing outside this PC can talk to it.
            ("network_cmd_enable", "false"), ("network_remote_enable", "false"), ("stdin_cmd_enable", "false"),
            ("input_enable_hotkey", "nul"), ("input_save_state", "f2"), ("input_load_state", "f4"), ("input_toggle_fast_forward", "space"), ("input_reset", "h"),
            // Its own menu would answer to the same buttons as the quick menu. What people change most is in Summa instead.
            ("input_menu_toggle", "nul"), ("input_menu_toggle_btn", "nul"), ("input_menu_toggle_axis", "nul"), ("input_menu_toggle_mbtn", "nul"),
            ("input_menu_toggle_gamepad_combo", "0"), ("input_quit_gamepad_combo", "0"),
        };
        return string.Join("\n", kv.Concat(options ?? []).Select(x => $"{x.Item1} = \"{x.Item2}\"")) + "\n";
    }

    /// <summary>RetroArch's controller profiles open its own menu on the home button, which is ours.</summary>
    static void QuietGuideButton(string dir)
    {
        var done = Path.Combine(dir, "autoconfig", ".marquee"); if (!Directory.Exists(Path.GetDirectoryName(done)) || File.Exists(done)) return;
        foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(done)!, "*.cfg", SearchOption.AllDirectories))
        {
            var l = File.ReadAllLines(f); var k = l.Where(x => !x.TrimStart().StartsWith("input_menu_toggle_btn")).ToArray();
            if (k.Length != l.Length) { var at = File.GetLastWriteTimeUtc(f); File.WriteAllLines(f, k); File.SetLastWriteTimeUtc(f, at); }
        }
        File.WriteAllText(done, "");
    }

    /// <summary>An update brings its own controller profiles, so the home button has to be taken out of them again.</summary>
    public static void Updated(string dir) => File.Delete(Path.Combine(dir, "autoconfig", ".marquee"));

    // ---------- updating cores ----------
    const string Cores = Bot + "nightly/windows/x86_64/latest/";
    /// <summary>The cores that are installed, and which of them libretro has a newer build of.</summary>
    public static async Task<(List<string> All, List<(string Core, uint Crc)> Old, string? Date)> OldCores(string retroarch)
    {
        var dir = Path.Combine(retroarch, "cores"); if (!Directory.Exists(dir)) return ([], [], null);
        var all = Directory.GetFiles(dir, "*_libretro.dll").Select(f => Path.GetFileName(f)[..^"_libretro.dll".Length]).ToList(); if (all.Count == 0) return ([], [], null);
        var index = await Net.Http.GetStringAsync(Cores + ".index-extended"); var old = new List<(string, uint)>(); string? date = null;
        foreach (var c in all) if (CrcFor(index, c + "_libretro.dll.zip") is { } crc && await Task.Run(() => Util.Crc32(File.ReadAllBytes(Path.Combine(dir, c + "_libretro.dll")))) != crc) { old.Add((c, crc)); var d = index.Split('\n').First(l => l.TrimEnd().EndsWith(" " + c + "_libretro.dll.zip")).Split(' ')[0]; if (string.CompareOrdinal(d, date) > 0) date = d; }
        return (all, old, date);
    }
    /// <summary>All of them together or none, each one checked against libretro's list first.</summary>
    public static async Task UpdateCores(string retroarch, Job job, Action<Job> tell)
    {
        void Say(string s) { job.Stage = s; tell(job); }
        Say("finding"); var (_, old, _) = await OldCores(retroarch); if (old.Count == 0) return; var tmp = Path.Combine(Paths.Cache, "install", Guid.NewGuid().ToString("n")[..10]); Directory.CreateDirectory(tmp);
        try
        {
            foreach (var (core, crc) in old)
            {
                var zip = Path.Combine(tmp, core + ".zip"); Say("downloading"); await StoreService.Download(new(core + ".zip", Cores + core + "_libretro.dll.zip", 0, null), zip, job, tell, default); Say("unpacking"); await Task.Run(() => StoreService.Extract(zip, tmp, default)); File.Delete(zip);
                var dll = Path.Combine(tmp, core + "_libretro.dll"); if (!File.Exists(dll) || Util.Crc32(File.ReadAllBytes(dll)) != crc || Fit.Broken(dll) != null) throw new IOException($"The {core.Replace('_', ' ')} core didn't match its published checksum, so nothing was changed. Try again later.");
            }
            Say("installing"); Fit.Idle(retroarch, "RetroArch");
            using (var swap = new Swap(Path.Combine(retroarch, "cores"))) { foreach (var (core, _) in old) swap.Put(Path.Combine(tmp, core + "_libretro.dll"), core + "_libretro.dll"); swap.Finish(); }
            foreach (var (core, _) in old) if (SystemFiles.TryGetValue(core, out var sys)) File.Delete(Path.Combine(Bios, ".have-" + sys)); // its data files are fetched again on the next start
            Log.Info("cores updated: " + string.Join(", ", old.Select(o => o.Core)));
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }

    static readonly SemaphoreSlim one = new(1);
    void EnsureCore(string dir, string core)
    {
        var dll = Path.Combine(dir, "cores", core + "_libretro.dll"); if (File.Exists(dll)) return;
        if (!Regex.IsMatch(core, "^[A-Za-z0-9_-]+$")) throw new LaunchException("That emulator core has an invalid name.");
        one.Wait();
        try
        {
            if (File.Exists(dll)) return;
            Working?.Invoke($"Getting the {core.Replace('_', ' ')} core");
            var root = Bot + "nightly/windows/x86_64/latest/"; var name = core + "_libretro.dll.zip";
            var index = Fetch(root + ".index-extended"); var crc = CrcFor(Encoding.UTF8.GetString(index), name) ?? throw new LaunchException($"RetroArch has no Windows core called {core}.");
            using var z = new ZipArchive(new MemoryStream(Fetch(root + name))); var e = z.GetEntry(core + "_libretro.dll") ?? throw new LaunchException("The core download was empty.");
            using var ms = new MemoryStream(); using (var i = e.Open()) i.CopyTo(ms);
            if (Util.Crc32(ms.ToArray()) != crc) throw new LaunchException("The core didn't match its published checksum, so it was thrown away. Try again later.");
            Directory.CreateDirectory(Path.GetDirectoryName(dll)!); File.WriteAllBytes(dll + ".part", ms.ToArray()); File.Move(dll + ".part", dll, true);
            Log.Info($"core {core} installed, crc {crc:x8}");
        }
        finally { one.Release(); }
    }
    internal static uint? CrcFor(string index, string file) =>
        index.Split('\n').Select(l => l.Trim().Split(' ')).FirstOrDefault(p => p.Length == 3 && p[2] == file) is { } hit ? Convert.ToUInt32(hit[1], 16) : null;

    static byte[] Fetch(string url)
    {
        try { return Net.Http.GetByteArrayAsync(url).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn($"{url}: {e.Message}"); throw new LaunchException("RetroArch's download server didn't answer. Check the connection and try again."); }
    }

    /// <summary>Data files some cores need besides a BIOS. They're part of the open source emulators.</summary>
    static readonly Dictionary<string, string> SystemFiles = new() { ["ppsspp"] = "PPSSPP", ["bluemsx"] = "blueMSX" };
    void EnsureSystemFiles(string zip)
    {
        var mark = Path.Combine(Bios, ".have-" + zip); if (File.Exists(mark)) return;
        Working?.Invoke($"Getting files for {zip}"); Directory.CreateDirectory(Bios); var tmp = Path.Combine(Paths.Cache, zip + ".zip"); Directory.CreateDirectory(Paths.Cache);
        try { File.WriteAllBytes(tmp, Fetch(Bot + $"assets/system/{zip}.zip")); StoreService.Extract(tmp, Bios, default); File.WriteAllText(mark, ""); } finally { File.Delete(tmp); }
    }

    // ---------- BIOS ----------
    /// <summary>
    /// Copies the BIOS files a core asks for out of the player's own "bios" folders. Only names listed in RetroArch's
    /// core info are ever looked for, and a file with a published checksum has to match it. Returns what's required and missing.
    /// </summary>
    List<string> PlaceFirmware(CoreInfo info)
    {
        var missing = new List<string>(); if (info.Firmware.Count == 0) return missing;
        Dictionary<string, List<string>>? index = null;
        foreach (var f in info.Firmware)
        {
            var to = Path.GetFullPath(Path.Combine(Bios, f.Path.Replace('/', '\\'))); if (!Util.Under(to, Bios) || File.Exists(to) || Directory.Exists(to)) continue;
            var name = Path.GetFileName(to); index ??= BiosIndex();
            var from = index.GetValueOrDefault(name)?.FirstOrDefault(p => info.Md5.GetValueOrDefault(name) is not { } want || Md5(p) == want);
            if (from != null) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to); Log.Info($"bios {name} placed"); }
            else if (!f.Optional) missing.Add(name);
        }
        // Region variants: one is enough to start, and the emulator says so if a game wants another.
        return missing.Count < info.Firmware.Count(f => !f.Optional) ? [] : missing;
    }
    static string Md5(string p) { using var s = File.OpenRead(p); return Convert.ToHexString(MD5.HashData(s)).ToLowerInvariant(); }

    IEnumerable<string> BiosFolders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var all = lib.All;
        foreach (var d in all.Where(e => e.Files != null).Select(e => Path.GetDirectoryName(e.Files![0].Path)).Distinct(StringComparer.OrdinalIgnoreCase))
            for (var (p, i) = (d, 0); p != null && i < 4; p = Path.GetDirectoryName(p), i++) seen.Add(Path.Combine(p, "bios"));
        foreach (var e in all.Where(e => e.EmulatorId is { } id && !lib.Emulators.Any(x => x.Id == id && x.Profiles.Any(p => p.Systems.Contains("nintendo_switch"))))) foreach (var n in new[] { "bios", "system" }) seen.Add(Path.Combine(Path.GetDirectoryName(e.Launch.Target)!, n));
        foreach (var f in settings.ExtraFolders) { seen.Add(f); seen.Add(Path.Combine(f, "bios")); }
        if (Summa.Core.Paths.Testing && Environment.GetEnvironmentVariable("SUMMA_TEST_NOBIOS") == "1") return [];
        return seen.Where(Directory.Exists);
    }
    /// <summary>
    /// Walks a BIOS folder without ever entering anything that belongs to a Switch emulator, or listing its key and firmware files.
    /// See docs/EMULATORS.md.
    /// </summary>
    internal static IEnumerable<string> BiosFiles(string root, int depth = 2)
    {
        if (OffLimits(root)) yield break;
        var opt = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var f in Directory.EnumerateFiles(root, "*", opt).Take(3000)) if (!Regex.IsMatch(f, @"\.(nca|ncz|nsp|nsz|xci|xcz|keys)$", RegexOptions.IgnoreCase)) yield return f;
        if (depth > 0) foreach (var d in Directory.EnumerateDirectories(root, "*", opt)) foreach (var f in BiosFiles(d, depth - 1)) yield return f;
    }
    internal static bool OffLimits(string dir) => Regex.IsMatch(dir, @"\\(nintendo[ _-]?)?(switch|nx|nsw)([ _-][^\\]*)?(\\|$)|\\[^\\]*(yuzu|suyu|sudachi|citron|ryujinx|ryubing|kenji-?nx|torzu)[^\\]*(\\|$)|\\eden([ _-][^\\]*)?(\\|$)|\\(keys|registered)(\\|$)|\\(firmware|(prod|title)[ ._-]?keys)[^\\]*\d+\.\d+[^\\]*(\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    Dictionary<string, List<string>> BiosIndex()
    {
        var m = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in BiosFolders()) foreach (var f in BiosFiles(d)) { var n = Path.GetFileName(f); if (!m.TryGetValue(n, out var l)) m[n] = l = []; l.Add(f); }
        return m;
    }

    // ---------- PCSX2 ----------
    void Pcsx2(string dir, List<(string Key, string Value)> chosen, bool hard)
    {
        var bios = Path.Combine(Bios, "pcsx2"); Directory.CreateDirectory(bios);
        if (!Directory.EnumerateFiles(bios).Any()) foreach (var f in Ps2Bios()) File.Copy(f, Path.Combine(bios, Path.GetFileName(f)), true);
        var pick = Directory.EnumerateFiles(bios).Where(IsPs2Bios).OrderByDescending(f => Regex.IsMatch(Path.GetFileName(f), "usa|scph-?(3900[1-9]|50001|7001[12]|77001|79001|90001)", RegexOptions.IgnoreCase)).ThenByDescending(f => Path.GetFileName(f)).FirstOrDefault()
            ?? throw new LaunchException("This game needs a file from your own console.") { Needs = [new("ps2", "PlayStation 2 BIOS", "About 4 MB, often called SCPH and a number", false)] };
        string saves = Saves("pcsx2"), states = States("pcsx2"); Directory.CreateDirectory(saves); Directory.CreateDirectory(states);
        var portable = Path.Combine(dir, "portable.txt"); if (!File.Exists(portable)) File.WriteAllText(portable, "");
        var path = Path.Combine(dir, "inis", "PCSX2.ini"); var ini = new Ini(File.Exists(path) ? File.ReadAllText(path) : "");
        ini.Set("UI", "SettingsVersion", "1"); ini.Set("UI", "SetupWizardIncomplete", "false"); ini.Set("UI", "StartFullscreen", "true"); ini.Set("UI", "ConfirmShutdown", "false"); ini.Set("UI", "PauseOnFocusLoss", "true"); ini.Set("AutoUpdater", "CheckAtStartup", "false");
        ini.Set("Folders", "Bios", bios); ini.Set("Folders", "MemoryCards", saves); ini.Set("Folders", "Savestates", states); ini.Set("Filenames", "BIOS", Path.GetFileName(pick));
        ini.Set("InputSources", "Keyboard", "true"); ini.Set("InputSources", "SDL", "true");
        ini.Set("Hotkeys", "SaveStateToSlot", "Keyboard/F1"); ini.Set("Hotkeys", "LoadStateFromSlot", "Keyboard/F3"); ini.Set("Hotkeys", "ToggleTurbo", "Keyboard/Tab"); ini.Set("Hotkeys", "OpenPauseMenu", "Keyboard/Escape");
        RetroAchievements.Pcsx2(settings, hard, ini, dir);
        if (!ini.Has("Pad1", "Cross")) foreach (var (k, v) in Pad) ini.Set("Pad1", k, v); // only the first time, so remapping sticks
        var was = Path.Combine(dir, "inis", "before-universal.json"); var before = File.Exists(was) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(was)) ?? [] : [];
        ConsoleOptions.Write(ini, chosen, before); Directory.CreateDirectory(Path.GetDirectoryName(was)!); File.WriteAllText(was, JsonSerializer.Serialize(before));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, ini.ToString(), new UTF8Encoding(false));
    }
    internal static readonly (string, string)[] Pad =
    [
        ("Type", "DualShock2"), ("Up", "SDL-0/DPadUp"), ("Right", "SDL-0/DPadRight"), ("Down", "SDL-0/DPadDown"), ("Left", "SDL-0/DPadLeft"),
        ("Triangle", "SDL-0/FaceNorth"), ("Circle", "SDL-0/FaceEast"), ("Cross", "SDL-0/FaceSouth"), ("Square", "SDL-0/FaceWest"), ("Select", "SDL-0/Back"), ("Start", "SDL-0/Start"),
        ("L1", "SDL-0/LeftShoulder"), ("L2", "SDL-0/+LeftTrigger"), ("R1", "SDL-0/RightShoulder"), ("R2", "SDL-0/+RightTrigger"), ("L3", "SDL-0/LeftStick"), ("R3", "SDL-0/RightStick"),
        ("LUp", "SDL-0/-LeftY"), ("LRight", "SDL-0/+LeftX"), ("LDown", "SDL-0/+LeftY"), ("LLeft", "SDL-0/-LeftX"), ("RUp", "SDL-0/-RightY"), ("RRight", "SDL-0/+RightX"), ("RDown", "SDL-0/+RightY"), ("RLeft", "SDL-0/-RightX"),
        ("LargeMotor", "SDL-0/LargeMotor"), ("SmallMotor", "SDL-0/SmallMotor"),
    ];
    IEnumerable<string> Ps2Bios() => BiosFolders().SelectMany(d => BiosFiles(d)).Where(IsPs2Bios).DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
    /// <summary>By content, because dumps are named all sorts of things: 4 MB with a ROM directory near the start.</summary>
    static bool IsPs2Bios(string p)
    {
        try
        {
            if (new FileInfo(p).Length is < (4 << 20) or > (8 << 20)) return false;
            using var f = File.OpenRead(p); var b = new byte[512 << 10]; var n = f.ReadAtLeast(b, b.Length, false); var s = b.AsSpan(0, n);
            return s.IndexOf("RESET\0\0\0\0\0"u8) >= 0 && s.IndexOf("ROMDIR"u8) >= 0 && s.IndexOf("ROMVER"u8) >= 0;
        }
        catch (IOException) { return false; }
    }

    // ---------- saved states ----------
    /// <summary>Newest first. Pictures are copied to the artwork folder, the only one the UI can read.</summary>
    public List<SaveState> StatesFor(Entry e)
    {
        var root = States("retroarch"); if (e.Files is null || !Directory.Exists(root)) return [];
        var stems = e.Files.Select(f => Path.GetFileNameWithoutExtension(f.Path)).Append(e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase); var list = new List<SaveState>();
        foreach (var f in Directory.EnumerateFiles(root, "*.state*", SearchOption.AllDirectories))
        {
            var (stem, slot) = ParseState(Path.GetFileName(f)); if (stem is null || !stems.Contains(stem)) continue;
            var at = File.GetLastWriteTime(f); string? shot = null;
            if (File.Exists(f + ".png")) try { var rel = $"states/{Util.Hash(f + at.Ticks)}.png"; var to = Path.Combine(Paths.Art, rel.Replace('/', '\\')); if (!File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(f + ".png", to); } shot = rel; } catch (IOException) { }
            list.Add(new(slot, at, f, shot));
        }
        return [.. list.OrderByDescending(s => s.At)];
    }
    /// <summary>"Game.state" is slot 0, "Game.state3" slot 3, and "Game.state.auto" is where you left off (-1).</summary>
    internal static (string? Stem, int Slot) ParseState(string file) =>
        Regex.Match(file, @"^(.+)\.state(\d*|\.auto)$") is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value switch { "" => 0, ".auto" => -1, var n => int.Parse(n) }) : (null, 0);

    public static DateTime LastWrite(string emulator) { var d = emulator == "dolphin" ? Path.Combine(DolphinUser, "StateSaves") : States(emulator); return Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max() : default; }
}

/// <summary>The parts of a RetroArch core's .info file that matter here.</summary>
internal sealed record CoreInfo(List<(string Path, bool Optional)> Firmware, Dictionary<string, string> Md5)
{
    /// <summary>What the core says each file is.</summary>
    public Dictionary<string, string> Said { get; init; } = [];
    /// <summary>What RetroArch calls the folder a core's saves go into.</summary>
    public static string? Folder(string file) => File.Exists(file) && Regex.Match(File.ReadAllText(file), @"^\s*corename\s*=\s*""(.+?)""", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;
    public static CoreInfo Load(string file) => File.Exists(file) ? Parse(File.ReadAllText(file)) : new([], []);
    public static CoreInfo Parse(string text)
    {
        var kv = Regex.Matches(text, @"^\s*(\w+)\s*=\s*""?(.*?)""?\s*$", RegexOptions.Multiline).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);
        var fw = new List<(string, bool)>();
        for (var i = 0; i < 64; i++) if (kv.TryGetValue($"firmware{i}_path", out var p) && Path.HasExtension(p) && !p.EndsWith(".zim") && !p.EndsWith(".yaml") && !p.Contains("/Sys/")) fw.Add((p, kv.GetValueOrDefault($"firmware{i}_opt") == "true"));
        var md5 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(kv.GetValueOrDefault("notes") ?? "", @"([^\s|]+)\s*\(md5\):\s*([0-9a-fA-F]{32})")) md5.TryAdd(Path.GetFileName(m.Groups[1].Value), m.Groups[2].Value.ToLowerInvariant());
        var said = new Dictionary<string, string>(); for (var i = 0; i < 64; i++) if (kv.TryGetValue($"firmware{i}_path", out var p) && kv.TryGetValue($"firmware{i}_desc", out var d)) said[p] = d;
        return new(fw, md5) { Said = said };
    }
}

/// <summary>Edits an ini file without disturbing keys it doesn't know. Section "" is the part before the first header.</summary>
internal sealed class Ini(string text)
{
    readonly List<string> lines = [.. text.Replace("\r", "").Split('\n')];
    public List<(string Section, string Key, string? Old, string? New)> Changes { get; } = [];

    /// <summary>First line of the section's body, and the line after its last one. Start is -1 when it doesn't exist.</summary>
    (int Start, int End) Body(string section)
    {
        var s = section.Length == 0 ? 0 : lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase)) + 1;
        if (s == 0 && section.Length > 0) return (-1, -1);
        var end = lines.FindIndex(s, l => l.TrimStart().StartsWith('[')); if (end < 0) end = lines.Count;
        while (end > s && lines[end - 1].Trim().Length == 0) end--;
        return (s, end);
    }
    static (string Key, string Value)? Parse(string line) => line.TrimStart() is [not ('#' or ';'), ..] && line.Split('=', 2) is [var k, var v] ? (k.Trim(), v.Trim()) : null;
    int Find(string section, string key) { var (s, e) = Body(section); for (var i = s; s >= 0 && i < e; i++) if (Parse(lines[i]) is { } p && p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return i; return -1; }

    public IEnumerable<(string Key, string Value)> Lines(string section) { var (s, e) = Body(section); for (var i = s; s >= 0 && i < e; i++) if (Parse(lines[i]) is { } p) yield return p; }
    public string? Get(string section, string key) => Find(section, key) is >= 0 and var i ? Parse(lines[i])!.Value.Value : null;
    public bool Has(string section, string key) => Find(section, key) >= 0;
    public void Set(string section, string key, string value)
    {
        var at = Find(section, key); var line = $"{key} = {value}"; var old = at >= 0 ? Parse(lines[at])!.Value.Value : null; if (old == value) return;
        Changes.Add((section, key, old, value));
        if (at >= 0) { lines[at] = line; return; }
        var (s, e) = Body(section);
        if (s >= 0) lines.Insert(e, line); else { if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add(""); lines.Add($"[{section}]"); lines.Add(line); }
    }
    /// <summary>Rewrites values in place. Some emulators repeat a key to bind two things to it, so this goes line by line.</summary>
    public void Map(string section, Func<string, string, string> f)
    {
        var (s, e) = Body(section);
        for (var i = s; s >= 0 && i < e; i++) if (Parse(lines[i]) is { } p && f(p.Key, p.Value) is var v && v != p.Value) { Changes.Add((section, p.Key, p.Value, v)); lines[i] = $"{p.Key} = {v}"; }
    }
    /// <summary>Turns one exact line into another, or removes it. Does nothing if the line is no longer there.</summary>
    public void Swap(string section, string key, string? from, string? to)
    {
        var (s, e) = Body(section);
        for (var i = s; s >= 0 && i < e; i++)
            if (Parse(lines[i]) is { } p && p.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && p.Value == from) { Changes.Add((section, key, from, to)); if (to is null) { lines.RemoveAt(i); Tidy(section); } else lines[i] = $"{p.Key} = {to}"; return; }
    }
    /// <summary>Takes away a header with nothing left under it, and the blank line that came with it.</summary>
    void Tidy(string section)
    {
        var (s, e) = Body(section); if (s < 1 || section.Length == 0 || e > s) return;
        lines.RemoveAt(s - 1); if (s >= 2 && lines[s - 2].Trim().Length == 0) lines.RemoveAt(s - 2);
    }
    public override string ToString() => string.Join("\n", lines).TrimStart('\n').TrimEnd('\n') + "\n";
}
