using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Universal.Core;

namespace Universal.Emulation;

/// <summary>
/// Emulators for one or two consoles that Universal keeps a copy of. Their settings are Universal's, and an emulator the player
/// installed is never started or changed. The first time a copy is used, the saves of the player's own one are copied over.
/// </summary>
internal sealed partial class Backends
{
    /// <summary>Everything Dolphin remembers, outside its own folder so an update or removal leaves it alone.</summary>
    public static string DolphinUser => Saves("dolphin");

    /// <summary>For every copy of Universal's own, before a game starts in it.</summary>
    public void Settle(string id, string exe)
    {
        var dir = Path.GetDirectoryName(exe)!; Bring(id, dir); Presets.Fastest(exe);
        if (id == "xemu") { Xemu(dir, true); EmptyDrive(dir); }
        if (id == "cemu") CemuBasics(Path.Combine(PadSetup.CemuRoot(dir), "settings.xml"));
        if (id == "rpcs3" && !HasPs3(dir)) throw new Library.LaunchException("This game needs a file from your own console.") { Needs = [new("ps3", "PlayStation 3 system software", "PS3UPDAT.PUP, the update file Sony offers on playstation.com", false)] };
    }

    // ---------- Dolphin ----------
    void Dolphin(List<(string Key, string Value)> chosen)
    {
        var cfg = Path.Combine(DolphinUser, "Config"); Directory.CreateDirectory(cfg); var was = Path.Combine(cfg, "before-universal.json");
        var before = File.Exists(was) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string?>>>(File.ReadAllText(was)) ?? [] : [];
        foreach (var (name, always) in DolphinAlways)
        {
            var f = Path.Combine(cfg, name); var ini = new Ini(File.Exists(f) ? File.ReadAllText(f) : ""); foreach (var (s, k, v) in always) ini.Set(s, k, v);
            if (!before.TryGetValue(name, out var had)) before[name] = had = [];
            ConsoleOptions.Write(ini, [.. chosen.Where(c => c.Key.StartsWith(name + ">")).Select(c => (c.Key[(name.Length + 1)..], c.Value))], had); File.WriteAllText(f, ini.ToString(), new UTF8Encoding(false));
        }
        File.WriteAllText(was, JsonSerializer.Serialize(before));
    }
    /// <summary>No questions, no windows of its own, and it waits while Universal is in front.</summary>
    static readonly Dictionary<string, (string, string, string)[]> DolphinAlways = new()
    {
        ["Dolphin.ini"] = [("Analytics", "PermissionAsked", "True"), ("Analytics", "Enabled", "False"), ("AutoUpdate", "UpdateTrack", ""), ("Interface", "ConfirmStop", "False"), ("Interface", "PauseOnFocusLost", "True"), ("Interface", "UsePanicHandlers", "False"), ("Interface", "SkipNKitWarning", "True"), ("Display", "Fullscreen", "True"), ("Input", "BackgroundInput", "False")],
        ["GFX.ini"] = [("Settings", "BorderlessFullscreen", "True")],
    };

    // ---------- Cemu ----------
    /// <summary>What Cemu asks about the first time it opens. Left out, it draws with OpenGL and has no sound. Anything already there stays.</summary>
    internal static void CemuBasics(string f)
    {
        System.Xml.Linq.XDocument x; try { x = File.Exists(f) ? System.Xml.Linq.XDocument.Load(f) : new(); } catch (System.Xml.XmlException) { x = new(); }
        if (x.Root is null) x.Add(new System.Xml.Linq.XElement("content")); var added = false;
        foreach (var (path, value) in new[] { ("check_update", "false"), ("Graphic/api", "1"), ("Graphic/AsyncCompile", "true"), ("Graphic/vkAccurateBarriers", "true"), ("Audio/api", "0"), ("Audio/delay", "2"), ("Audio/TVChannels", "1"), ("Audio/TVVolume", "100"), ("Audio/TVDevice", "default") })
        {
            var at = x.Root!; foreach (var n in path.Split('/')) { if (at.Element(n) is not { } next) { at.Add(next = new(n)); added = true; } at = next; }
            if (!at.HasElements && at.Value.Length == 0) { at.Value = value; added = true; }
        }
        if (!added) return; Directory.CreateDirectory(Path.GetDirectoryName(f)!); x.Save(f);
    }

    // ---------- xemu ----------
    static readonly string[] XboxFiles = ["bootrom_path", "flashrom_path", "eeprom_path", "hdd_path"];
    void Xemu(string dir, bool must)
    {
        var f = Path.Combine(dir, "xemu.toml"); var ini = new Ini(File.Exists(f) ? File.ReadAllText(f) : ""); bool Has(Ini i, string k) => i.Get("sys.files", k)?.Trim('\'', '"') is { Length: > 0 } p && File.Exists(p);
        if (!Has(ini, "bootrom_path"))
            foreach (var other in Others("xemu"))
            {
                var theirs = Path.Combine(other, "xemu.toml"); if (!File.Exists(theirs)) theirs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "xemu", "xemu", "xemu.toml"); if (!File.Exists(theirs)) continue;
                var t = new Ini(File.ReadAllText(theirs)); if (!Has(t, "bootrom_path") || !Has(t, "flashrom_path")) continue; Directory.CreateDirectory(Saves("xemu")); Say("Bringing your saves over");
                foreach (var k in XboxFiles.Where(k => Has(t, k))) { var from = t.Get("sys.files", k)!.Trim('\'', '"'); var to = Path.Combine(Saves("xemu"), Path.GetFileName(from)); if (!File.Exists(to)) File.Copy(from, to); ini.Set("sys.files", k, $"'{to}'"); }
                break;
            }
        if (!Has(ini, "bootrom_path") || !Has(ini, "flashrom_path")) { if (must) throw new Library.LaunchException("This game needs a file from your own console.") { Needs = [new("bootrom", "Xbox boot ROM", "512 bytes, usually called mcpx_1.0.bin", Has(ini, "bootrom_path")), new("flashrom", "Xbox BIOS", "256 KB or 1 MB, for example Complex_4627.bin", Has(ini, "flashrom_path"))] }; if (!File.Exists(f)) File.WriteAllText(f, ini.ToString(), new UTF8Encoding(false)); return; }
        ini.Set("general", "show_welcome", "false"); ini.Set("general.updates", "check", "false"); File.WriteAllText(f, ini.ToString(), new UTF8Encoding(false));
    }

    // ---------- bringing saves over ----------
    /// <summary>Folders of the copies of an emulator the player installed.</summary>
    IEnumerable<string> Others(string id) => lib.All.Where(e => e.EmulatorId == id && !Owned(e.Launch.Target) && File.Exists(e.Launch.Target)).Select(e => Path.GetDirectoryName(e.Launch.Target)!).Distinct(StringComparer.OrdinalIgnoreCase);
    /// <summary>Told once an emulator's saves have been copied, with the folder they came from.</summary>
    public event Action<string, string>? Brought;

    /// <summary>What to copy from another copy of an emulator: from, to, and whether it's big and never written to, so it can share its space.</summary>
    internal static List<(string From, string To, bool Link)> Parts(string id, string other, string own)
    {
        string O(params string[] p) => Path.Combine([other, .. p]); string M(params string[] p) => Path.Combine([own, .. p]);
        switch (id)
        {
            case "dolphin": { var u = PadSetup.DolphinDir(other); return [(Path.Combine(u, "GC"), Path.Combine(DolphinUser, "GC"), false), (Path.Combine(u, "Wii"), Path.Combine(DolphinUser, "Wii"), false)]; }
            case "pcsx2":
            {
                var f = PadSetup.PcsxIni(other); var set = File.Exists(f) ? new Ini(File.ReadAllText(f)).Get("Folders", "MemoryCards") : null;
                return [(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(f))!, set is { Length: > 0 } ? set : "memcards"), Saves("pcsx2"), false)];
            }
            case "cemu":
            {
                var root = PadSetup.CemuRoot(other); var f = Path.Combine(root, "settings.xml"); string? set = null; try { if (File.Exists(f)) set = System.Xml.Linq.XDocument.Load(f).Root?.Element("mlc_path")?.Value; } catch (System.Xml.XmlException) { }
                var mlc = set is { Length: > 0 } ? set : Path.Combine(root, "mlc01"); string T(params string[] p) => Path.Combine([mlc, "usr", .. p]); string N(params string[] p) => M(["portable", "mlc01", "usr", .. p]);
                return [(T("save"), N("save"), false), (T("title", "0005000e"), N("title", "0005000e"), true), (T("title", "0005000c"), N("title", "0005000c"), true)]; // saves, then game updates and add-on content
            }
            case "rpcs3": return [(O("dev_hdd0", "home"), M("dev_hdd0", "home"), false), (O("dev_flash"), M("dev_flash"), false), (O("config", "input_configs"), M("config", "input_configs"), false)];
            case "xenia": return [(O("content"), M("content"), false)];
            default: return [];
        }
    }
    static DateTime Newest(string dir) { try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max() : default; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; } }

    void Bring(string id, string own)
    {
        var mark = Path.Combine(Paths.Data, "saves", ".brought-" + id); if (File.Exists(mark)) return;
        var from = Others(id).ToList(); if (id == "dolphin" && Directory.Exists(Path.Combine(Saves("retroarch"), "dolphin-emu", "User"))) from.Add(Path.Combine(Saves("retroarch"), "dolphin-emu")); // from when it ran inside RetroArch
        // The copy that was played last has the saves people mean.
        var best = from.Select(d => (Dir: d, Parts: Parts(id, d, own))).Select(x => (x.Dir, x.Parts, At: x.Parts.Where(p => !p.Link).Select(p => Newest(p.From)).DefaultIfEmpty().Max())).Where(x => x.At != default).OrderByDescending(x => x.At).FirstOrDefault();
        if (best.Parts is null) return; // nothing yet, so it's worth looking again next time
        var some = false;
        foreach (var (a, b, link) in best.Parts) if (Newest(a) != default && Newest(b) == default) { if (!some) Say("Bringing your saves over"); some = true; CopyOver(a, b, link); }
        Directory.CreateDirectory(Path.GetDirectoryName(mark)!); File.WriteAllText(mark, best.Dir); Log.Info($"saves for {id} from {best.Dir}: {(some ? "copied" : "had some already")}"); if (some) Brought?.Invoke(id, best.Dir);
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLinkW(string to, string from, nint zero);
    /// <summary>All of it or nothing: it only gets its real name once everything is there.</summary>
    internal static void CopyOver(string from, string to, bool link)
    {
        var part = to + ".part"; if (Directory.Exists(part)) Directory.Delete(part, true); Directory.CreateDirectory(part);
        try
        {
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(part, Path.GetRelativePath(from, d)));
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) { var t = Path.Combine(part, Path.GetRelativePath(from, f)); if (!link || !CreateHardLinkW(t, f, 0)) File.Copy(f, t); }
            if (Directory.Exists(to)) Directory.Delete(to, true); Directory.Move(part, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("bringing saves over", e); try { Directory.Delete(part, true); } catch (IOException) { } throw new Library.LaunchException("Your saves couldn't be copied from the emulator you used before. Close it if it's still open, then try again."); }
    }

    /// <summary>A cartridge's save from a RetroArch the player used before, or from next to the game. Never over one that's here.</summary>
    public void BringCartridge(string core, string own, string game)
    {
        var stem = Path.GetFileNameWithoutExtension(game); var to = Path.Combine(Saves("retroarch"), CoreInfo.Folder(Path.Combine(own, "info", core + "_libretro.info")) ?? "", stem + ".srm"); if (File.Exists(to)) return;
        try
        {
            var all = Others("retroarch").Select(RetroSaves).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.srm", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })).Where(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var x in new[] { ".srm", ".sav" }) if (Path.ChangeExtension(game, x) is var beside && File.Exists(beside)) all.Add(beside);
            if (all.Where(f => new FileInfo(f).Length > 0).MaxBy(File.GetLastWriteTimeUtc) is not { } from) return;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to); Log.Info($"save for {stem} from {from}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("bringing a save over: " + e.Message); }
    }
    static string RetroSaves(string dir)
    {
        var f = Path.Combine(dir, "retroarch.cfg"); var v = File.Exists(f) ? new Ini(File.ReadAllText(f)).Get("", "savefile_directory")?.Trim('"') : null;
        return v is null or "" or "default" ? Path.Combine(dir, "saves") : v.StartsWith(':') ? Path.Combine(dir, v[1..].TrimStart('\\', '/')) : v;
    }
}
