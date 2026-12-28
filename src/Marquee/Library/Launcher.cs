using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Marquee.Core;
using Marquee.Shell;
using SharpCompress.Archives;

namespace Marquee.Library;

internal sealed class LaunchException(string message, string? system = null) : Exception(message) { public string? System { get; } = system; }

/// <summary>Starts anything in the library and hands the window manager what it needs to follow it.</summary>
internal sealed class Launcher(LibraryService lib, WindowManager wm, Settings settings, Emulation.Backends backends)
{
    public Session Launch(Entry e, int variant = 0, int? slot = null)
    {
        // Already running? Go back to it instead of starting a second copy.
        if (wm.Sessions.FirstOrDefault(s => s.Entry.Id == e.Id && s.Seen) is { } running && wm.List().FirstOrDefault(w => w.Session == running) is { } win) { wm.Activate(win.Hwnd); return running; }
        var s = new Session { Entry = e };
        switch (e.Launch.Type)
        {
            case "uri":
                if (e.InstallDir != null) s.Dirs.Add(e.InstallDir);
                Process.Start(new ProcessStartInfo(e.Launch.Target) { UseShellExecute = true });
                break;
            case "aumid":
                if (e.InstallDir != null) s.Dirs.Add(e.InstallDir);
                s.RootPid = ActivateApp(e.Launch.Target, e.ExtraArgs);
                break;
            case "rom": LaunchRom(e, variant, slot, s); break;
            default:
                if (!File.Exists(e.Launch.Target)) throw new LaunchException($"{Path.GetFileName(e.Launch.Target)} is gone. It may have been moved or uninstalled.");
                if (e.InstallDir != null && Kind.Playable(e.EffectiveKind)) s.Dirs.Add(e.InstallDir);
                Run(s, e.Launch.Target, string.Join(' ', new[] { e.Launch.Args, e.ExtraArgs }.Where(a => !string.IsNullOrWhiteSpace(a))), e.Launch.Cwd);
                break;
        }
        lib.Update(e.Id, x => x.LastPlayed = DateTime.Now);
        wm.Track(s);
        Log.Info($"launched {e.Kind} '{e.Name}' via {e.Launch.Type} pid={s.RootPid}");
        return s;
    }

    void Run(Session s, string exe, string args, string? cwd)
    {
        cwd = cwd != null && Directory.Exists(cwd) ? cwd : Path.GetDirectoryName(exe)!;
        s.ExePath = exe;
        if (settings.SteamBridge && s.IsGame && SteamBridge.TryLaunch(exe, args, cwd)) return;
        try { using var p = Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = cwd, UseShellExecute = true }); s.RootPid = (uint)(p?.Id ?? 0); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new LaunchException("Windows asked for permission and the request was declined."); }
    }

    void LaunchRom(Entry e, int variant, int? slot, Session s)
    {
        var file = e.Files is { Count: > 0 } f ? f[Math.Clamp(variant, 0, f.Count - 1)].Path : e.Launch.Target;
        if (!File.Exists(file)) throw new LaunchException("That ROM file is gone. Rescan the library to refresh it.");
        var sys = lib.Systems.First(x => x.Id == e.System);
        var emu = lib.Pick(e) ?? throw new LaunchException($"No emulator for {sys.Name} is installed yet.", sys.Id);
        if (emu.Managed) { backends.Prepare(emu, slot); s.Backend = emu.EmulatorId; }
        file = Unpack(file, emu.Profile, sys);
        file = Playlist(e, file, emu.Profile);
        var args = Fill(emu.Profile.Args, file);
        if (emu.Managed && emu.EmulatorId == "retroarch" && slot is >= 0) args = $"-e {slot} " + args;
        if (!string.IsNullOrWhiteSpace(e.ExtraArgs)) args += " " + e.ExtraArgs;
        Log.Info($"emulator {emu.Key}: {args}");
        Run(s, emu.Exe, args, Path.GetDirectoryName(emu.Exe));
    }

    internal static string Fill(string template, string file)
    {
        string Text() { try { return File.ReadLines(file).FirstOrDefault()?.Trim() ?? ""; } catch { return ""; } }
        var s = template.Replace("{ImagePath}", file).Replace("{ImageNameNoExt}", Path.GetFileNameWithoutExtension(file)).Replace("{ImageName}", Path.GetFileName(file)).Replace("{ImageDir}", Path.GetDirectoryName(file));
        return s.Contains("{ImageText}") ? s.Replace("{ImageText}", Text()) : s;
    }

    static readonly HashSet<string> Archives = [".zip", ".7z", ".rar"];
    /// <summary>Emulators differ in which archives they open. If this one can't, extract the ROM to a cache first.</summary>
    static string Unpack(string file, EmuProfile p, SystemDef sys)
    {
        var ext = Path.GetExtension(file).ToLowerInvariant();
        if (!Archives.Contains(ext) || p.Exts.Count == 0 || p.Exts.Contains(ext[1..])) return file;
        var dir = Path.Combine(Paths.Cache, "roms", Util.Hash(file + new FileInfo(file).LastWriteTimeUtc.Ticks));
        if (Directory.Exists(dir) && Directory.EnumerateFiles(dir).FirstOrDefault(f => !f.EndsWith(".part")) is { } hit) { Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow); return hit; }
        using var a = ArchiveFactory.Open(file, new SharpCompress.Readers.ReaderOptions());
        var inner = a.Entries.Where(x => !x.IsDirectory && x.Key != null).Where(x => { var i = Path.GetExtension(x.Key!).TrimStart('.').ToLowerInvariant(); return p.Exts.Contains(i) || sys.Exts.Contains(i); }).OrderByDescending(x => x.Size).FirstOrDefault()
            ?? throw new LaunchException("That archive doesn't contain a game file this emulator can open.");
        TrimCache(inner.Size);
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(inner.Key!.Replace('/', '\\')));
        using (var o = File.Create(dest + ".part")) using (var i = inner.OpenEntryStream()) i.CopyTo(o);
        File.Move(dest + ".part", dest, true);
        return dest;
    }
    static void TrimCache(long incoming)
    {
        var root = new DirectoryInfo(Path.Combine(Paths.Cache, "roms")); if (!root.Exists) return;
        long total = incoming;
        foreach (var d in root.GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc))
        {
            total += d.EnumerateFiles().Sum(f => f.Length);
            if (total > 20L << 30) try { d.Delete(true); } catch { }
        }
    }

    /// <summary>Multi-disc games get a playlist so the emulator can swap discs without anyone digging for files.</summary>
    static string Playlist(Entry e, string file, EmuProfile p)
    {
        if (!p.Exts.Contains("m3u") || Path.GetExtension(file).Equals(".m3u", StringComparison.OrdinalIgnoreCase) || Titles.DiscNumber(Path.GetFileNameWithoutExtension(file)) is null || e.Files is null) return file;
        var set = Titles.WithoutDisc(Path.GetFileNameWithoutExtension(file)); var ext = Path.GetExtension(file);
        var discs = e.Files.Select(f => f.Path).Where(f => Path.GetExtension(f).Equals(ext, StringComparison.OrdinalIgnoreCase) && Titles.WithoutDisc(Path.GetFileNameWithoutExtension(f)) == set).OrderBy(f => Titles.DiscNumber(Path.GetFileNameWithoutExtension(f))).ToList();
        if (discs.Count < 2) return file;
        var m = Path.Combine(Paths.Cache, "playlists", e.Id + ".m3u"); Directory.CreateDirectory(Path.GetDirectoryName(m)!);
        File.WriteAllLines(m, discs, new UTF8Encoding(false)); return m;
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string? args, int options, out uint pid); }
    [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManager;
    static uint ActivateApp(string aumid, string? args) { ((IApplicationActivationManager)new ApplicationActivationManager()).ActivateApplication(aumid, args, 0, out var pid); return pid; }
}
