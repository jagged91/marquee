using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using Summa.Core;
using Summa.Emulation;
using Summa.Files;
using Summa.Input;
using Summa.Library;
using Summa.Native;
using Summa.Shell;
using Summa.Store;

namespace Summa;

/// <summary>Wires the pieces together and answers calls from the UI.</summary>
internal sealed partial class Host : IDisposable
{
    readonly Settings settings = Settings.Load(); readonly int testPort;
    readonly ShellWindow shell; readonly WindowManager wm; readonly LibraryService lib; readonly Launcher launcher; readonly ArtService art; readonly StoreService store; readonly Shops shops; readonly Backends backends;
    readonly Controllers pads; readonly Router router; readonly CursorOverlay cursor = new(); readonly HudOverlay hud = new(); readonly GuideOverlay guide = new(); readonly KeyboardOverlay keyboard = new();
    readonly RemotePlay remote; readonly Updater updater; readonly Clients clients; readonly Direct direct; readonly SteamLink steam; readonly XboxInstalls xbox; readonly FtpServer ftp; readonly Igdb igdb; readonly Torrents torrents; BrowserWindow? browser; bool restored;

    public Host(int port)
    {
        testPort = port; shell = new(); wm = new(settings); lib = new(settings); backends = new(lib, settings); launcher = new(lib, wm, settings, backends) { Players = Players, SteamPad = () => pads!.Connected.Any(p => p.Valve) }; art = new(lib, settings); shops = new(lib, settings); store = new(lib, launcher, settings); recomps = new(lib, settings); retro = new(settings); unlocks = new(wm, retro);
        clients = new(lib) { Playing = () => wm.Sessions.Any(s => s.IsGame) }; loads = new() { Playing = clients.Playing }; ftp = new(FtpRules); igdb = new(settings); torrents = new(settings, Path.Combine(Paths.Data, "torrents")); direct = new(settings) { Playing = clients.Playing, Look = clients.Now, Say = backends.Say }; launcher.Direct = direct; steam = new(); xbox = new() { Playing = clients.Playing, Look = clients.Now, EntryOf = family => lib.All.FirstOrDefault(e => e.Launch.Target?.StartsWith(family + "!") == true)?.Id }; clients.Direct = id => id == "steam" ? steam.State : direct.State(id); meta = new(lib, settings) { More = igdb }; art.Meta = meta.Found; art.More = meta.FromIgdb; shell.Streaming = () => remote?.Streaming != null; shell.Screen = () => remote?.Streaming != null ? null : settings.Screen; remote = new(settings, lib, art); remote.Changed += () => shell.Emit("remote", remote.Brief);
        pads = new() { SwapAB = settings.SwapAB, SteamController = settings.SteamController, UseVirtualPad = port > 0, Order = settings.PadOrder };
        router = new() { Settings = settings, CurrentMode = wm.ModeNow, InGame = wm.InGame, KeyboardOpen = () => keyboard.IsOpen }; WireRecomps(); updater = new(store, recomps, remote!, settings); updater.Changed += Progress;
    }

    void Ui(Action a) => shell.Dispatcher.BeginInvoke(a);

    public async Task Start()
    {
        shell.Handler = Call; shell.Show(); wm.Home = shell.Handle; wm.FindGameByExe = lib.GameByExe; 
        await shell.Load(testPort);

        shell.Music(settings.MusicFolder); meta.Changed += () => shell.Emit("library"); _ = Task.Run(() => Around.Run([settings.OnStart], new() { ["EVENT"] = "appStarted" }, false));
        lib.Changed += () => shell.Emit("library"); lib.Progress += p => shell.Emit("scan", p); art.Ready += (id, a) => shell.Emit("art", new { id, a.Cover, a.Hero, a.Icon, a.Logo }); store.JobChanged += j => { Progress(j); if (j.Stage == "done" && j.EntryId is { } fresh && settings.ArtOnline && store.Item(j.Repo) is { Kind: Kind.Game or StoreList.Homebrew } it) _ = Task.Run(() => Dress(fresh, it)); if (RemotePlay.Hosts.Contains(j.Repo)) { if (j.Stage == "setup" && j.Error is null) remote.Stop().Wait(10_000); else if (j.Stage == "done" || j.Error != null) _ = Task.Run(remote.Restart); } };
        wm.Changed += () => { shell.Emit("windows", Windows()); Guide(); }; shell.Hot = HomeButton;
        wm.SessionEnded += s => Ended(s);
        wm.SessionWindow += s => { shell.Emit("started", new { id = s.Entry.Id, game = s.IsGame }); ShowPlaying(); };
        wm.SessionClosing += (s, gone) => shell.Emit("closing", new { id = s.Entry.Id, gone });
        media = new(m => shell.Emit("media", m)); _ = media.Start();
        wm.SessionShown += s => { if (!wm.Waiting(s) && !s.Quitting) shell.Emit("started", new { id = s.Entry.Id, game = s.IsGame }); _ = Task.Run(() => launcher.Began(s)); };
        wm.LauncherWaiting += s => Say($"{s.Entry.CustomName ?? s.Entry.Name} hasn't started yet", "Its launcher may need you first, to sign in or update. The left stick moves the pointer and A clicks.", 6);
        backends.Working += t => shell.Emit("working", t);
        backends.Brought += (id, from) => Tell("Your saves are here", $"Copied from {from}. The originals are unchanged.");
        wm.NothingLeft += () => GoHome(true); wm.FrontChanged += on => { shell.Emit("front", on ? true : shell.Apps.ContainsKey(Win32.GetForegroundWindow()) ? "own" : false); if (on) Ui(() => { shell.SetBusy(false); if (Win32.GetForegroundWindow() == shell.Handle) shell.FocusView(); }); };
        wm.ElevatedWindow += w => Say("This window is running as administrator", "Windows blocks controller input to it. Restart Summa as administrator from Settings to control windows like this.", 7);

        pads.Tick += (s, dt) => { if (s.Buttons != 0) SystemControl.StayAwake(); if (s.Buttons != 0) pressed = Environment.TickCount64; router.Tick(s, dt); };
        pads.OrderChanged += o => { settings.PadOrder = [.. o.Where(k => !k.StartsWith("pad-"))]; settings.Save(); }; pads.Asked += (keys, done) => shell.Emit("padask", new { keys, done });
        pads.DevicesChanged += () => { shell.Emit("pads", pads.Connected); _ = PadsMoved(); };
        router.UiButton += (b, rep) => { if (shell.Apps.TryGetValue(Win32.GetForegroundWindow(), out var a)) shell.Emit(a, "pad", new { b, rep }); else shell.Emit("pad", new { b, rep }); }; router.UiStick += y => { if (shell.Apps.TryGetValue(Win32.GetForegroundWindow(), out var a)) shell.Emit(a, "stick", new { y }); else shell.Emit("stick", new { y }); }; wm.Pages = shell.Apps.ContainsKey; router.KeyboardButton += (b, _) => Ui(() => keyboard.Button(b)); router.KeyboardPush += keyboard.Push;
        router.Home += HomeButton; router.Chord += Chord; router.CursorMoved += cursor.Track; router.ToggleKeyboard += () => Ui(ToggleKeyboard);
        router.MouseActive += on => Ui(() => { Guide(); if (on) { if (!router.SamePlace) Middle(); cursor.ShowAt(settings.CursorSize, pads.Connected.Count > 0); } else { cursor.Away(); var at = Win32.GetForegroundWindow(); if (wm.ModeNow() == Mode.Game) Park(at); } });
        router.AppButton += b => browser is { } w && Win32.GetForegroundWindow() == w.Handle && w.Dispatcher.Invoke(() => w.Pad(b));
        keyboard.Closed_ += () => { shell.Emit("keyboard", false); Guide(); }; keyboard.Opened += () => { shell.Emit("keyboard", true); Guide(); };
        if (settings.ArtOnline) _ = Task.Run(async () => { foreach (var i in store.InstalledList) if (i.EntryId is { } id && store.Item(i.Repo) is { Kind: Kind.Game or StoreList.Homebrew } it && (it.Kind == Kind.Game && art.Get(id)?.Cover is null || art.Get(id)?.Hero is null)) await Dress(id, it); });
        _ = Task.Run(() => new PadSetup().Restore()); // in case the PC went down mid-game
        Taskbar.StartGuard(); wm.Start(); pads.Start(); shell.FocusView();
        if (testPort > 0) _ = TestPort();
        // First run does the whole PC; after that, just the places games are known to live.
        _ = Task.Run(async () => { await Task.Delay(1200); if (settings.SearchDue) await Scan(true); else if ((settings.WelcomeDone || settings.LastFullScan != null) && settings.ScanWhen != "never" && !(settings.ScanWhen == "daily" && settings.LastScan > DateTime.Now.AddDays(-1))) await Scan(false); else _ = meta.Fill(); });
        store.Restocked += () => shell.Emit("store"); store.Arrived = (e, i) => { if (i.Kind == StoreList.Homebrew) meta.Put(e.Id, new() { About = i.About, Developers = i.By is null ? null : [i.By] }); }; _ = Task.Run(store.Restock);
        WireExtras(); WireTrophies(); _ = Expect(); _ = Daily(); _ = Task.Run(remote.Apply);
    }

    // ---------- moving around ----------
    long homeAt;
    void HomeButton()
    {
        // One press can come in twice: from the controller itself and from something that passes it on.
        var since = Environment.TickCount64 - homeAt; if (since < 400) { Log.Info($"home pressed again after {since} ms, ignored"); return; } homeAt = Environment.TickCount64;
        if (!wm.Active) GoHome(); else QuickMenu(); // from the desktop, home just means home
    }
    /// <param name="stay">Nobody asked for the home screen, so the quick menu or a game that's starting or closing stays up.</param>
    public void GoHome(bool stay = false)
    {
        turn++; Ui(() =>
        {
            // Already here: a game that ended a moment ago mustn't close what the player has opened since.
            if (wm.Active && Win32.GetForegroundWindow() == shell.Handle) { shell.Emit("home", new { here = true, stay }); return; }
            wm.StopWaiting(); keyboard.Dismiss(); var fromDesktop = !wm.Active; wm.Active = true; restored = false; shell.SetBusy(false);
            Win32.ForceForeground(shell.Handle); shell.FocusView(); shell.Emit("home", new { fromDesktop, stay });
        });
    }
    /// <summary>What Steam calls this game: its own number, or the hidden shortcut's if that's how it was started.</summary>
    static uint? SteamLayout(Entry e, Session? s) => Stores.SteamDir is null ? null : e.Source == "steam" && uint.TryParse(e.SteamAppId, out var id) ? id : s?.ViaSteam == true ? SteamBridge.Shortcut : null;
    long pressed;
    /// <summary>Until every button is up. The press that chose "back to the game" would count in the game as well.</summary>
    void LetGo() { for (var until = Environment.TickCount64 + 2000; Environment.TickCount64 < until && Environment.TickCount64 - Volatile.Read(ref pressed) < 90;) Thread.Sleep(15); }
    void Back(nint h) { turn++; Ui(keyboard.Dismiss); shell.Emit("leaving"); LetGo(); wm.Activate(h); if (wm.Find(h)?.Session is { IsGame: true, Quitting: false } s) shell.Emit("started", new { id = s.Entry.Id, game = true }); if (wm.Find(h)?.Override == Mode.Game) Park(h); Ui(() => shell.SetBusy(true)); }
    /// <summary>Brings the program that plays to the front. One that hid itself next to the clock has no window to show, so it's started again, which opens the one it has.</summary>
    void ShowPlayer()
    {
        var id = media?.App ?? throw new IOException("Nothing is playing."); var name = Shell.NowPlaying.Named(id); bool Its(string exe) => exe.Length > 0 && (Path.GetFileName(exe).Equals(id, StringComparison.OrdinalIgnoreCase) || Shell.NowPlaying.Named(Path.GetFileName(exe)).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (wm.List().FirstOrDefault(w => w.Pid != Environment.ProcessId && Its(w.Exe)) is { } open) { Back(open.Hwnd); return; }
        if (lib.All.FirstOrDefault(e => e.Installed && !Kind.Playable(e.EffectiveKind) && (e.Launch.Target.Equals(id, StringComparison.OrdinalIgnoreCase) || e.Launch.Type == "exe" && Its(e.Launch.Target))) is { } e) { launcher.Launch(e); return; }
        if (id.Contains('!') && !Paths.Testing) { Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + id) { UseShellExecute = true }); return; }
        throw new IOException($"{name} has no window to show.");
    }
    /// <summary>A pointer that just appeared is easiest to find in the middle.</summary>
    void Middle() { if (pads.Connected.Count == 0) return; var at = Win32.GetForegroundWindow(); var m = Win32.MonitorRect(at != 0 ? at : shell.Handle); Win32.SetCursorPos((m.L + m.R) / 2, (m.T + m.B) / 2); }
    /// <summary>The real pointer stays wherever it was last put, on top of the game. The corner is out of the way.</summary>
    void Park(nint h) { if (!wm.Active || h == shell.Handle || Win32.GetForegroundWindow() != h) return; var m = Win32.MonitorRect(h); Win32.SetCursorPos(m.R - 1, m.B - 1); }
    void Chord(Btn b)
    {
        if (!wm.Active) return;
        switch (b)
        {
            case Btn.LB: wm.Snapshot(); wm.Cycle(-1); break;
            case Btn.RB: wm.Snapshot(); wm.Cycle(1); break;
            case Btn.X:
                if (Win32.GetForegroundWindow() == shell.Handle) break;
                SetPointer(Win32.GetForegroundWindow(), wm.ModeNow() != Mode.Mouse); break;
            case Btn.Y: Ui(ToggleKeyboard); break;
            case Btn.Menu: HomeButton(); break;
            case Btn.View: _ = TakePicture(Win32.GetForegroundWindow()); break;
            case Btn.B: if (Win32.GetForegroundWindow() is var h && h != shell.Handle) { if (wm.Find(h)?.Session is { IsGame: true } g) shell.Emit("quitgame", new { id = g.Entry.Id }); else wm.Close(h); } break;
        }
    }
    /// <summary>The home button: the game steps back and everything you might want mid-game is one press away. From says whether closing the menu returns to it.</summary>
    TaskCompletionSource? quickReady; bool opening; volatile int turn;
    async void QuickMenu()
    {
        if (opening) return; var mine = ++turn;
        // Nothing to go back to yet. The launch screen is where a start can be cancelled, and the menu would open underneath it.
        if (wm.Coming != null) { wm.LeaveLauncher(); Ui(() => { keyboard.Dismiss(); shell.SetBusy(false); Win32.ForceForeground(shell.Handle); shell.FocusView(); shell.Emit("front", true); }); return; }
        var fg = Win32.GetForegroundWindow(); var away = fg != shell.Handle; var list = wm.List();
        var w = (away ? wm.Find(fg) : null) ?? list.Where(x => x.LastActive != default || x.Session?.IsGame == true).OrderByDescending(x => x.Session?.IsGame == true).ThenByDescending(x => x.LastActive).FirstOrDefault();
        var behind = away && wm.Active ? wm.Snapshot(true) : null; opening = away; var ready = quickReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui(hud.Hide); pads.Rumble(0x2000, 0x3000, 40);
        shell.Emit("windows", Windows()); shell.Emit("quick", new { hwnd = w?.Hwnd.ToString(), id = w is null ? null : w.Session?.Entry.Id ?? lib.GameByExe(w.Exe)?.Id, title = w?.Title, behind, from = away && w != null, tab = w?.Session is { } on && on.Id == padsStale ? "pads" : away || w?.Session?.IsGame == true ? null : "power" });
        if (!away) return;
        await Task.WhenAny(ready.Task, Task.Delay(700)); opening = false; if (w is null) { GoHome(); return; }
        Ui(() => { wm.StopWaiting(); keyboard.Dismiss(); wm.Active = true; restored = false; shell.SetBusy(false); Win32.ForceForeground(shell.Handle); shell.FocusView(); shell.Emit("front", true); wm.HoldBack(Win32.GetForegroundWindow()); });
        // A game that's busy loading can keep the front for a while. The menu would be open behind it, out of reach.
        for (var i = 0; i < 20; i++) { await Task.Delay(200); if (turn != mine || !wm.Active) return; if (Win32.GetForegroundWindow() == fg) Ui(() => { Win32.ForceForeground(shell.Handle); shell.FocusView(); }); else if (i > 4) return; }
    }
    List<string> Players()
    {
        var l = pads.Connected.ToList();
        if (settings.StarterFirst && l.FindIndex(p => p.Key == pads.LastUsed) is > 0 and var i) { var p = l[i]; l.RemoveAt(i); l.Insert(0, p); }
        return [.. l.Select(p => p.Path)];
    }
    /// <summary>Turns the pointer on or off for a window, and remembers it for that program.</summary>
    void SetPointer(nint h, bool on)
    {
        if (wm.SetMouse(h, on) is not { } w) return;
        if (w.Session is { IsGame: true } s) { if (wm.IsItself(h)) lib.Update(s.Entry.Id, e => e.Input = on ? "mouse" : "pad"); /* an emulator runs many games, so this belongs to the game */ }
        else if (w.Pid != Environment.ProcessId && Path.GetFileName(w.Exe) is { Length: > 0 } exe) { settings.Pointer[exe.ToLowerInvariant()] = on; settings.Save(); }
        if (on) Say("Pointer on", "Left stick moves, A clicks, X right-clicks, right stick scrolls, Y opens the keyboard."); else Say("Pointer off", "The controller goes straight to the program.");
    }
    /// <summary>The game whose start was cancelled, in case it was still being prepared.</summary>
    volatile string? calledOff;
    (Session S, nint Hwnd)? Running(string id) => wm.Sessions.FirstOrDefault(x => x.Entry.Id == id) is { } s && wm.List().FirstOrDefault(w => w.Session == s) is { } w ? (s, w.Hwnd) : null;
    /// <summary>Goes back to the game and presses the emulator's own shortcut, once the game really has the keyboard.</summary>
    async Task<bool> Command(string id, string what)
    {
        if (Running(id) is not { } r || r.S.Backend is not { } b || Backends.Commands(b, r.S.Hardcore).FirstOrDefault(c => c.Id == what) is not { } cmd) throw new IOException("That game isn't running any more.");
        if (what == "load" && b == "retroarch" && !backends.StatesFor(r.S.Entry).Any(s => s.Slot >= 0)) throw new IOException("There's no save for this game yet.");
        var before = Backends.LastWrite(b); await Task.Run(() => Back(r.Hwnd));
        for (var i = 0; i < 20 && Win32.GetForegroundWindow() != r.Hwnd; i++) await Task.Delay(100);
        if (Win32.GetForegroundWindow() != r.Hwnd) throw new IOException("The game didn't come back to the front.");
        await Task.Delay(350);
        foreach (var k in cmd.Keys) Win32.Key(k, true); await Task.Delay(90); foreach (var k in cmd.Keys.Reverse()) Win32.Key(k, false); // held long enough for a slow frame
        if (what != "save") { if (what == "load" && b == "retroarch") Say("Loaded your last save"); return true; }
        for (var i = 0; i < 30; i++) { await Task.Delay(100); if (Backends.LastWrite(b) > before) { Say("Saved"); return true; } }
        Say("That didn't save", "The game may not support saving here. Try again in a moment."); return false;
    }
    string padsSeen = "", padsStale = ""; int padsRound;
    /// <summary>A controller came or went, or the order changed, while a game is running.</summary>
    async Task PadsMoved()
    {
        var sig = string.Join("|", pads.Connected.Select(p => p.Path)); if (sig == padsSeen) return; var fewer = pads.Connected.Count < padsSeen.Split('|', StringSplitOptions.RemoveEmptyEntries).Length; padsSeen = sig;
        var round = Interlocked.Increment(ref padsRound); var s = wm.Sessions.FirstOrDefault(x => x.HasPads && x.Seen); if (s?.ExePath is not { } exe) return;
        await Task.Delay(2200); if (round != padsRound) return; // let it settle, Windows announces a controller in several steps
        var now = await Task.Run(PadProbe.Look); if (PadSetup.AtStart() is not { } was || round != padsRound || !wm.Sessions.Contains(s)) return;
        // RetroArch numbers its controllers afresh whenever one comes or goes, which moves everyone after it to another seat. The others keep track by themselves.
        var retro = Path.GetFileNameWithoutExtension(exe).Equals("retroarch", StringComparison.OrdinalIgnoreCase); var same = PadSetup.SameSeats(was, now) && PadSetup.Order(now, Players()).Select(p => p.Index).SequenceEqual(was.Select(p => p.Index));
        var joined = !same && s.Seats > 0 && s.Backend is { } b && PadSetup.Joined(b, was, now, s.Seats); if (joined) PadSetup.Remember(now);
        var recount = (same || joined) && retro && PadSetup.CanRecount(exe); if (joined && (recount || !retro)) { padsStale = ""; Log.Info("a controller joined mid-game"); if (recount) await Recount(s, round); Say("Controller connected", now.Count - was.Count == 1 ? $"Player {now.Count} can play now." : null); return; }
        padsStale = !same || retro && !recount ? s.Id : "";
        Log.Info($"controllers changed mid-game, same as at the start: {same}");
        if (recount) { await Recount(s, round); return; }
        if (padsStale.Length == 0 || fewer && !retro) return;
        if (fewer) Say("A controller switched off", "Turn it back on to carry on, or press the home button to play without it.", 7); else Say("Controllers changed", "Press the home button to use them in this game.", 7);
    }
    /// <summary>Everyone is back in the same seat, so RetroArch only has to look again. Waits until the game has the keyboard.</summary>
    async Task Recount(Session s, int round)
    {
        bool Front() => wm.Find(Win32.GetForegroundWindow())?.Session == s;
        for (; round == padsRound && wm.Sessions.Contains(s); await Task.Delay(200))
        {
            if (!Front()) continue;
            Win32.Key(0x46, true); await Task.Delay(90); Win32.Key(0x46, false); await Task.Delay(1300); // to a window
            for (var i = 0; i < 100 && !Front(); i++) await Task.Delay(200);
            if (Front()) { Win32.Key(0x46, true); await Task.Delay(90); Win32.Key(0x46, false); } // and back
            Log.Info("asked RetroArch to count its controllers again"); return;
        }
    }
    /// <summary>Starts the running game again with the controllers as they are now, from where it was if the emulator can save.</summary>
    async Task<object> Rejoin(string id)
    {
        if (Running(id) is not { } r) throw new IOException("That game isn't running any more.");
        int? slot = null;
        if (r.S.Backend == "retroarch" && !r.S.Hardcore) { if (!await Command(id, "save")) return new { ok = false }; await Task.Delay(400); slot = backends.StatesFor(r.S.Entry).Where(s => s.Slot >= 0).MaxBy(s => s.At)?.Slot; }
        shell.Emit("leaving"); _ = Task.Run(() => wm.Quit(r.S));
        for (var i = 0; i < 75 && wm.Sessions.Contains(r.S); i++) await Task.Delay(200);
        if (wm.Sessions.Contains(r.S)) throw new IOException("The game didn't close. It may be asking you something.");
        await Task.Delay(1200); // its own settings go back first
        var again = lib.Get(id) ?? r.S.Entry; await Task.Run(() => launcher.Launch(again, r.S.Variant, slot)); return new { ok = true };
    }
    void Guide() { var on = router.CurrentMode() == Mode.Mouse && !keyboard.IsOpen && pads.Connected.Count > 0 && wm.Beside(); Ui(() => guide.Set(on)); }
    void ToggleKeyboard() { if (keyboard.IsOpen) keyboard.Dismiss(); else { keyboard.Scale = settings.TextSize; keyboard.Open(); } }
    async Task TakePicture(nint h)
    {
        var w = wm.Find(h); var e = w?.Session?.Entry ?? (w is null ? null : lib.GameByExe(w.Exe)); var name = h == shell.Handle ? "Summa" : e?.CustomName ?? e?.Name ?? w?.Title ?? "Screenshot";
        try { await Task.Run(() => Captures.Take(name, h)); pads.Rumble(0x2000, 0x3000, 40); shell.Emit("captured"); Say("Screenshot saved", "It's in Captures."); } catch (Exception x) when (x is IOException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException) { Log.Error("screenshot", x); Say("That screenshot didn't work", x.Message); }
    }
    /// <summary>Windows' own recorder listens for Win+Alt and a letter.</summary>
    static async void Chords(ushort key) { ushort[] all = [0x5B, 0x12, key]; foreach (var k in all) Win32.Key(k, true); await Task.Delay(90); foreach (var k in all.Reverse()) Win32.Key(k, false); }

    Timer? sleeper; DateTime? sleepAt;
    void SleepIn(int minutes)
    {
        sleeper?.Dispose(); sleeper = null; sleepAt = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null; shell.Emit("timer", sleepAt); if (minutes <= 0) return; var warned = false;
        sleeper = new(_ =>
        {
            var left = sleepAt - DateTime.Now; if (left is null) return;
            if (!warned && left < TimeSpan.FromSeconds(61)) { warned = true; Say("Going to sleep in a minute", "Turn off the sleep timer under Power to stay awake.", 12); }
            if (left > TimeSpan.Zero) return; SleepIn(0); if (Paths.Testing) Log.Info("the timer would put the PC to sleep now"); else SystemControl.Power("sleep");
        }, null, 1000, 1000);
    }
    void Say(string t, string? b = null, double s = 3.2) => Ui(() => hud.Say(t, b, s));

    NowPlaying? media; Discord? discord;
    /// <summary>Hidden games stay private, and a game with its own Discord status keeps it.</summary>
    void ShowPlaying(Session? over = null)
    {
        discord ??= new(settings); var s = wm.Sessions.LastOrDefault(o => o != over && o.IsGame && !o.OwnDiscord && !o.Entry.Hidden); if (s is null) { discord.Set(null); return; }
        var e = s.Entry; var where = e.Kind == Kind.Rom ? lib.Systems.FirstOrDefault(x => x.Id == e.System)?.Name : e.Kind == Kind.Port ? "PC version" : null;
        discord.Set(new(e.CustomName ?? e.Name, where, s.Started, e.SteamAppId is { } app ? $"https://shared.steamstatic.com/store_item_assets/steam/apps/{app}/library_600x900.jpg" : null));
    }
    void Ended(Session s)
    {
        if (s.PadSetup) _ = Task.Run(async () => { await Task.Delay(700); if (launcher.Starting != s.ExePath && !wm.Sessions.Any(o => o != s && o.PadSetup && o.ExePath == s.ExePath)) new PadSetup().Restore(s.ExePath); }); // after the emulator has written its own settings, and not under a game that has already started again
        if (s.Quitting && !s.Seen) { _ = Task.Run(() => launcher.Over(s, 0)); shell.Emit("ended", new { id = s.Entry.Id, seconds = 0 }); return; }
        if (!s.Seen) { _ = Task.Run(() => launcher.Over(s, 0)); shell.Emit("failed", new { id = s.Entry.Id }); return; }
        var secs = (long)(s.LastAlive - s.Started).TotalSeconds;
        if (Kind.Playable(s.Entry.EffectiveKind)) lib.Update(s.Entry.Id, e =>
        {
            e.PlaySeconds += secs; e.LastPlayed = DateTime.Now; e.PlayCount++; Around.Remember(new(e.Id, s.Started, secs));
            if (e.Status == "Want to play" && settings.Statuses.Contains("Playing")) e.Status = "Playing";
        });
        _ = Task.Run(() => { launcher.Over(s, secs); recomps.Over(s.Entry); });
        shell.Emit("ended", new { id = s.Entry.Id, seconds = secs }); ShowPlaying(s);
        Log.Info($"session over: {s.Entry.Name} {secs}s");
        if ((settings.ReturnHomeOnExit || s.Quitting) && s.IsGame && wm.Active && !wm.Sessions.Any(o => o != s && o.IsGame)) GoHome(); // unless the next game is already up
    }

    void ToDesktop() { wm.Active = false; RestoreDesktop(); Ui(() => { keyboard.Dismiss(); cursor.Away(); Win32.ShowWindowAsync(shell.Handle, Win32.SW_MINIMIZE); }); Say("You're on the desktop", "Press the home button to come back."); }
    public void RestoreDesktop() { SystemPointer.Show(); if (restored) return; restored = true; try { wm.RestoreAll(); } catch (Exception e) { Log.Error("restore", e); } }

    /// <summary>A game from the store gets the pictures its own project has. Anything found elsewhere stays.</summary>
    async Task Dress(string id, CatalogItem it)
    {
        await Task.Delay(6000); // the usual search goes first
        foreach (var (what, from) in new[] { ("hero", it.Shot), ("cover", it.Kind == StoreList.Homebrew ? null : it.Icon ?? it.Shot) })
            try { var has = art.Get(id); var url = from is null || from.Contains('/') ? from : Paths.Bundled(from); if (url != null && (what == "hero" ? has?.Hero : has?.Cover) is null) await art.Use(id, what, url); } catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn($"pictures for {it.Name}: {e.Message}"); }
    }
    async Task OpenApp(string name, string? at)
    {
        var title = name switch { "files" => "Files", "stats" => "Statistics", "captures" => "Captures", "trophies" => "Achievements", _ => throw new IOException("There's no app with that name.") };
        if (shell.Apps.Values.FirstOrDefault(a => a.App == name) is { } open) { if (at != null) shell.Emit(open, "at", at); Win32.ForceForeground(open.Handle); return; }
        var w = new AppWindow(shell, name, title); w.Show(); shell.Apps[w.Handle] = w; wm.RegisterOwn(w.Handle); var h = w.Handle; w.Closed += (_, _) => shell.Apps.TryRemove(h, out _); Win32.ForceForeground(h); await w.Load(at, testPort > 0);
    }
    void CloseApp(string name) { if (shell.Apps.Values.FirstOrDefault(a => a.App == name) is { } w) { var front = Win32.GetForegroundWindow() == w.Handle; if (front) GoHome(); shell.Apps.TryRemove(w.Handle, out _); Ui(w.Close); } }

    /// <param name="bare">Only the page and an X, for signing in. A browser that's open with tabs in it keeps its bar.</param>
    async Task OpenBrowser(string url, bool bare = false)
    {
        if (browser is null)
        {
            browser = new BrowserWindow(shell.Env, settings, shell); browser.Closed += (_, _) => { browser = null; GoHome(); }; browser.Torrent += x => Offer(() => x is byte[] file ? torrents.Found(file) : torrents.Found((string)x)); browser.AddressFocused += () => Write(null);
            browser.Typing += end => { if (DateTime.Now - keyboard.Gone > TimeSpan.FromMilliseconds(700)) Write(end); }; browser.TypingOver += keyboard.Dismiss; browser.Show(); wm.RegisterOwn(browser.Handle); browser.Bare = bare;
        }
        else if (!bare) browser.Bare = false;
        Win32.ForceForeground(browser.Handle); await browser.Open(url);
    }

    /// <summary>The on-screen keyboard, for somebody who came here with a controller.</summary>
    void Write(double? end) { if (!keyboard.IsOpen && (router.CurrentMode() == Mode.Mouse && pads.Connected.Count > 0 || testPort > 0)) { keyboard.Scale = settings.TextSize; keyboard.Open(end); } }

    // ---------- answers for the UI ----------
    object Windows() => wm.List().Select(w => new { hwnd = w.Hwnd.ToString(), title = w.Title, exe = Path.GetFileNameWithoutExtension(w.Exe), entry = w.Session?.Entry.Id ?? lib.GameByExe(w.Exe)?.Id, shot = w.Shot is null ? null : "shots/" + w.Shot, icon = w.Shot is null && w.Icon is { } ic ? "shots/" + ic : null, game = w.Session?.IsGame ?? false, pointer = wm.ModeFor(w.Hwnd) == Mode.Mouse }).ToList();
    string? OriginOf(Entry e) => e.Origin ?? (e.EffectiveKind == Kind.Port ? recomps.OriginOf(e.Name, store.RepoOf(e.Id)) : null);
    /// <summary>Which entries are editions of the same game.</summary>
    Dictionary<string, string> Games(List<Entry>? all = null)
    {
        var years = lib.Systems.ToDictionary(s => s.Id, s => s.Year);
        all ??= lib.All; var roms = all.Where(e => e.EffectiveKind == Kind.Rom).Select(e => Editions.Key(e.CustomName ?? e.Name)).ToHashSet();
        return Editions.Group(all, e => e.EffectiveKind == Kind.Port ? new(e.CustomName ?? Editions.Known(recomps.GameOf(e, store.RepoOf(e.Id)), roms), OriginOf(e)) : new(e.CustomName ?? e.Name, null, Editions.YearOf(meta.For(e).Released)), s => years.TryGetValue(s, out var y) ? y : null);
    }
    List<Entry> SameGame(string id) { var all = lib.All; var g = Games(all); return g.TryGetValue(id, out var k) ? [.. all.Where(e => g.GetValueOrDefault(e.Id) == k)] : [.. all.Where(e => e.Id == id)]; }
    /// <summary>Changes entries. What belongs to the game goes to every edition of it.</summary>
    void Set(string[] ids, JsonElement set, bool only)
    {
        var all = lib.All; var g = set.EnumerateObject().Any(f => Editions.Shared(f.Name, only)) ? Games(all) : []; var games = ids.Select(i => g.GetValueOrDefault(i)).OfType<string>().ToHashSet(); var own = ids.ToHashSet();
        var others = all.Where(e => !own.Contains(e.Id) && g.TryGetValue(e.Id, out var k) && games.Contains(k)).Select(e => e.Id).ToHashSet();
        lib.UpdateMany(own.Concat(others), e => SetFields(e, set, settings, others.Contains(e.Id) ? f => Editions.Shared(f, only) : null));
    }
    List<object> Shapes()
    {
        var all = lib.All; var g = Games(all); var of = all.Where(e => g.ContainsKey(e.Id)).GroupBy(e => g[e.Id]).ToDictionary(x => x.Key, x => x.OrderByDescending(e => e.Modified ?? e.LastPlayed ?? default).ToList());
        return [.. all.Select(e => Shape(e, g.GetValueOrDefault(e.Id) is { } k ? k : null, of))];
    }
    object Shape(Entry e, string? game = null, Dictionary<string, List<Entry>>? games = null)
    {
        var a = art.Get(e.Id); var d = meta.For(e); var with = game is null ? [e] : games![game];
        return new { game, e.Picked, real = e.CustomName is null ? null : e.Name, e.Installed, status = with.Select(x => x.Status).FirstOrDefault(x => x != null), score = with.Select(x => x.Score).FirstOrDefault(x => x != null), lists = with.SelectMany(x => x.Lists ?? []).Distinct().ToList() is { Count: > 0 } ls ? ls : null, sort = e.SortName, e.Size, count = e.PlayCount, modified = e.Modified, ways = e.Actions?.Select(x => x.Name), e.Way, manual = e.Manual, none = e.Launch.Type == "none" && !(e.Actions?.Count > 0), only = e.Launch.Type == "none", facts = Facts(d), e.Id, name = e.CustomName ?? e.Name, kind = e.EffectiveKind, e.System, e.Source, fav = with.Any(x => x.Favorite), e.Hidden, last = e.LastPlayed, played = e.PlaySeconds, added = e.Added, e.Input, e.Borderless, e.Emulator, versions = e.Files?.Count > 1 ? e.Files.Select(f => f.Label) : null, cover = a?.Cover, hero = a?.Hero, icon = a?.Icon, logo = a?.Logo, arted = a?.Round >= ArtService.Now && a.Cover != null || a?.Missed > DateTime.Now.AddDays(-7), origin = OriginOf(e), e.Recomp, tile = e.RecompGame };
    }

    async Task<object?> Call(string m, JsonElement p)
    {
        string S(string k) => p.GetProperty(k).GetString()!;
        string? O(string k) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool F(string k) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
        string[] L(string k) => [.. p.GetProperty(k).EnumerateArray().Select(x => x.GetString()!)];
        nint H() => nint.Parse(S("hwnd"));
        Entry E() => lib.Get(S("id")) ?? throw new IOException("That's no longer in the library.");
        if (m.StartsWith("recomp.")) return await Recomp(m, p);
        if (await More(m, p) is var more && more != Unknown) return more; if (await Extra(m, p) is var extra && extra != Unknown) return extra; if (await KeyCalls(m, p) is var key && key != Unknown) return key; if (await FileCalls(m, p) is var file && file != Unknown) return file; if (await DirectCalls(m, p) is var own && own != Unknown) return own;
        switch (m)
        {
            case "intro.list": return await Task.Run(LaunchVideos.All); case "intro.add": { var f = S("path"); return await Task.Run(() => LaunchVideos.Add(f)); } case "intro.remove": LaunchVideos.Remove(S("id")); return true;
            case "boot": return new { remote = remote.Brief, media = media?.Now, intro = LaunchVideos.Next(settings)?.Url, notes = notes.All, loads = loads.Now.Concat(direct.Jobs).Concat(xbox.Now), hibernate = SystemControl.CanHibernate, hdr = Around.Hdr, settings, pads = pads.Connected, status = SystemControl.Status(), windows = Windows(), scanning = lib.Scanning, version = typeof(Host).Assembly.GetName().Version!.ToString(3), admin = Environment.IsPrivilegedProcess, systems = lib.Systems.Select(s => new { s.Id, s.Short, s.Name, s.Maker, s.Year, s.Color, classic = s.Cores.Count > 0 }) };
            case "library": return await Task.Run(() => Shapes());
            case "scan": _ = Scan(F("full")); return true;
            case "scan.stop": lib.CancelScan(); return true;
            case "art": { var ids = L("ids"); await Task.Run(() => art.Want(ids)); return true; }
            case "launch": { var e = E(); calledOff = null; var v = p.TryGetProperty("version", out var x) ? x.GetInt32() : -1; if (F("away")) shell.Emit("leaving"); int? slot = p.TryGetProperty("slot", out var sl) && sl.ValueKind == JsonValueKind.Number ? sl.GetInt32() : null; var s = await Task.Run(() => launcher.Launch(e, v, slot, p.TryGetProperty("way", out var wy) && wy.ValueKind == JsonValueKind.Number ? wy.GetInt32() : null)); if (calledOff == e.Id) _ = Task.Run(() => wm.Quit(s)); return new { session = s.Id }; }
            case "launch.leave": { wm.StopWaiting(); calledOff = S("id"); if (wm.Sessions.LastOrDefault(s => s.Entry.Id == calledOff) is { } s) _ = Task.Run(() => wm.Quit(s)); return true; }
            case "game.show": { if (Running(S("id")) is { } r) await Task.Run(() => Back(r.Hwnd)); else throw new IOException("That game isn't running any more."); return true; }
            case "game.quit":
            {
                var id = S("id"); if (wm.Sessions.LastOrDefault(s => s.Entry.Id == id) is not { } s) { if (p.TryGetProperty("hwnd", out var hw) && nint.TryParse(hw.GetString(), out var h)) { wm.Close(h); for (var i = 0; i < 40 && Win32.IsWindow(h); i++) await Task.Delay(200); if (Win32.IsWindow(h)) wm.Kill(h); } shell.Emit("ended", new { id, seconds = 0 }); return true; } // one that was open before Summa
                Ui(() => { Win32.ForceForeground(shell.Handle); shell.FocusView(); });
                _ = Task.Run(async () => { if (!await wm.Quit(s)) shell.Emit("stuck", new { id }); }); return true;
            }
            case "entry.details": { var e = E(); var all = e.Kind == Kind.Rom ? lib.EmulatorsFor(e.System!) : null; var use = e.Kind == Kind.Rom ? lib.Pick(e) : null;
                return new
                {
                    path = e.Files?[0].Path ?? e.Launch.Target, dir = e.InstallDir, args = e.ExtraArgs, emulators = all?.Select(Copy), chosen = all is null ? null : LibraryService.Find(all, e.Emulator)?.Key, uses = use?.Name,
                    command = use?.Profile.Args, version = e.Version is null ? -1 : e.Files?.FindIndex(f => f.Path == e.Version) ?? -1, e.Resume, e.Retro, e.SteamInput, e.SetUpPads, e.Wii, canResume = use is { Managed: true, EmulatorId: "retroarch" }, canTune = use is { Managed: true }, direct = e.Installed && Direct.Find(e.Id) != null, canPads = use != null && !Policy.HandsOff(e.System) && PadSetup.Supported.Contains(use.EmulatorId), steam = SteamBridge.Installed, github = store.InstalledList.FirstOrDefault(i => i.EntryId == e.Id)?.Repo
                };
            }
            case "game.menu": { var e = E(); var r = Running(e.Id); return new { layout = SteamLayout(e, r?.S) is > 0, rejoin = r?.S.HasPads == true, stale = r?.S.Id == padsStale, keeps = r?.S is { Backend: "retroarch", Hardcore: false }, hwnd = r?.Hwnd.ToString(), can = r?.S.Backend is { } b ? Backends.Commands(b, r!.Value.S.Hardcore).Select(c => c.Id) : [], states = await Task.Run(() => backends.StatesFor(e).Take(12).Select(s => new { s.Slot, s.At, s.Shot })) }; }
            case "steam.layout": { var e = E(); if (SteamLayout(e, Running(e.Id)?.S) is not { } app) throw new IOException("Steam doesn't know this game."); if (Paths.Testing) { Log.Info($"test: steam://controllerconfig/{app}"); return true; } Process.Start(new ProcessStartInfo($"steam://controllerconfig/{app}") { UseShellExecute = true }); Forward("steam"); return true; }
            case "game.rejoin": return await Rejoin(S("id"));
            case "game.do": return await Command(S("id"), S("what"));
            case "entry.set":
                Set([S("id")], p, F("only")); return true;
            case "entry.split": { var e = E(); lib.Update(e.Id, x => x.Game = Editions.Separate(x)); return true; }
            case "entry.join": { var to = Editions.Join(); lib.UpdateMany(SameGame(S("id")).Concat(SameGame(S("with"))).Select(e => e.Id).ToHashSet(), e => e.Game = to); return true; }
            case "entry.remove": lib.Remove(S("id")); return true;
            case "console.options":
            {
                var sys = S("system"); var all = lib.EmulatorsFor(sys); var use = O("id") is { } one && lib.Get(one) is { } g ? lib.Pick(g) : LibraryService.Find(all, settings.SystemEmulator.GetValueOrDefault(sys)) ?? all.FirstOrDefault();
                return new
                {
                    uses = use?.Name, managed = use?.Managed == true, shared = use is { Managed: true, EmulatorId: "retroarch" }, app = use is null ? null : lib.All.FirstOrDefault(e => e.EffectiveKind == Kind.Emulator && e.Launch.Target.Equals(use.Exe, StringComparison.OrdinalIgnoreCase))?.Id, emulators = all.Select(Copy),
                    levels = use is { Managed: true } && Presets.For(use.Core ?? use.EmulatorId, sys, "ultra", 1080).Count > 0 ? Presets.Levels.ToDictionary(l => l, l => Presets.For(use.Core ?? use.EmulatorId, sys, l, Presets.Screen(settings.Screen))) : null,
                    options = use is { Managed: true } ? ConsoleOptions.For(use.Core ?? use.EmulatorId, sys).Select(t => new { t.Id, t.Title, t.Note, t.Usual, choices = t.Choices.Select(c => new[] { c.Id, c.Name }) }) : null
                };
            }
            case "presets": return new { auto = Presets.Auto, card = Presets.Best?.Name, processor = Presets.Processor, lines = Presets.Screen(settings.Screen), aims = Presets.Levels.ToDictionary(l => l, l => Presets.Aim(l, Presets.Screen(settings.Screen))) };
            case "console.uses": return lib.Systems.Where(s => !Policy.HandsOff(s.Id) && lib.All.Any(e => e.Kind == Kind.Rom && e.System == s.Id)).ToDictionary(s => s.Id, s => { var all = lib.EmulatorsFor(s.Id); var use = LibraryService.Find(all, settings.SystemEmulator.GetValueOrDefault(s.Id)) ?? all.FirstOrDefault(); return new { name = use?.Name, managed = use?.Managed == true }; });
            case "system.emulators": { var sys = S("system"); return lib.EmulatorsFor(sys).Select(Copy); }
            case "system.hunt": { var sys = S("system"); await Task.Run(() => lib.Hunt(sys)); return lib.EmulatorsFor(sys).Select(Copy); }
            case "pads.seat": pads.Seat(S("key"), p.GetProperty("player").GetInt32()); return true;
            case "pads.identify": pads.Rumble(0x6000, 0x8000, 350, S("key")); return true;
            case "pads.ask": pads.Ask(F("on")); return true;
            case "system.emulator.set": settings.SystemEmulator[S("system")] = S("key"); settings.Save(); return true;

            case "windows": return Windows();
            case "win.show": { var h = H(); await Task.Run(() => Back(h)); return true; }
            case "win.pointer": { var h = H(); var on = F("on"); await Task.Run(() => Back(h)); SetPointer(h, on); return true; }
            case "conflicts": return await Task.Run(() => Conflicts.Look((F("all") || wm.BigPictureAtStart) && wm.List().Any(WindowManager.IsBigPicture)).Where(c => F("all") || !settings.Settled.Contains(c.Id)).ToList());
            case "steam.settings": { var page = S("page"); if (page is not ("controller" or "interface")) throw new IOException("Unknown settings page."); Process.Start(new ProcessStartInfo("steam://settings/" + page) { UseShellExecute = true }); Forward("steam"); return true; }
            case "ui.error": Log.Error("ui", new Exception(S("text"))); return true;
            case "win.close": wm.Close(H()); return true;
            case "win.kill": wm.Kill(H()); return true;

            case "status": return SystemControl.Status();
            case "volume": SystemControl.SetVolume(p.GetProperty("level").GetInt32()); return SystemControl.Status();
            case "mute": SystemControl.SetMute(F("on")); return SystemControl.Status();
            case "audio": return SystemControl.AudioOutputs();
            case "audio.set": SystemControl.SetAudioOutput(S("id")); return SystemControl.AudioOutputs();
            case "power": SystemControl.Power(S("what")); return true;
            case "desktop": ToDesktop(); return true;
            case "quit": RestoreDesktop(); Application.Current.Shutdown(); return true;
            case "elevate":
                try { Process.Start(new ProcessStartInfo(Paths.Exe) { UseShellExecute = true, Verb = "runas", Arguments = Paths.DataArg + "--wait-for " + Environment.ProcessId }); } catch (System.ComponentModel.Win32Exception) { throw new IOException("Windows didn't grant permission."); }
                RestoreDesktop(); Application.Current.Shutdown(); return true;
            case "winsettings": { var page = S("page"); if (!System.Text.RegularExpressions.Regex.IsMatch(page, "^[a-z-]+$")) throw new IOException("Unknown settings page."); Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true }); return true; }
            case "keyboard": if (F("open")) { if (pads.Connected.Count > 0 || testPort > 0) { keyboard.Scale = settings.TextSize; keyboard.Open(); } } else keyboard.Dismiss(); return true;
            case "rumble": pads.Rumble(0x3000, 0x5000, 60); return true;
            case "autostart": if (p.ValueKind == JsonValueKind.Object) SystemControl.Autostart = F("on"); return SystemControl.Autostart;
            case "gamebar": if (p.ValueKind == JsonValueKind.Object) SystemControl.GameBarButton = F("on"); return SystemControl.GameBarButton;
            case "steam": return new { found = Stores.SteamDir != null, running = SteamBridge.SteamRunning, installed = SteamBridge.Installed };
            case "steam.install": if (SteamBridge.Install() is { } err) throw new IOException(err); settings.SteamBridge = true; settings.Save(); return true;
            case "steam.close": if (Stores.SteamDir is { } sd) Process.Start(new ProcessStartInfo(Path.Combine(sd, "steam.exe"), "-shutdown") { UseShellExecute = true }); for (var i = 0; i < 40 && SteamBridge.SteamRunning; i++) await Task.Delay(500); return !SteamBridge.SteamRunning;
            case "settings.set": SetSettings(p); if (p.TryGetProperty("shopsOff", out _)) shops.Forget(); if (p.TryGetProperty("discordStatus", out _) || p.TryGetProperty("discordApp", out _)) ShowPlaying(); return settings;
            case "media.show": await Task.Run(ShowPlayer); return true;
            case "media.do": await (media ?? throw new IOException("Nothing is playing.")).Do(S("what")); return true;

            case "app": await await shell.Dispatcher.InvokeAsync(() => OpenApp(S("name"), p.TryGetProperty("at", out var spot) && spot.ValueKind == JsonValueKind.String ? spot.GetString() : null)); return true;
            case "app.leave": { var to = S("to"); CloseApp(S("name")); if (to == "files") await await shell.Dispatcher.InvokeAsync(() => OpenApp(to, O("at"))); else if (to is "store" or "settings" or "recomps" or "games" or "systems" or "media") shell.Emit("go", new { to, view = p.TryGetProperty("view", out var v) ? v : (JsonElement?)null }); return true; }
            case "app.start": { var id = E().Id; GoHome(); shell.Emit("start", new { id }); return true; }
            case "quick.ready": quickReady?.TrySetResult(); return true;
            case "capture": { var h = H(); await Task.Run(() => Back(h)); for (var i = 0; i < 20 && Win32.GetForegroundWindow() != h; i++) await Task.Delay(100); await Task.Delay(900); await TakePicture(h); return true; }
            case "capture.video": { var h = H(); await Task.Run(() => Back(h)); for (var i = 0; i < 20 && Win32.GetForegroundWindow() != h; i++) await Task.Delay(100); if (Win32.GetForegroundWindow() != h) throw new IOException("The game didn't come back to the front."); await Task.Delay(500); Chords((ushort)(F("last") ? 0x47 : 0x52)); return true; }
            case "captures": return await Task.Run(Captures.All);
            case "captures.small": { var f = S("file"); return await Task.Run(() => Captures.Small(f)); }
            case "captures.delete": { var f = S("file"); await Task.Run(() => FileService.Recycle([Captures.Find(f)])); return true; }
            case "captures.use": { var e = E(); await art.Use(e.Id, "hero", Captures.Find(S("file"))); return true; }
            case "timer": if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("minutes", out var mins)) SleepIn(mins.GetInt32()); return sleepAt;
            case "art.sharp": return await art.Sharp(E());
            case "remote": return await remote.Status();
            case "remote.set": { var before = (settings.RemotePlay, settings.RemoteName, settings.RemoteGames, settings.RemoteAlone); SetSettings(p); if (F("retry") || before != (settings.RemotePlay, settings.RemoteName, settings.RemoteGames, settings.RemoteAlone)) await Task.Run(remote.Restart); return await remote.Status(); }
            case "remote.pair": await remote.Pair(S("pin"), O("name")); return await remote.Status();
            case "remote.forget": await remote.Forget(S("id")); return await remote.Status();
            case "browser": await OpenBrowser(O("url") ?? settings.BrowserHome); return true;
            case "store.art":
            {
                if (!settings.ArtOnline) return null; var l = store.Catalog.Where(c => c.Icon != null || c.Shot != null).ToList();
                var see = ArtService.Local(l.Select(c => c.Icon ?? ""), clear: true); var icons = ArtService.Local(l.Select(c => c.Icon ?? "")); var shots = ArtService.Local(l.Select(c => c.Shot ?? "")); await Task.WhenAll(see, icons, shots);
                return l.Select((c, i) => (c.Id, Pics: new { icon = see.Result[i] ?? icons.Result[i], shot = shots.Result[i] })).ToDictionary(x => x.Id, x => x.Pics);
            }
            case "store.engines": { var used = lib.All.Where(e => e.Kind == Kind.Rom && !e.Hidden).Select(e => e.System).ToHashSet(); return store.Engines().Select(x => new { x.Item.Repo, x.Item.Name, x.Item.Needs, x.Systems, used = x.Systems.Count(used.Contains), installed = store.InstalledList.Any(i => i.Repo == x.Item.Repo) }).OrderByDescending(x => x.installed).ThenByDescending(x => x.used); }
            case "store.catalog": return new { items = store.Catalog, installed = store.InstalledList, jobs = store.Jobs };
            case "store.best": return store.Best(S("system"));
            case "store.search": return await store.Search(S("q"));
            case "shop.front": return await shops.Front();
            case "shop.search": return await shops.Search(S("q"));
            case "shop.details": return await shops.Details(S("id"));
            case "shop.pics": { var l = L("urls").Where(u => u.StartsWith("https://")).Take(200).ToList(); var got = await ArtService.Local(l); return l.Select((u, i) => (u, p: got[i])).Where(x => x.p != null).DistinctBy(x => x.u).ToDictionary(x => x.u, x => x.p); }
            case "shop.open": { if (shops.Open(S("id"), S("shop")) is { } web) await OpenBrowser(web); else Forward(S("shop"), S("shop") == "xbox" ? "WinStore.App" : null); return true; }
            case "store.shelf": return await store.Shelf(S("id"));
            case "store.details": return await store.Details(S("repo"));
            case "store.install": store.Install(S("repo"), O("asset")); return true;
            case "store.cancel": store.Cancel(S("repo")); return true;
            case "store.uninstall": store.Uninstall(S("repo")); return true;
            case "store.updates": return await store.Updates();

            case "files.places": return await Task.Run(FileService.Places);
            case "files.list": { var d = S("path"); return await Task.Run(() => FileService.List(d)); }
            case "files.copy": { var f = L("from"); var t = S("to"); await Task.Run(() => FileService.Copy(f, t)); return true; }
            case "files.move": { var f = L("from"); var t = S("to"); await Task.Run(() => FileService.Move(f, t)); return true; }
            case "files.recycle": { var f = L("paths"); await Task.Run(() => FileService.Recycle(f)); return true; }
            case "files.rename": return FileService.Rename(S("path"), S("name"));
            case "files.mkdir": return FileService.NewFolder(S("parent"), S("name"));
            case "files.open": Process.Start(new ProcessStartInfo(S("path")) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(S("path")) }); return true;
            case "files.addgame": { var f = Util.Norm(S("path")); return Shape(lib.Add(new Entry { Id = Util.Hash("exe:" + f), Name = Titles.FromFolder(Path.GetFileNameWithoutExtension(f)), Kind = O("kind") ?? Kind.Game, Source = "pc", Manual = true, InstallDir = Path.GetDirectoryName(f), Launch = new() { Target = f, Cwd = Path.GetDirectoryName(f) } })); }
            case var t when t.StartsWith("trophies") || t == "entry.trophies": return await Trophy(m, p);
            default: throw new IOException("Unknown call " + m);
        }
    }

    static object Copy(LibraryService.EmuChoice c) => new { c.Key, c.Name, c.Folder, c.Managed };
    static bool? Maybe(JsonElement v) => v.ValueKind == JsonValueKind.Null ? null : v.GetBoolean();

    static readonly HashSet<string> Known = [.. typeof(Settings).GetProperties().Select(x => char.ToLowerInvariant(x.Name[0]) + x.Name[1..])];
    void SetSettings(JsonElement p)
    {
        var merged = JsonSerializer.SerializeToNode(settings, Json.Opt)!.AsObject();
        foreach (var f in p.EnumerateObject()) if (Known.Contains(f.Name)) merged[f.Name] = JsonSerializer.SerializeToNode(f.Value);
        var next = merged.Deserialize<Settings>(Json.Opt)!;
        foreach (var pr in typeof(Settings).GetProperties()) if (pr.CanWrite) pr.SetValue(settings, pr.GetValue(next));
        settings.Save(); pads.SwapAB = settings.SwapAB; if (pads.SteamController != settings.SteamController) pads.SteamController = settings.SteamController;
        if (p.TryGetProperty("screen", out _)) Ui(shell.Cover); if (p.TryGetProperty("musicFolder", out _)) shell.Dispatcher.Invoke(() => shell.Music(settings.MusicFolder));
    }

    /// <summary>Automation hook for end-to-end tests: loopback only, and only when started with --test-port. Lines look like "a 80" or "stick 0.5 0 400".</summary>
    async Task TestPort()
    {
        var l = new TcpListener(IPAddress.Loopback, testPort + 1); l.Start();
        while (true)
        {
            using var c = await l.AcceptTcpClientAsync(); using var r = new StreamReader(c.GetStream());
            async Task<string?> Next() { try { return await r.ReadLineAsync(); } catch (IOException) { return null; } } // a client that was cut off mustn't end the port
            while (await Next() is { } line)
                try
                {
                    var t = line.Split(' '); var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (t[0] is "stick" or "scroll") { float x = float.Parse(t[1], inv), y = float.Parse(t[2], inv); var ms = int.Parse(t[3]); pads.Inject(t[0] == "stick" ? new(0, x, y, 0, 0, 0, 0) : new(0, 0, 0, x, y, 0, 0), ms); await Task.Delay(ms + 40); }
                    else { Btn b = 0; foreach (var n in t[0].Split('+')) b |= Enum.Parse<Btn>(n, true); var ms = t.Length > 1 ? int.Parse(t[1]) : 70; pads.Inject(new(b, 0, 0, 0, 0, 0, 0), ms); await Task.Delay(ms + 60); }
                }
                catch (Exception e) { Log.Warn("test port: " + e.Message); }
        }
    }

    public void Dispose() { try { Around.Run([settings.OnExit], new() { ["EVENT"] = "appStopped" }, false); } catch (Exception e) { Log.Error("exit script", e); } discord?.Dispose(); clients.Dispose(); loads.Dispose(); direct.Dispose(); xbox.Dispose(); unlocks.Dispose(); ftp.Dispose(); torrents.Dispose(); remote.Dispose(); RestoreDesktop(); art.Flush(); wm.Dispose(); pads.Dispose(); }
}
