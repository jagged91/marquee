using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Summa.Core;
using Summa.Shell;
using SharpCompress.Archives;

namespace Summa.Library;

/// <summary>System is set when the game needs an emulator: one has to be installed, or Choose says the player has to pick a copy.</summary>
internal sealed class LaunchException(string message, string? system = null, bool choose = false) : Exception(message) { public string? System { get; } = system; public bool Choose { get; } = choose; /* the recomp that needs setting up */ public string? Setup { get; init; } /* files from the player's console that are missing */ public List<Emulation.Need>? Needs { get; init; } }

/// <summary>What's needed to line up controllers right before an emulator starts. Players are controller paths, player 1 first.</summary>
internal sealed record PadPlan(string Emulator, bool Own, List<string> Players, string? System = null, string? Layout = null, string? Wii = null)
{
    /// <summary>Everything the game's process should be started with: which controllers to count, and where A and B are.</summary>
    public string Ready(ProcessStartInfo start, string exe, string args)
    {
        foreach (var (k, v) in Emulation.PadSetup.Pins) start.Environment[k] = v;
        if (Emulation.PadSetup.Supported.Contains(Emulator)) return Prepare(exe, args);
        if (Emulation.Buttons.Sdl(System, Layout, Input.PadProbe.Look()) is { } map) { start.Environment["SDL_GAMECONTROLLERCONFIG"] = start.Environment.TryGetValue("SDL_GAMECONTROLLERCONFIG", out var had) && had is { Length: > 0 } ? had + "\n" + map : map; Log.Info($"buttons: A {(Layout == "bottom" ? "at the bottom" : "on the right")} for {Path.GetFileName(exe)}"); }
        return args;
    }
    /// <summary>Returns the command line, with RetroArch's extra config file added if there is one.</summary>
    public string Prepare(string exe, string args)
    {
        var pads = Emulation.PadSetup.Order(Input.PadProbe.Look(), Players); var cfg = new Emulation.PadSetup().Apply(Emulator, exe, Own, pads, System, Layout, Wii);
        Emulation.PadSetup.Remember(pads);
        Log.Info($"controllers for {Emulator}: {string.Join(", ", pads.Select((p, i) => $"{i + 1}={p.Name}#{p.Index}"))}");
        return cfg.Length == 0 ? args : args.Contains("--appendconfig marquee.cfg") ? args.Replace("--appendconfig marquee.cfg", $"--appendconfig \"marquee.cfg|{Path.GetFileName(cfg)}\"") : $"--appendconfig \"{cfg}\" " + args;
    }
}

/// <summary>Starts anything in the library and hands the window manager what it needs to follow it.</summary>
internal sealed class Launcher(LibraryService lib, WindowManager wm, Settings settings, Emulation.Backends backends)
{
    /// <summary>Is a Steam Controller connected? Only Steam can turn one into something every game understands, so games go through it by themselves then.</summary>
    public Func<bool> SteamPad = () => false;
    public Recomps.RecompService? Recomps; public Store.Direct? Direct;
    /// <summary>Set when something was sent to its store to install or remove, so the library looks again soon.</summary>
    public DateTime Expecting;
    /// <summary>Controller paths in player order.</summary>
    public Func<List<string>> Players = () => [];
    /// <summary>The emulator being set up right now, before the window manager knows about it.</summary>
    public volatile string? Starting;
    public Session Launch(Entry e, int variant = -1, int? slot = null, int? way = null)
    {
        // Already running? Go back to it instead of starting a second copy.
        if (wm.Sessions.FirstOrDefault(s => s.Entry.Id == e.Id && s.Seen) is { } running && wm.List().FirstOrDefault(w => w.Session == running) is { } win) { wm.Activate(win.Hwnd); return running; }
        Guard(e); if (!e.Installed) { Install(e); return new Session { Entry = e }; }
        var s = new Session { Entry = e, ClientWasOpen = Around.ClientOpen(e.Source) }; way ??= e.Way;
        if (e.Watch is { Length: > 0 } watch) { if (Directory.Exists(watch)) s.Dirs.Add(watch); else s.Named = Path.GetFileNameWithoutExtension(watch); }
        var act = way is { } w and >= 0 && w < e.Actions?.Count ? e.Actions[w] : null;
        if (act is null && e.Launch.Type == "none") throw new LaunchException("Summa doesn't know how to start this one yet. Add a way to start it in its options.");
        Before(e, s, e.Launch.Type == "rom" ? null : "");
        try
        {
        if (act != null) Act(e, act, s);
        else switch (e.Launch.Type)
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
            case "extension": throw new LaunchException("This game came from an add-on, and Summa no longer has those. Add it again in Settings, Library.");
            case "recomp": Recomps!.Start(e, s); break;
            case "direct":
            {
                if (e.InstallDir != null) s.Dirs.Add(e.InstallDir); var p = Direct!.Start(e); var line = string.Join(' ', new[] { p.Args, Expand(e.ExtraArgs, e) }.Where(a => !string.IsNullOrWhiteSpace(a)));
                if (p.Env.Count == 0) { Run(s, p.Exe, line, p.Cwd); break; }
                var start = new ProcessStartInfo(p.Exe, line) { WorkingDirectory = p.Cwd ?? Path.GetDirectoryName(p.Exe)!, UseShellExecute = false }; foreach (var (k, v) in p.Env) start.Environment[k] = v;
                try { using var x = Process.Start(start); s.ExePath = p.Exe; s.RootPid = (uint)(x?.Id ?? 0); } catch (System.ComponentModel.Win32Exception x) when (x.NativeErrorCode == 740) { Run(s, p.Exe, line, p.Cwd); }
                break;
            }
            default:
                if (!File.Exists(e.Launch.Target)) throw new LaunchException($"{Path.GetFileName(e.Launch.Target)} is gone. It may have been moved or uninstalled.");
                if (e.InstallDir != null && Kind.Playable(e.EffectiveKind)) s.Dirs.Add(e.InstallDir);
                Run(s, e.Launch.Target, string.Join(' ', new[] { e.Launch.Args, FullScreen(e.Launch.Target, e.Launch.Args), Expand(e.ExtraArgs, e) }.Where(a => !string.IsNullOrWhiteSpace(a))), e.Launch.Cwd);
                break;
        }
        }
        catch { if (s.HdrOn) Around.SetHdr(false); Starting = null; throw; }
        lib.Update(e.Id, x => x.Picked = x.LastPlayed = DateTime.Now);
        wm.Track(s); Starting = null;
        Log.Info($"launched {e.Kind} '{e.Name}' via {e.Launch.Type} pid={s.RootPid}");
        return s;
    }

    /// <summary>Apps made for a TV that open in a window unless they're told.</summary>
    static string? FullScreen(string exe, string? args) => Path.GetFileName(exe).ToLowerInvariant() is "vacuumtube.exe" && args?.Contains("--fullscreen") != true ? "--fullscreen" : null;
    IEnumerable<string?> Scripts(Entry e, string? emulator, Func<Hooks, string?> f)
    {
        if (!e.SkipSharedHooks) { yield return f(settings.Hooks); if (emulator != null && settings.EmulatorHooks.TryGetValue(emulator, out var h)) yield return f(h); }
        if (e.Hooks != null) yield return f(e.Hooks);
    }
    /// <summary>For ROMs this is called again once the emulator is known.</summary>
    void Before(Entry e, Session s, string? emulator)
    {
        if (emulator is null) return; var game = Kind.Playable(e.EffectiveKind); if (!game && e.Hooks is null) return;
        s.Facts = Around.Facts(e, "before", null, emulator);
        Around.Run(Scripts(e, emulator.Length > 0 ? emulator : null, h => h.Before), s.Facts, true);
        if (e.Hdr == true && Around.Hdr == false) { Around.SetHdr(true); s.HdrOn = true; Thread.Sleep(1200); }
    }
    /// <summary>The game's own window is up.</summary>
    public void Began(Session s) { if (s.Facts is not { } f) return; f = new(f) { ["EVENT"] = "started" }; Around.Run(Scripts(s.Entry, f["EMULATOR"] is { Length: > 0 } m ? m : null, h => h.Started), f, false); }
    public void Over(Session s, long seconds)
    {
        if (s.HdrOn) Around.SetHdr(false); if (s.Facts is not { } f) return; f = new(f) { ["EVENT"] = "after", ["SECONDS"] = seconds.ToString() };
        Around.Run(Scripts(s.Entry, f["EMULATOR"] is { Length: > 0 } m ? m : null, h => h.After), f, false);
        if (settings.CloseLaunchers && !s.ClientWasOpen && seconds > 30) _ = Task.Run(async () => { await Task.Delay(8000); if (!wm.Sessions.Any(o => o.Entry.Source == s.Entry.Source)) Around.CloseClient(s.Entry.Source); }); // time to upload saves
    }

    /// <summary>Set SUMMA_TEST_SAFE while testing on a real library: only ROMs and hand-added entries start, and stores are left alone.</summary>
    static void Guard(Entry e) { if (Paths.Testing && e.Kind != Kind.Rom && !e.Manual && !(e.Recomp != null && Paths.TestBuilds) && !(Store.Direct.Pretending && e.Launch.Type == "direct") && !(Paths.TestStore && Util.Under(e.Launch.Target, Store.StoreService.AppsDir))) { Log.Info($"test: would start '{e.Name}'"); throw new LaunchException("Blocked while testing."); } }
    public void Install(Entry e) { Guard(e); Open(e.InstallUri ?? throw new LaunchException("Summa doesn't know where to install this from.")); Expecting = DateTime.Now; Log.Info($"asked {e.Source} to install '{e.Name}'"); }
    public void Uninstall(Entry e)
    {
        Guard(e);
        var u = Stores.Uninstaller(e) ?? throw new LaunchException("Windows doesn't list an uninstaller for this. You can delete its folder in Files."); Expecting = DateTime.Now; Log.Info($"uninstalling '{e.Name}'");
        if (Uri.TryCreate(u, UriKind.Absolute, out var link) && !link.IsFile) { Open(u); return; }
        var m = System.Text.RegularExpressions.Regex.Match(u, "^\"([^\"]+)\"\\s*(.*)$|^(.+?\\.exe)\\s*(.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (!m.Success) throw new LaunchException("Its uninstaller can't be started from here.");
        try { using var _ = Process.Start(new ProcessStartInfo(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value, m.Groups[1].Success ? m.Groups[2].Value : m.Groups[4].Value) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception x) { throw new LaunchException(x.NativeErrorCode == 1223 ? "Windows asked for permission and the request was declined." : "Its uninstaller didn't start."); }
    }
    /// <summary>A document or a web address, in whatever Windows opens it with.</summary>
    public static void OpenFile(string f) { if (Uri.TryCreate(f, UriKind.Absolute, out var u) && (u.IsFile && Path.GetExtension(f).ToLowerInvariant() is ".pdf" or ".exe" or ".txt" or ".html" || u.Scheme is "http" or "https")) { using var _ = Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } else throw new LaunchException("That can't be opened from here."); }
    static void Open(string uri) { try { using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { throw new LaunchException("The store that owns this isn't installed on this PC."); } }

    /// <summary>The same placeholders Playnite uses, so launch options can be carried over.</summary>
    internal static string Expand(string? t, Entry e, string? rom = null, string? emulatorDir = null)
    {
        if (string.IsNullOrEmpty(t) || !t.Contains('{')) return t ?? ""; rom ??= e.Files?.FirstOrDefault(f => f.Path == e.Version)?.Path ?? e.Files?[0].Path;
        foreach (var (k, v) in new (string, string?)[] { ("{InstallDir}", e.InstallDir), ("{InstallDirName}", e.InstallDir is null ? null : Path.GetFileName(e.InstallDir.TrimEnd('\\'))), ("{ImagePath}", rom), ("{ImageNameNoExt}", Path.GetFileNameWithoutExtension(rom)), ("{ImageName}", Path.GetFileName(rom)), ("{ImageDir}", Path.GetDirectoryName(rom)), ("{Name}", e.CustomName ?? e.Name), ("{Platform}", e.System ?? "pc_windows"), ("{GameId}", e.SteamAppId ?? e.Id), ("{DatabaseId}", e.Id), ("{SummaDir}", Paths.App.TrimEnd('\\')), ("{UniversalDir}", Paths.App.TrimEnd('\\')), ("{MarqueeDir}", Paths.App.TrimEnd('\\')), ("{PlayniteDir}", Paths.App.TrimEnd('\\')), ("{EmulatorDir}", emulatorDir) }) t = t.Replace(k, v ?? "");
        return t;
    }
    void Act(Entry e, PlayAction a, Session s)
    {
        if (e.InstallDir != null) s.Dirs.Add(e.InstallDir); var target = Expand(a.Target, e);
        switch (a.Type)
        {
            case "url": Open(target); break;
            case "script": using (var p = Around.Start(target, s.Facts ?? Around.Facts(e, "play"), e.InstallDir)) s.RootPid = (uint)(p?.Id ?? 0); break;
            case "emulator": { var emu = LibraryService.Find(lib.EmulatorsFor(e.System ?? ""), a.Target) ?? throw new LaunchException("That emulator isn't installed any more."); var rom = e.Files?[0].Path ?? e.Launch.Target; Run(s, emu.Exe, a.Args is { Length: > 0 } x ? Expand(x, e, rom, emu.Folder) : Fill(emu.Profile.Args, rom), emu.Folder); break; }
            default: if (!File.Exists(target)) throw new LaunchException($"{Path.GetFileName(target)} is gone. It may have been moved."); if (!Util.Under(target, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) s.Dirs.Add(Path.GetDirectoryName(target)!); Run(s, target, Expand(a.Args, e), a.Cwd ?? Path.GetDirectoryName(target)); break;
        }
    }

    void Run(Session s, string exe, string args, string? cwd, PadPlan? pads = null)
    {
        cwd = cwd != null && Directory.Exists(cwd) ? cwd : Path.GetDirectoryName(exe)!;
        s.ExePath = exe; if (pads is null && s.Entry.Origin is { } from && Emulation.Buttons.For(from, settings.NintendoButtons) is { } want) pads = new("", false, Players(), from, want); // a Nintendo game made to run by itself
        if ((s.Entry.SteamInput ?? (settings.SteamBridge || SteamPad())) && s.IsGame && SteamBridge.TryLaunch(exe, args, cwd, pads)) { s.ViaSteam = true; return; }
        if (pads != null)
        {
            var start = new ProcessStartInfo(exe) { WorkingDirectory = cwd, UseShellExecute = false }; start.Arguments = pads.Ready(start, exe, args);
            try { using var p = Process.Start(start); s.RootPid = (uint)(p?.Id ?? 0); return; }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 740) { } // set to run as administrator, which only the shell can ask for
        }
        try { using var p = Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = cwd, UseShellExecute = true }); s.RootPid = (uint)(p?.Id ?? 0); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new LaunchException("Windows asked for permission and the request was declined."); }
    }

    void LaunchRom(Entry e, int variant, int? slot, Session s)
    {
        var file = e.Files is not { Count: > 0 } f ? e.Launch.Target : variant >= 0 ? f[Math.Min(variant, f.Count - 1)].Path : f.FirstOrDefault(x => x.Path == e.Version)?.Path ?? f[0].Path;
        if (!File.Exists(file)) throw new LaunchException("That ROM file is gone. Rescan the library to refresh it.");
        var sys = lib.Systems.First(x => x.Id == e.System);
        if (lib.Pick(e) is null && !lib.Supplied(sys.Id)) { backends.Say($"Looking for a {sys.Name} emulator"); lib.Hunt(sys.Id); }
        if (lib.MustAsk(e)) throw new LaunchException($"There's more than one {sys.Name} emulator on this PC.", sys.Id, true);
        var emu = lib.Pick(e) ?? throw new LaunchException($"No emulator for {sys.Name} is installed yet.", sys.Id);
        var ours = Emulation.Backends.Owned(emu.Exe); if (ours) backends.Settle(emu.EmulatorId, emu.Exe);
        Dictionary<string, string>? retro = null, own = settings.Consoles.GetValueOrDefault(sys.Id); if (emu.Managed) { retro = emu.EmulatorId == "retroarch" ? Emulation.RetroOptions.Merge(settings.Retro, own, e.Retro) : null; s.Hardcore = backends.Hardcore(slot); s.LogDir = backends.Prepare(emu, slot, e.Resume, retro, Emulation.ConsoleOptions.Chosen(emu.Core ?? emu.EmulatorId, sys.Id, own, e.Retro, Preset(emu.Core ?? emu.EmulatorId, sys.Id, own, e.Retro))); s.Backend = emu.EmulatorId; }
        Before(e, s, emu.EmulatorId);
        file = Unpack(file, emu.Profile, sys);
        file = Playlist(e, file, emu.Profile); if (emu is { Managed: true, EmulatorId: "retroarch" }) backends.BringCartridge(emu.Core!, emu.Folder, file);
        var args = Fill(emu.Profile.Args, file);
        if (emu.Managed && emu.EmulatorId == "retroarch" && slot is >= 0) args = $"-e {slot} " + args;
        if (retro != null && Emulation.RetroOptions.Shader(retro, Path.GetDirectoryName(emu.Exe)!) is { } look) args = $"--set-shader \"{look}\" " + args;
        if (!string.IsNullOrWhiteSpace(e.ExtraArgs)) args = e.ExtraArgs.Contains("{Image") ? Expand(e.ExtraArgs, e, file, emu.Folder) : args + " " + Expand(e.ExtraArgs, e, file, emu.Folder); // naming the file means "this is the whole command line"
        var layout = Store.Policy.HandsOff(e.System) ? null : Emulation.Buttons.For(e.System, settings.NintendoButtons);
        var pads = (e.SetUpPads ?? settings.SetUpPads) && !Store.Policy.HandsOff(e.System) && Emulation.PadSetup.Supported.Contains(emu.EmulatorId) ? new PadPlan(emu.EmulatorId, ours, Players(), e.System, layout, e.System == "nintendo_wii" ? e.Wii ?? Emulation.PadSetup.WiiWay(e.CustomName ?? e.Name) : null) : layout != null && !Emulation.PadSetup.Supported.Contains(emu.EmulatorId) ? new PadPlan(emu.EmulatorId, false, Players(), e.System, layout) : null;
        Log.Info($"emulator {emu.Key}: {args}");
        var known = pads != null && Emulation.PadSetup.Supported.Contains(pads.Emulator); s.PadSetup = known && !pads!.Own; s.HasPads = known; s.Seats = !known || !emu.Managed ? 0 : emu.EmulatorId switch { "retroarch" => 4, "pcsx2" => 2, "dolphin" when pads!.Wii is null or "gamecube" => 4, _ => 0 }; s.Variant = variant; if (s.PadSetup) Starting = emu.Exe;
        try { Run(s, emu.Exe, args, Path.GetDirectoryName(emu.Exe), pads); } catch { if (s.PadSetup) { Starting = null; new Emulation.PadSetup().Restore(emu.Exe); } throw; }
    }

    Dictionary<string, string> Preset(string runs, string system, Dictionary<string, string>? own, Dictionary<string, string>? game)
    {
        var level = Emulation.Presets.Level(settings.Graphics, own, game); var lines = Emulation.Presets.Screen(settings.Screen); var d = Emulation.Presets.For(runs, system, level, lines);
        Log.Info($"graphics: {level} for {lines} lines, {string.Join(", ", d.Select(x => x.Key + " " + x.Value))}"); return d;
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
