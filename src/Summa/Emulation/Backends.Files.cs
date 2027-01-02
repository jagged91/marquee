using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Summa.Core;
using Summa.Library;

namespace Summa.Emulation;

/// <summary>A file from the player's own console that an emulator can't run without.</summary>
/// <param name="Id">What the emulator calls it.</param>
/// <param name="About">Which file that is, in words.</param>
/// <param name="Found">Copies of it that turned up on this PC.</param>
internal sealed record Need(string Id, string Name, string About, bool Have, List<string>? Found = null);

/// <summary>
/// The system files consoles started up with. Summa never has or looks for them online: it says which ones are missing, checks
/// what the player picks, and puts a copy where the emulator reads it.
/// </summary>
internal sealed partial class Backends
{
    static string Xbox(string id) => Path.Combine(Saves("xemu"), id == "bootrom" ? "mcpx_1.0.bin" : "bios.bin");
    const string Boot = "d49c52a4102f6df7bcf8d0617ac475ed", BadBoot = "196a5f59a13382c185636e691d6c323d";

    /// <summary>Everything this emulator needs from a console, and what's already there.</summary>
    public List<Need> Needs(LibraryService.EmuChoice c)
    {
        var dir = Path.GetDirectoryName(c.Exe)!; if (!Owned(c.Exe)) return [];
        switch (c.EmulatorId)
        {
            case "retroarch" when c.Core != null: { EnsureCore(dir, c.Core); var i = CoreInfo.Load(InfoFile(dir, c.Core)); PlaceFirmware(i); return Needs(i); }
            case "pcsx2": return [new("ps2", "PlayStation 2 BIOS", "About 4 MB, often called SCPH and a number", HasPs2())];
            case "xemu": { Xemu(dir, false); var ini = XemuIni(dir); return [new("bootrom", "Xbox boot ROM", "512 bytes, usually called mcpx_1.0.bin", XemuHas(ini, "bootrom_path")), new("flashrom", "Xbox BIOS", "256 KB or 1 MB, for example Complex_4627.bin", XemuHas(ini, "flashrom_path"))]; }
            case "rpcs3": return [new("ps3", "PlayStation 3 system software", "PS3UPDAT.PUP, the update file Sony offers on playstation.com", HasPs3(dir))];
            default: return [];
        }
    }
    static string InfoFile(string dir, string core) => Path.Combine(dir, "info", core + "_libretro.info");
    static List<Need> Needs(CoreInfo i) => [.. i.Firmware.Where(f => !f.Optional).Select(f => { var n = Path.GetFileName(f.Path); var d = i.Said.GetValueOrDefault(f.Path) ?? ""; return new Need(f.Path, n, Regex.Match(d, @"\((.+)\)\s*$") is { Success: true } m ? m.Groups[1].Value : d == n ? "" : d, File.Exists(Path.Combine(Bios, f.Path.Replace('/', '\\')))); })];
    /// <summary>RetroArch lists a file for each region. One of them is enough to start with.</summary>
    public static bool Enough(LibraryService.EmuChoice c, List<Need> l) => l.Count == 0 || (c.EmulatorId == "retroarch" ? l.Any(n => n.Have) : l.All(n => n.Have));
    static bool HasPs2() => Directory.Exists(Path.Combine(Bios, "pcsx2")) && Directory.EnumerateFiles(Path.Combine(Bios, "pcsx2")).Any(IsPs2Bios);
    static bool HasPs3(string dir) => File.Exists(Path.Combine(dir, "dev_flash", "vsh", "etc", "version.txt"));

    /// <summary>Takes a copy of a file the player picked, if it's the right one.</summary>
    public void Give(LibraryService.EmuChoice c, string id, string file)
    {
        if (!File.Exists(file)) throw new IOException("That file is gone."); var dir = Path.GetDirectoryName(c.Exe)!; if (!Owned(c.Exe)) throw new IOException("Summa only sets up its own emulators.");
        var size = new FileInfo(file).Length; void Copy(string to) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); if (!Path.GetFullPath(file).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) { File.Copy(file, to + ".part", true); File.Move(to + ".part", to, true); } Log.Info($"system file for {c.EmulatorId}: {Path.GetFileName(to)}"); }
        switch (c.EmulatorId)
        {
            case "retroarch" when c.Core != null:
            {
                var i = CoreInfo.Load(InfoFile(dir, c.Core)); var f = i.Firmware.FirstOrDefault(x => x.Path == id); if (f.Path is null) throw new IOException("The emulator doesn't use that file.");
                var to = Path.GetFullPath(Path.Combine(Bios, id.Replace('/', '\\'))); if (!Util.Under(to, Bios)) throw new IOException("The emulator doesn't use that file."); var name = Path.GetFileName(to);
                if (size > 64 << 20) throw new IOException($"That isn't {name}. It's far too big."); if (i.Md5.GetValueOrDefault(name) is { } want && Md5(file) != want) throw new IOException($"That isn't the {name} this emulator needs. It may be from another model, or damaged.");
                Copy(to); return;
            }
            case "pcsx2": if (!IsPs2Bios(file)) throw new IOException("That isn't a PlayStation 2 BIOS."); Copy(Path.Combine(Bios, "pcsx2", Path.GetFileName(file))); return;
            case "xemu" when id == "bootrom": { if (size != 512) throw new IOException("That isn't an Xbox boot ROM. It should be exactly 512 bytes."); if (Md5(file) == BadBoot) throw new IOException("That's a damaged copy of the boot ROM that goes around a lot. It has to be read from the console again."); Copy(Xbox(id)); SetXemu(dir, "bootrom_path", Xbox(id)); return; }
            case "xemu" when id == "flashrom": { if (size is not (256 << 10 or 512 << 10 or 1 << 20)) throw new IOException("That isn't an Xbox BIOS. It should be 256 KB, 512 KB or 1 MB."); Copy(Xbox(id)); SetXemu(dir, "flashrom_path", Xbox(id)); return; }
            case "rpcs3": { if (!IsPup(file)) throw new IOException("That isn't the PlayStation 3 update file. It's called PS3UPDAT.PUP."); InstallPs3(c.Exe, dir, file); return; }
            default: throw new IOException("The emulator doesn't use that file.");
        }
    }
    static bool IsPup(string f) { try { using var s = File.OpenRead(f); var b = new byte[7]; return s.ReadAtLeast(b, 7, false) == 7 && Encoding.ASCII.GetString(b, 0, 5) == "SCEUF"; } catch (IOException) { return false; } }
    /// <summary>RPCS3 unpacks Sony's file itself and then waits for a click, so it's closed once everything is there.</summary>
    static void InstallPs3(string exe, string dir, string file)
    {
        var s = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false }; s.ArgumentList.Add("--installfw"); s.ArgumentList.Add(file);
        using var p = Process.Start(s) ?? throw new IOException("RPCS3 didn't start."); long was = -1; var calm = 0;
        for (var i = 0; i < 600 && calm < 5; i++)
        {
            Thread.Sleep(1000); if (p.HasExited) break; if (!HasPs3(dir)) continue;
            var n = new DirectoryInfo(Path.Combine(dir, "dev_flash")).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); calm = n == was ? calm + 1 : 0; was = n;
        }
        if (!p.HasExited && (!p.CloseMainWindow() || !p.WaitForExit(4000))) p.Kill(true); if (!HasPs3(dir)) throw new IOException("RPCS3 couldn't install that file.");
    }

    /// <summary>Looks through a folder for anything that's still missing. Returns how many turned up.</summary>
    public int Look(LibraryService.EmuChoice c, string folder)
    {
        var n = 0; var files = BiosFiles(folder, 3).ToList();
        foreach (var need in Needs(c).Where(x => !x.Have)) foreach (var f in files.Where(f => Fits(c, need, f))) try { Give(c, need.Id, f); n++; break; } catch (IOException) { }
        return n;
    }
    /// <summary>Is this the file that's missing? Goes by its name first, and by what's in it where that can be told.</summary>
    static bool Fits(LibraryService.EmuChoice c, Need need, string f)
    {
        try
        {
            return c.EmulatorId switch
            {
                "retroarch" => Path.GetFileName(f).Equals(need.Name, StringComparison.OrdinalIgnoreCase) && (c.Core is null || CoreInfo.Load(InfoFile(Path.GetDirectoryName(c.Exe)!, c.Core)).Md5.GetValueOrDefault(need.Name) is not { } want || Md5(f) == want),
                "pcsx2" => IsPs2Bios(f), "rpcs3" => f.EndsWith(".pup", StringComparison.OrdinalIgnoreCase) && IsPup(f),
                "xemu" => need.Id == "bootrom" ? new FileInfo(f).Length == 512 && Md5(f) == Boot : Regex.IsMatch(Path.GetFileName(f), "complex|flash|xbox|evox|cerbios|4627|5838", RegexOptions.IgnoreCase) && f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && new FileInfo(f).Length is 256 << 10 or 512 << 10 or 1 << 20, _ => false,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    /// <summary>The same list, with copies of what's missing that the searches of the drives came across. Nothing is taken before the player says so.</summary>
    public List<Need> Suggested(LibraryService.EmuChoice c)
    {
        var l = Needs(c); if (l.All(n => n.Have)) return l; var seen = lib.SystemFiles.Where(f => !OffLimits(f) && !Util.Under(f, Bios) && File.Exists(f)).ToList();
        return [.. l.Select(n => n.Have ? n : n with { Found = [.. seen.Where(f => Fits(c, n, f)).OrderByDescending(f => c.EmulatorId == "pcsx2" && Usa.IsMatch(Path.GetFileName(f))).ThenByDescending(f => c.EmulatorId == "rpcs3" ? new FileInfo(f).LastWriteTimeUtc : default).ThenBy(f => f.Length).Take(6)] })];
    }
    static readonly Regex Usa = new("usa|scph-?(3900[1-9]|50001|7001[12]|77001|79001|90001)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ---------- xemu ----------
    static string XemuFile(string dir) => Path.Combine(dir, "xemu.toml");
    static Ini XemuIni(string dir) => new(File.Exists(XemuFile(dir)) ? File.ReadAllText(XemuFile(dir)) : "");
    static bool XemuHas(Ini i, string k) => i.Get("sys.files", k)?.Trim('\'', '"') is { Length: > 0 } p && File.Exists(p);
    static void SetXemu(string dir, string key, string value) { var i = XemuIni(dir); i.Set("sys.files", key, $"'{value}'"); File.WriteAllText(XemuFile(dir), i.ToString(), new UTF8Encoding(false)); }
    /// <summary>An empty Xbox hard drive that the makers of xemu give out. Games save to it.</summary>
    void EmptyDrive(string dir)
    {
        if (XemuHas(XemuIni(dir), "hdd_path")) return; // the one that came along with the player's saves
        var to = Path.Combine(Saves("xemu"), "xbox_hdd.qcow2"); if (!File.Exists(to))
        {
            Say("Getting an empty Xbox hard drive"); Directory.CreateDirectory(Saves("xemu")); var zip = Path.Combine(Paths.Cache, "xbox-hdd.zip"); Directory.CreateDirectory(Paths.Cache);
            try { File.WriteAllBytes(zip, Net.Http.GetByteArrayAsync("https://github.com/xemu-project/xemu-hdd-image/releases/download/1.0/xbox_hdd.qcow2.zip").GetAwaiter().GetResult()); Store.StoreService.Extract(zip, Saves("xemu"), default); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException) { throw new LaunchException("The download didn't work. Check the internet connection and try again."); }
            finally { File.Delete(zip); }
        }
        if (File.Exists(to)) SetXemu(dir, "hdd_path", to);
    }
}
