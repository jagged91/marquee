using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Summa.Core;
using Summa.Input;
using Summa.Library;
using Summa.Native;

namespace Summa.Shell;

internal sealed class Session
{
    public string Id { get; } = Guid.NewGuid().ToString("n")[..8];
    public required Entry Entry { get; init; }
    public DateTime Started { get; } = DateTime.Now;
    public uint RootPid { get; set; }
    public HashSet<uint> Pids { get; } = [];
    public List<string> Dirs { get; } = [];
    public string? ExePath { get; set; }
    /// <summary>A program name the player gave, for games that hide behind something else.</summary>
    public string? Named { get; set; }
    public bool HdrOn { get; set; }
    /// <summary>The player has said to end it, so it isn't brought to the front any more.</summary>
    public volatile bool Quitting;
    /// <summary>It was up, and now it has no window left. It may still be saving.</summary>
    public bool Closing { get; set; } public DateTime Bare { get; set; }
    public bool ClientWasOpen { get; set; }
    public Dictionary<string, string>? Facts { get; set; }
    public bool Shown { get; set; }
    /// <summary>The player has had it in front, so it's past its loading and can be told to stand still.</summary>
    public bool WasFront { get; set; }
    /// <summary>The store's own windows have been put away.</summary>
    public bool Tidied { get; set; }
    /// <summary>Set when the game runs in an emulator Summa configured, so the game menu can control it.</summary>
    public string? Backend { get; set; }
    /// <summary>Where that emulator writes down what happens, when it was asked to.</summary>
    public string? LogDir { get; set; }
    /// <summary>RetroAchievements' strict mode: no loading of saves.</summary>
    public bool Hardcore { get; set; }
    /// <summary>Lines in the player's own emulator config were changed for this game and have to go back.</summary>
    public bool PadSetup { get; set; }
    public bool ViaSteam { get; set; }
    /// <summary>The game shows its own Discord status.</summary>
    public bool OwnDiscord { get; set; }
    /// <summary>Set when Summa lined up the controllers, so a change in them matters while it runs.</summary>
    public bool HasPads { get; set; }
    /// <summary>How many players it has a place for from the start, so a controller that's switched on later joins in.</summary>
    public int Seats { get; set; }
    public int Variant { get; set; } = -1;
    public bool Seen { get; set; }
    public DateTime LastAlive { get; set; } = DateTime.Now;
    public bool IsGame => Kind.Playable(Entry.EffectiveKind);
}

internal sealed class Win
{
    public nint Hwnd; /* App is the program inside, for the frame Windows puts around some store apps */ public uint Pid, App; public string Title = "", Exe = "";
    public Session? Session; public bool Preexisting, Arranged, Changed; public nint Style; public Win32.WINDOWPLACEMENT Placement;
    public Mode? Override; public DateTime FirstSeen = DateTime.Now, /* since when it has been visible */ Up = DateTime.Now, SeenAt = DateTime.Now, LastActive, ArrangedAt; public string? Shot, Icon; public int Looks; public bool WarnedElevated;
    /// <summary>Should cover the screen. Checked again a few times, because some programs put their old size back once they finish loading.</summary>
    public bool Fill; public int Checks; public DateTime FilledAt;
    /// <summary>Maximized, it keeps to the space Windows leaves free for the taskbar whatever it's told, so it covers the screen without being maximized.</summary>
    public bool Plain;
}

/// <summary>
/// Keeps exactly one thing on screen. Tracks every real app window, stretches new ones over the whole display,
/// remembers how they looked so the desktop can be put back, and works out which windows belong to which game.
/// </summary>
internal sealed class WindowManager : IDisposable
{
    readonly object gate = new();
    readonly Dictionary<nint, Win> wins = [];
    readonly List<Session> sessions = [];
    readonly HashSet<nint> ownWindows = [];
    readonly Settings settings;
    readonly Timer timer;
    readonly uint me = (uint)Environment.ProcessId;
    int busy, beat, looking; string lastSig = "";
    nint modeFor; Mode modeCache; long modeAt;

    public nint Home { get; set; }
    /// <summary>False while the player is on the regular desktop; Summa then only listens for the home button.</summary>
    public bool Active { get => active; set { active = value; if (!value) Held.Release(); Taskbar.Show(!value); Win32.Animate(!value); } }
    bool active;
    public Func<string, Entry?> FindGameByExe = _ => null;
    public event Action? Changed;
    public event Action<Session>? SessionEnded;
    /// <summary>The game is in front.</summary>
    public event Action<Session>? SessionWindow;
    /// <summary>The game has a window, whether or not it took focus. Raised once.</summary>
    public event Action<Session>? SessionShown;
    /// <summary>A game's last window went away, or one came back.</summary>
    public event Action<Session, bool>? SessionClosing;
    public event Action? NothingLeft;
    /// <summary>Summa itself came to the front or left it, whoever caused that.</summary>
    public event Action<bool>? FrontChanged; bool front = true, homeSeen;
    public event Action<Win>? ElevatedWindow;

    public WindowManager(Settings s) { settings = s; timer = new(_ => Beat(), null, Timeout.Infinite, Timeout.Infinite); }

    /// <summary>Steam was already full screen when Summa started, so it probably starts that way.</summary>
    public bool BigPictureAtStart { get; private set; }
    public void Start()
    {
        Held.ReleaseSaved(); ClearShots(); RestoreSaved();
        foreach (var h in AppWindows()) wins[h] = Make(h, true); BigPictureAtStart = List().Any(IsBigPicture);
        _ = Task.Run(SnapshotMissing);
        Active = true; timer.Change(0, 250);
    }
    public void RegisterOwn(nint h) { lock (gate) ownWindows.Add(h); }

    // ---------- enumeration ----------
    static readonly HashSet<string> SkipClass = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "CEF-OSC-WIDGET", "ForegroundStaging", "TaskManagerWindow_", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "MSCTFIME UI", "tooltips_class32", "Ghost"];
    static readonly HashSet<string> SkipExe = new(StringComparer.OrdinalIgnoreCase) { "TextInputHost.exe", "ShellExperienceHost.exe", "SearchHost.exe", "StartMenuExperienceHost.exe", "LockApp.exe", "gameoverlayui.exe", "gameoverlayui64.exe", "NVIDIA Overlay.exe", "NVIDIA Share.exe", "RTSS.exe" };

    List<nint> AppWindows()
    {
        var list = new List<nint>();
        Win32.EnumWindows((h, _) => { if (IsAppWindow(h)) list.Add(h); return true; }, 0);
        return list;
    }
    bool IsAppWindow(nint h)
    {
        if (h == Home || !Win32.IsWindowVisible(h)) return false;
        if (Win32.Pid(h) == me) { lock (gate) return ownWindows.Contains(h); }
        var ex = (long)Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE);
        if ((ex & (Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE)) != 0 && (ex & Win32.WS_EX_APPWINDOW) == 0) return false;
        // One that belongs to another window comes along with it. When that other one can't be seen, this is all there is to work with, as with a question before a game's first start.
        if (Win32.GetWindow(h, 4) is not 0 and var owner && (ex & Win32.WS_EX_APPWINDOW) == 0 && Win32.IsWindowVisible(owner) && !Win32.Cloaked(owner) && Win32.GetWindowRect(owner, out var of) && of.W >= 60 && of.H >= 40) return false;
        if (Win32.Cloaked(h) || SkipClass.Contains(Win32.ClassName(h))) return false;
        if (!Win32.IsIconic(h) && Win32.GetWindowRect(h, out var r) && (r.W < 60 || r.H < 40)) return false;
        return Win32.Title(h).Length > 0;
    }
    /// <summary>The text window some ports open next to the game. It stays behind, unless it turns out to be all there is.</summary>
    bool Side(Win w) => w.Session is { IsGame: true, Quitting: false } s && Win32.ClassName(w.Hwnd) == "ConsoleWindowClass" && (DateTime.Now - w.FirstSeen < TimeSpan.FromSeconds(8) || Main(s) != null);
    Win? Main(Session s) { lock (gate) return wins.Values.FirstOrDefault(x => x.Session == s && Win32.IsWindowVisible(x.Hwnd) && Win32.ClassName(x.Hwnd) != "ConsoleWindowClass"); }
    Win Fresh(nint h) { if (curtain) Win32.Still(h, true); return Make(h, !Active); }
    static Win Make(nint h, bool pre)
    {
        var pid = Win32.Pid(h); var app = Win32.AppPid(h, pid);
        return new Win { Hwnd = h, Pid = pid, App = app, Title = Win32.Title(h), Exe = Win32.ProcessPath(app) ?? "", Preexisting = pre };
    }

    // ---------- heartbeat ----------
    void Beat()
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        try
        {
            if (beat++ % 3 == 0) TrackSessions();
            var now = AppWindows().Where(h => !SkipExe.Contains(Path.GetFileName(ExeOf(h)))).ToList();
            var fg = Win32.GetForegroundWindow();
            List<Win> arrange = [];
            lock (gate)
            {
                foreach (var h in now)
                {
                    if (!wins.TryGetValue(h, out var w)) { w = wins[h] = Fresh(h); }
                    w.Title = Win32.Title(h); if (DateTime.Now - w.SeenAt > TimeSpan.FromSeconds(1.5)) w.Up = DateTime.Now; w.SeenAt = DateTime.Now;
                    if (w.App == w.Pid && Win32.AppPid(h, w.Pid) is var inside && inside != w.App) { w.App = inside; w.Exe = Win32.ProcessPath(inside) ?? w.Exe; }
                    if (w.Session is null && sessions.FirstOrDefault(s => s.Pids.Contains(w.App)) is { } owner) w.Session = owner;
                    if (h == fg) { w.LastActive = DateTime.Now; if (w.Session is { } on) on.WasFront = true; }
                    if (Active && !w.Arranged && !Side(w) && w.Session is not { Quitting: true } && (!w.Preexisting || h == fg && homeSeen) && DateTime.Now - w.FirstSeen > TimeSpan.FromMilliseconds(w.Session is { IsGame: false } ? 150 : OnItsOwn(w) ? 3000 : 500) && !Win32.IsHungAppWindow(h)) { w.Arranged = true; w.ArrangedAt = DateTime.Now; arrange.Add(w); }
                }
                var alive = now.ToHashSet();
                foreach (var h in wins.Keys.Where(h => !alive.Contains(h) && !Win32.IsWindow(h)).ToList()) wins.Remove(h);
                // Hidden (tray-minimised) windows drop off the switcher but keep their saved layout.
            }
            homeSeen |= fg == Home; if (fg != 0 && (fg == Home || curtain) != front) { front = !front; FrontChanged?.Invoke(front); }
            foreach (var w in arrange) Arrange(w);
            if (Active && Find(fg) is { } text && Side(text)) { if (Main(text.Session!) is { Arranged: true } game) Win32.ForceForeground(game.Hwnd); else if (curtain) Win32.ForceForeground(Home); }
            if (Active && Find(fg) is { Fill: true, Checks: < 4 } f && DateTime.Now - f.FilledAt > TimeSpan.FromSeconds(1)) { f.Checks++; f.FilledAt = DateTime.Now; if (!Covers(fg)) { f.Plain |= Win32.IsZoomed(fg); Fill(f); } }
            if (beat % 12 == 0 && List().Any(w => w.Shot is null && w.Looks < 5) && Interlocked.Exchange(ref looking, 1) == 0) _ = Task.Run(() => { try { SnapshotMissing(); } finally { looking = 0; } });
            // The game is on screen but Summa still has the keyboard, as when a warning in front of it closes. The controller belongs to the game.
            covered = Active && fg == Home && sessions.Count > 0 && Win32.Middle(Win32.MonitorRect(Home)) is var seen && seen != Home && Find(seen) is { Session: { IsGame: true, Quitting: false }, Arranged: true } hides ? hides.Hwnd : 0;
            if (covered != 0) Win32.ForceForeground(covered);
            FollowLaunch(); if (curtain && Win32.Middle(Win32.MonitorRect(Home)) != Home) { OnTop(-2); OnTop(-1); } Tidy(); HoldBack(fg);
            foreach (var s in Sessions.ToList()) if (!s.Shown && List().Any(w => w.Session == s && w.Arranged)) { s.Shown = true; SessionShown?.Invoke(s); }
            Emptied(); if (Active && fg != Home && Find(fg)?.Session is { Quitting: true } && now.Contains(fg)) Win32.ForceForeground(Home);
            if (Active) Taskbar.Show(false); // Explorer brings it back after a restart or a notification
            // With Summa in front nothing is missing. Counting on from before would take the blank moment of the next switch for an empty screen.
            if (fg == Home) { strandedSince = DateTime.MaxValue; blankHandled = false; } else if (Active) CheckForeground(fg);
            var sig = string.Join('|', List().Select(w => $"{w.Hwnd}{w.Title}{w.Session?.Id}{w.Shot}{w.Icon}{w.Override}"));
            if (sig != lastSig) { lastSig = sig; Changed?.Invoke(); }
        }
        catch (Exception e) { Log.Error("window manager", e); }
        finally { if ((curtain ? 100 : 250) is var p && p != period) try { timer.Change(p, period = p); } catch (ObjectDisposedException) { } busy = 0; }
    }
    int period = 250;
    void Emptied()
    {
        foreach (var s in Sessions.Where(s => s.IsGame && s.Shown))
        {
            bool up; lock (gate) up = wins.Values.Any(w => w.Session == s && Win32.IsWindow(w.Hwnd)); if (up) s.Bare = default; else if (s.Bare == default) s.Bare = DateTime.Now;
            var closing = !up && DateTime.Now - s.Bare > TimeSpan.FromMilliseconds(400); if (closing != s.Closing && (closing || up)) { s.Closing = closing; SessionClosing?.Invoke(s, closing); }
        }
    }

    /// <summary>Summa's own emulators are told to fill the screen and do that themselves a moment after they open. Two at it at once leaves the window a bit too small.</summary>
    static bool OnItsOwn(Win w) => w.Session is { Backend: not null } s && !Covers(w.Hwnd) && !Asks(w.Hwnd, s);
    string ExeOf(nint h) { lock (gate) if (wins.TryGetValue(h, out var w)) return w.Exe; return Win32.ProcessPath(Win32.Pid(h)) ?? ""; }

    /// <summary>
    /// A launched game often shows its window long before it can take focus. Keep offering it the screen until it has it,
    /// so nobody is left looking at a launch screen with the game running behind it.
    /// </summary>
    Session? awaiting;
    nint asking, elsewhere; DateTime askingSince, elsewhereSince; Session? toldFor; readonly System.Collections.Concurrent.ConcurrentDictionary<nint, int> brought = new();
    public event Action<Session>? LauncherWaiting;
    /// <summary>What's still starting and has no window of its own yet.</summary>
    public Session? Coming => awaiting is { Quitting: false } s && !List().Any(w => w.Session == s && !Win32.IsIconic(w.Hwnd)) ? s : null;
    /// <summary>The player went back to the launch screen, so the launcher isn't brought forward again by itself.</summary>
    public void LeaveLauncher() { if (awaiting is { } s) foreach (var w in StoreWindows(s)) brought[w.Hwnd] = 4; }
    public void StopWaiting() => awaiting = null; public bool Waiting(Session s) => awaiting == s;
    /// <summary>The store app's windows that matter for this game: its own store's, and any other that came up since (a Steam game can want Ubisoft Connect).</summary>
    List<Win> StoreWindows(Session s) => [.. List().Where(w => w.Session != s && !Win32.IsIconic(w.Hwnd) && !IsBigPicture(w) && Around.StoreOf(w.Exe) is { } store && (store == s.Entry.Source || s.ViaSteam && store == "steam" || w.Up >= s.Started))];
    /// <summary>
    /// While something starts, the launch screen stays above everything, until the new window fills the display. Nobody has to watch it
    /// being stretched. It lifts early for anything that wants an answer.
    /// </summary>
    volatile bool curtain; DateTime coversSince, curtainAt; public bool Curtained => curtain;
    void Curtain(bool on)
    {
        if (on == curtain || Home == 0) return; curtain = on; coversSince = default; var fg = Win32.GetForegroundWindow(); if (on) curtainAt = DateTime.Now; else Log.Info($"launch screen lifted after {(DateTime.Now - curtainAt).TotalSeconds:0.0} s for '{Win32.Title(fg)}' ({Win32.ClassName(fg)})");
        // Let go behind the window in front, or it would cover it after all.
        var under = !on && fg != 0 && fg != Home && ((long)Win32.GetWindowLongPtr(fg, Win32.GWL_EXSTYLE) & 8) == 0 ? fg : on ? -1 : -2;
        OnTop(under);
    }
    void OnTop(nint under) => Win32.SetWindowPos(Home, under, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNC);
    /// <summary>It fills the display and had a moment to draw. A window that's meant to stay small, or won't grow, doesn't keep anyone waiting for long.</summary>
    bool Ready(Win w)
    {
        if (!curtain || DateTime.Now - w.Up > TimeSpan.FromSeconds(5)) return true; if (!w.Arranged) return false;
        if (!(w.Session is { IsGame: true } g ? g.Entry.Borderless ?? settings.BorderlessGames : settings.FullscreenApps)) return DateTime.Now - w.ArrangedAt > TimeSpan.FromMilliseconds(400);
        if (!Covers(w.Hwnd)) { coversSince = default; return false; } if (coversSince == default) coversSince = DateTime.Now; return DateTime.Now - coversSince > TimeSpan.FromMilliseconds(450);
    }
    void FollowLaunch()
    {
        if (awaiting is { Quitting: true }) awaiting = null; if (awaiting is not { } s || !Active) { Curtain(false); return; }
        var theirs = StoreWindows(s); if (!s.Seen && theirs.Count > 0 && DateTime.Now - s.Started < TimeSpan.FromMinutes(30)) s.LastAlive = DateTime.Now; // signing in or updating takes as long as it takes
        if (DateTime.Now - (s.LastAlive > s.Started && !s.Seen ? s.LastAlive : s.Started) > TimeSpan.FromSeconds(90) && theirs.Count == 0 || !Sessions.Contains(s)) { awaiting = null; Curtain(false); return; }
        var mine = List().Where(w => w.Session == s && !Win32.IsIconic(w.Hwnd)).ToList(); var fg = Win32.GetForegroundWindow();
        if (mine.FirstOrDefault(w => w.Hwnd == fg) is { } up)
        {
            if (Asks(fg, s) && DateTime.Now - s.Started < TimeSpan.FromMinutes(10)) { if (up.Arranged && DateTime.Now - up.ArrangedAt > TimeSpan.FromMilliseconds(400)) Curtain(false); return; } // a warning or a launcher first; the game itself is still to come
            if (!Ready(up)) return; awaiting = null; Curtain(false); SessionWindow?.Invoke(s); return;
        }
        if (fg != Home) { if (elsewhere != fg) { elsewhere = fg; elsewhereSince = DateTime.Now; } else if (DateTime.Now - elsewhereSince > TimeSpan.FromSeconds(theirs.Any(w => w.Hwnd == fg) ? 3.5 : 1.5)) Curtain(false); /* Steam says "Launching..." for a moment before every game */ } else { elsewhere = 0; if (mine.Count == 0) Curtain(true); }
        if ((fg == Home || theirs.Any(w => w.Hwnd == fg)) && mine.FirstOrDefault(w => w.Arranged && !Win32.IsHungAppWindow(w.Hwnd)) is { } next) { Win32.ForceForeground(next.Hwnd); return; }
        if (mine.Count > 0) return;

        // No game yet. Its launcher may want something (a sign-in, an update, a cloud save conflict) from behind our launch screen.
        if (theirs.Any(w => w.Hwnd == fg)) { if (asking != fg) { asking = fg; askingSince = DateTime.Now; } else if (DateTime.Now - askingSince > TimeSpan.FromSeconds(3.5)) { Point(fg); Tell(s); } }
        else if (fg != Home && fg != 0 && Find(fg) is { } other) { if (asking != fg) { asking = fg; askingSince = DateTime.Now; } else if (DateTime.Now - askingSince > TimeSpan.FromSeconds(2) && other.Up >= s.Started) Tell(s); }
        else if (fg == Home)
        {
            // One that came up for this game is shown right away. One that was open all along only when the game takes its time.
            var next2 = theirs.Where(w => brought.GetValueOrDefault(w.Hwnd) < 4 && !Win32.IsHungAppWindow(w.Hwnd) && DateTime.Now - (w.Up >= s.Started ? w.Up : s.Started) > TimeSpan.FromSeconds(w.Up >= s.Started ? 1.2 : 12)).OrderByDescending(w => w.Up >= s.Started).ThenByDescending(w => w.Up >= s.Started ? w.Up.Ticks : -Area(w)).FirstOrDefault();
            if (next2 is null) return; brought[next2.Hwnd] = brought.GetValueOrDefault(next2.Hwnd) + 1; Point(next2.Hwnd); Curtain(false); Log.Info($"showing the launcher: '{next2.Title}'"); Activate(next2.Hwnd);
        }
    }
    // A question is usually in a small window of its own, not the launcher's main one.
    static long Area(Win w) => Win32.GetWindowRect(w.Hwnd, out var r) ? (long)r.W * r.H : long.MaxValue;
    /// <summary>Launchers are worked with the pointer, unless the player chose otherwise for this one.</summary>
    void Point(nint h) { if (Find(h) is { Override: null } w && !settings.Pointer.ContainsKey(Path.GetFileName(w.Exe).ToLowerInvariant())) { w.Override = Mode.Mouse; modeFor = 0; } }
    void Tell(Session s) { if (toldFor == s) return; toldFor = s; Log.Info($"the launcher wants something first, pointer {(ModeNow() == Mode.Mouse ? "on" : "off")}"); LauncherWaiting?.Invoke(s); }

    /// <summary>The game is up: its launcher's windows go away. The launcher itself keeps running, games need it.</summary>
    void Tidy()
    {
        foreach (var s in Sessions.Where(s => !s.Tidied && s.IsGame && s.Shown))
        {
            // Not for a small window the game shows first, which can still lead back to the launcher.
            if (!List().Any(w => w.Session == s && w.Arranged && DateTime.Now - w.Up > TimeSpan.FromSeconds(5) && Win32.ClassName(w.Hwnd) != "#32770" && Win32.GetWindowRect(w.Hwnd, out var r) && Win32.MonitorRect(w.Hwnd) is var m && (long)r.W * r.H >= (long)m.W * m.H * 45 / 100)) continue;
            s.Tidied = true; var through = s.Entry.Launch.Type is "uri" || s.ViaSteam; var l = StoreWindows(s).Where(w => through || w.Up >= s.Started).ToList(); if (l.Count == 0) continue; Log.Info($"putting away {l.Count} launcher windows"); foreach (var w in l) Win32.PostMessage(w.Hwnd, Win32.WM_CLOSE, 0, 0);
            _ = Task.Run(async () => { await Task.Delay(3000); foreach (var w in l) if (Win32.IsWindow(w.Hwnd) && Win32.IsWindowVisible(w.Hwnd) && !Win32.IsIconic(w.Hwnd) && Win32.GetForegroundWindow() != w.Hwnd) Win32.ShowWindowAsync(w.Hwnd, Win32.SW_MINIMIZE); });
        }
    }

    /// <summary>The window with the keyboard can't be seen: it's hidden, or Summa is in front of it. Programs that close or go to the tray leave one behind, and the controller would keep working something nobody sees.</summary>
    bool Lost(nint fg)
    {
        if (awaiting != null || fg == 0 || Win32.Pid(fg) == me || Find(fg)?.Session != null || Win32.ClassName(fg) is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        var m = Win32.MonitorRect(Home); if (Win32.Middle(m) != Home) return false; if (!Win32.IsWindowVisible(fg) || Win32.IsIconic(fg) || Win32.Cloaked(fg)) return true;
        return Win32.GetWindowRect(fg, out var r) && r.L + r.W / 2 is var x && r.T + r.H / 2 is var y && x >= m.L && x < m.R && y >= m.T && y < m.B && Win32.Middle(r) == Home;
    }
    nint lost, lostTo; int lostTries; DateTime lostSince;
    DateTime strandedSince = DateTime.MaxValue;
    bool blankHandled; // no front window at all, as on the lock screen: go home once, not over and over
    void CheckForeground(nint fg)
    {
        if (!Lost(fg)) { lost = 0; if (fg != lostTo) lostTries = 0; } else if (fg == lostTo && lostTries >= 3) { } /* Windows' own prompts don't let go */ else if (lost != fg) { lost = fg; lostSince = DateTime.Now; } else if (DateTime.Now - lostSince > TimeSpan.FromSeconds(0.8)) { lost = 0; lostTries = fg == lostTo ? lostTries + 1 : 1; lostTo = fg; Log.Info($"the keyboard was with '{Win32.Title(fg)}' ({Win32.ClassName(fg)}), out of sight"); Win32.ForceForeground(Home); return; }
        Win? w; lock (gate) wins.TryGetValue(fg, out w);
        if (w is { WarnedElevated: false } && Win32.IsElevated(w.Pid) && !Environment.IsPrivilegedProcess) { w.WarnedElevated = true; ElevatedWindow?.Invoke(w); }
        // The last app closed and Windows handed focus to the bare desktop: nobody wants to be there on a TV.
        var cls = fg == 0 ? "" : Win32.ClassName(fg);
        var desktop = fg == 0 || cls is "Progman" or "WorkerW" or "Shell_TrayWnd";
        if (!desktop) { strandedSince = DateTime.MaxValue; blankHandled = false; return; }
        if (strandedSince == DateTime.MaxValue) strandedSince = DateTime.Now;
        else if (DateTime.Now - strandedSince > TimeSpan.FromSeconds(1.5) && awaiting != null && fg != 0) { strandedSince = DateTime.MaxValue; Win32.ForceForeground(Home); } // the store's window closed and the game is still coming
        else if (DateTime.Now - strandedSince > TimeSpan.FromSeconds(1.5)) { strandedSince = DateTime.MaxValue; if (fg != 0 || !blankHandled) NothingLeft?.Invoke(); blankHandled = fg == 0; }
    }

    // ---------- layout ----------
    void Arrange(Win w)
    {
        if (!Win32.IsWindow(w.Hwnd) || Win32.IsIconic(w.Hwnd)) return;
        if (w.Pid == me) { if (Win32.GetForegroundWindow() != w.Hwnd) Win32.ForceForeground(w.Hwnd); return; }
        var game = w.Session?.IsGame ?? FindGameByExe(w.Exe) is not null;
        var style = (long)Win32.GetWindowLongPtr(w.Hwnd, Win32.GWL_STYLE);
        var mon = Win32.MonitorRect(Home != 0 ? Home : w.Hwnd);
        Win32.GetWindowRect(w.Hwnd, out var r);
        var dialog = Win32.ClassName(w.Hwnd) == "#32770" || game && Asks(w.Hwnd, w.Session) || SteamAsks(w, r, mon);
        var resizable = (style & (Win32.WS_THICKFRAME | Win32.WS_MAXIMIZEBOX)) != 0;
        Win32.Still(w.Hwnd, true);
        if (!w.Changed)
        {
            w.Style = (nint)style; w.Placement = new() { Length = System.Runtime.InteropServices.Marshal.SizeOf<Win32.WINDOWPLACEMENT>() };
            Win32.GetWindowPlacement(w.Hwnd, ref w.Placement);
        }
        if (r.L <= mon.L && r.T <= mon.T && r.R >= mon.R && r.B >= mon.B) { }                       // already covers the screen
        else if (game && !dialog && (w.Session?.Entry.Borderless ?? settings.BorderlessGames) && (style & Win32.WS_CAPTION) == Win32.WS_CAPTION && r.W >= 600 && r.H >= 380)
        {
            w.Changed = true;
            Win32.SetWindowLongPtr(w.Hwnd, Win32.GWL_STYLE, (nint)(style & ~(Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_MAXIMIZEBOX | Win32.WS_MINIMIZEBOX | Win32.WS_SYSMENU)));
            Win32.SetWindowPos(w.Hwnd, 0, mon.L, mon.T, mon.W, mon.H, Win32.SWP_FRAMECHANGED | Win32.SWP_NOZORDER | Win32.SWP_ASYNC);
        }
        else if (resizable && !dialog && (game ? w.Session?.Entry.Borderless ?? settings.BorderlessGames : settings.FullscreenApps))
        {
            w.Changed = w.Fill = true; w.Checks = 0; w.FilledAt = DateTime.Now; Fill(w);
        }
        else if (!resizable || dialog)
            Win32.SetWindowPos(w.Hwnd, 0, mon.L + (mon.W - r.W) / 2, mon.T + (mon.H - r.H) / 2, 0, 0, Win32.SWP_NOZORDER | Win32.SWP_NOSIZE | Win32.SWP_ASYNC);
        if (w.Changed) SaveLayout();
        Log.Info($"arranged '{w.Title}' game={game} resizable={resizable} dialog={dialog}");
        Win32.ForceForeground(w.Hwnd);
    }

    /// <summary>Steam's questions, like whether to install, are ordinary windows that can be resized. Stretched over a TV they're a button at each end.</summary>
    static bool SteamAsks(Win w, Win32.RECT r, Win32.RECT m) => Path.GetFileName(w.Exe).Equals("steamwebhelper.exe", StringComparison.OrdinalIgnoreCase) && w.Title != "Steam" && !IsBigPicture(w) && (long)r.W * r.H < (long)m.W * m.H * 4 / 10;
    static bool Covers(nint h) { var m = Win32.MonitorRect(h); return Win32.GetWindowRect(h, out var r) && r.L <= m.L + 1 && r.T <= m.T + 1 && r.R >= m.R - 1 && r.B >= m.B - 1; }
    /// <summary>Maximizes a window, then grows it over the strip Windows keeps free for the taskbar.</summary>
    void Fill(Win w)
    {
        var h = w.Hwnd; var mon = Win32.MonitorRect(Home != 0 ? Home : h);
        if (Win32.MonitorFromWindow(h, 2) != Win32.MonitorFromWindow(Home != 0 ? Home : h, 2)) { if (Win32.IsZoomed(h)) { Win32.ShowWindowAsync(h, Win32.SW_RESTORE); Thread.Sleep(120); } Win32.SetWindowPos(h, 0, mon.L + 40, mon.T + 40, 0, 0, Win32.SWP_NOZORDER | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE); }
        if (!w.Plain && ((long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) & Win32.WS_MAXIMIZEBOX) != 0)
        {
            if (!Win32.IsZoomed(h)) { Win32.ShowWindowAsync(h, Win32.SW_MAXIMIZE); for (var i = 0; i < 20 && !Win32.IsZoomed(h); i++) Thread.Sleep(25); }
            if (Win32.IsZoomed(h))
            {
                var work = Win32.WorkRect(h); if (Covers(h) || !Win32.GetWindowRect(h, out var z)) return;
                int l = z.L - (work.L - mon.L), t = z.T - (work.T - mon.T);
                // Windows won't let a maximized window grow over that strip, so for a moment it isn't one.
                var style = (long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE);
                Win32.SetWindowLongPtr(h, Win32.GWL_STYLE, (nint)(style & ~Win32.WS_MAXIMIZE));
                Win32.SetWindowPos(h, 0, l, t, z.R + (mon.R - work.R) - l, z.B + (mon.B - work.B) - t, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNC);
                for (var i = 0; i < 20 && !Covers(h); i++) Thread.Sleep(15);
                Win32.SetWindowLongPtr(h, Win32.GWL_STYLE, (nint)((long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) | Win32.WS_MAXIMIZE));
                // Some programs, Spotify for one, go straight back to the taskbar's edge.
                for (var i = 0; i < 6 && Covers(h); i++) Thread.Sleep(15); if (Covers(h)) return; w.Plain = true; Log.Info($"'{w.Title}' won't cover the screen maximized");
            }
        }
        if (Win32.IsZoomed(h)) { Win32.ShowWindowAsync(h, Win32.SW_RESTORE); for (var i = 0; i < 20 && Win32.IsZoomed(h); i++) Thread.Sleep(20); }
        // It can be resized but not maximized. It carries an invisible border; push that off screen so no desktop shows around the edge.
        Win32.GetWindowRect(h, out var r); int dl = 0, dr = 0, db = 0;
        if (Win32.DwmGetWindowRect(h, 9, out var v, 16) == 0 && v.W > 0) { dl = Math.Clamp(v.L - r.L, 0, 20); dr = Math.Clamp(r.R - v.R, 0, 20); db = Math.Clamp(r.B - v.B, 0, 20); }
        Win32.SetWindowPos(h, 0, mon.L - dl, mon.T, mon.W + dl + dr, mon.H + db, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNC);
        for (var i = 0; i < 20 && !Covers(h); i++) Thread.Sleep(15);
        // The last resort doesn't ask the program whether that size suits it.
        if (!Covers(h)) Win32.SetWindowPos(h, 0, mon.L - dl, mon.T, mon.W + dl + dr, mon.H + db, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNC | Win32.SWP_NOSENDCHANGING);
    }

    /// <summary>Puts every window we touched back to its original frame and position.</summary>
    public void RestoreAll()
    {
        List<Win> touched; lock (gate) touched = [.. wins.Values.Where(w => w.Changed)];
        foreach (var w in touched)
        {
            PutBack(w.Hwnd, w.Pid, w.Style, w.Placement);
            w.Changed = w.Arranged = w.Fill = false; w.Preexisting = true;
        }
        // Some programs, like GOG GALAXY, answer by going back to a size of their own. The second time they leave it.
        if (touched.Count > 0) Thread.Sleep(250);
        foreach (var w in touched.Where(w => w.Placement.ShowCmd == 1 && Win32.IsWindow(w.Hwnd) && Win32.Pid(w.Hwnd) == w.Pid))
        {
            var p = new Win32.WINDOWPLACEMENT { Length = w.Placement.Length }; if (Win32.GetWindowPlacement(w.Hwnd, ref p) && !p.Normal.Equals(w.Placement.Normal)) Win32.SetWindowPlacement(w.Hwnd, ref w.Placement);
        }
        foreach (var w in List()) Win32.Still(w.Hwnd, false);
        SaveLayout();
    }
    static void PutBack(nint h, uint pid, nint style, Win32.WINDOWPLACEMENT p)
    {
        if (!Win32.IsWindow(h) || Win32.Pid(h) != pid) return;
        if (((Win32.GetWindowLongPtr(h, Win32.GWL_STYLE) ^ style) & (nint)(Win32.WS_CAPTION | Win32.WS_THICKFRAME)) != 0) Win32.SetWindowLongPtr(h, Win32.GWL_STYLE, style);
        Win32.SetWindowPlacement(h, ref p); Win32.Still(h, false);
        Win32.SetWindowPos(h, 0, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED | Win32.SWP_ASYNC);
    }

    sealed record Saved(long Hwnd, uint Pid, long Style, byte[] Placement);
    static string LayoutPath => Path.Combine(Paths.Data, "layout.json");
    /// <summary>Kept on disk while windows are rearranged, so the guard process can undo it after a crash.</summary>
    void SaveLayout()
    {
        List<Saved> l; lock (gate) l = [.. wins.Values.Where(w => w.Changed).Select(w => new Saved(w.Hwnd, w.Pid, w.Style, System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Win32.WINDOWPLACEMENT>(in w.Placement)).ToArray()))];
        try { if (l.Count == 0) File.Delete(LayoutPath); else Json.Save(LayoutPath, l); } catch (IOException e) { Log.Warn("layout: " + e.Message); }
    }
    public static void RestoreSaved()
    {
        if (!File.Exists(LayoutPath)) return;
        foreach (var s in Json.Load<List<Saved>>(LayoutPath) ?? []) PutBack((nint)s.Hwnd, s.Pid, (nint)s.Style, System.Runtime.InteropServices.MemoryMarshal.Read<Win32.WINDOWPLACEMENT>(s.Placement));
        File.Delete(LayoutPath);
    }

    // ---------- switching ----------
    public List<Win> List()
    {
        lock (gate) return [.. wins.Values.Where(w => Win32.IsWindowVisible(w.Hwnd) && !SkipExe.Contains(Path.GetFileName(w.Exe)) && !Side(w)).OrderByDescending(w => w.LastActive).ThenBy(w => w.FirstSeen)];
    }
    public Win? Find(nint h) { lock (gate) return wins.GetValueOrDefault(h); }

    public bool Activate(nint h)
    {
        if (Find(h) is not { } w || !Win32.IsWindow(h)) return false;
        Held.Release(); w.Arranged = true; w.LastActive = DateTime.Now; w.Checks = 0;
        if (Win32.IsIconic(h)) { Win32.Still(h, true); Win32.ShowWindowAsync(h, Win32.SW_RESTORE); Thread.Sleep(120); }
        Arrange(w);
        return Win32.GetForegroundWindow() == h;
    }
    public void Cycle(int dir)
    {
        var l = List().OrderBy(w => w.FirstSeen).ThenBy(w => w.Hwnd).ToList(); if (l.Count == 0) return;
        var i = l.FindIndex(w => w.Hwnd == Win32.GetForegroundWindow());
        Activate(l[i < 0 ? 0 : (i + dir + l.Count) % l.Count].Hwnd);
    }
    public void Close(nint h) { if (Find(h)?.Session is { } s) s.WasFront = false; Held.Release(); Win32.PostMessage(h, Win32.WM_CLOSE, 0, 0); }

    /// <summary>How long a game gets to close by itself, which is also when many of them save.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(8), Latecomer = TimeSpan.FromSeconds(45);
    /// <summary>
    /// Ends a game. It's asked first, the way the X on a window does. Some games ignore that, or ask "are you sure?" somewhere nobody
    /// sees, so after a while its programs are ended. One that was still starting is stopped as soon as it turns up.
    /// </summary>
    /// <returns>Whether it's gone.</returns>
    public async Task<bool> Quit(Session s)
    {
        if (s.Quitting) return true; s.Quitting = true; s.WasFront = false; Held.Release(); if (awaiting == s) awaiting = null; var began = DateTime.Now; var tries = 0; var seen = s.Seen; var patience = s.Shown ? Patience : TimeSpan.FromSeconds(2); // nothing to save yet when it never came up
        if (!s.Shown) foreach (var w in StoreWindows(s).Where(w => w.Up >= s.Started)) Win32.PostMessage(w.Hwnd, Win32.WM_CLOSE, 0, 0); // its launcher's questions have no point any more
        var asked = new HashSet<nint>();
        while (Sessions.Contains(s))
        {
            TrackSessions(); List<uint> pids; List<nint> open; lock (gate) { pids = [.. s.Pids]; open = [.. wins.Values.Where(w => w.Session == s && Win32.IsWindowVisible(w.Hwnd)).Select(w => w.Hwnd)]; }
            if (pids.Count == 0) { if (s.Seen && DateTime.Now - s.LastAlive > TimeSpan.FromSeconds(1) || !s.Seen && DateTime.Now - began > Latecomer) break; }
            else
            {
                if (!seen) { seen = true; began = DateTime.Now; }
                foreach (var h in open) if (asked.Add(h)) Win32.PostMessage(h, Win32.WM_CLOSE, 0, 0);
                if (DateTime.Now - began > patience + TimeSpan.FromSeconds(tries * 2)) { if (tries++ == 4) { Log.Warn($"couldn't end {s.Entry.Name}"); s.Quitting = false; return false; } Log.Info($"{s.Entry.Name} didn't close when asked, ending {pids.Count} processes"); End(pids); }
            }
            await Task.Delay(300);
        }
        TrackSessions(); return true;
    }
    /// <summary>A store's own app can have been started by the game. It stays.</summary>
    static void End(IEnumerable<uint> pids)
    {
        foreach (var id in pids) try { using var p = Process.GetProcessById((int)id); if (Around.StoreOf(p.ProcessName + ".exe") is null) p.Kill(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { if (e is not ArgumentException) Log.Warn($"ending {id}: {e.Message}"); }
    }

    /// <summary>Games from the Microsoft Store hear the controller wherever it's used, so they stop while Summa is in front. Any other window in front may be one they need, such as a sign-in.</summary>
    public void HoldBack(nint fg)
    {
        if (!Active || !settings.HoldStoreGames || fg != Home && !Pages(fg)) { if (fg != 0) Held.Release(); return; }
        foreach (var s in Sessions.Where(s => s.IsGame && s.WasFront && s != awaiting && FromStore(s))) { uint[] l; lock (gate) l = [.. s.Pids]; Held.Take(l); }
    }
    bool FromStore(Session s) => s.Entry.Source is "xbox" or "msstore" || s.Entry.Launch.Type == "aumid" || List().Any(w => w.Session == s && (w.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || w.Exe.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase)));
    public void Kill(nint h)
    {
        if (Find(h) is not { } w || w.Pid == me) return;
        Held.Release(); var pids = w.Session is { IsGame: true } s ? s.Pids.Append(w.App).Distinct().ToList() : [w.App];
        foreach (var p in pids) try { Process.GetProcessById((int)p).Kill(); } catch (Exception e) { Log.Warn($"kill {p}: {e.Message}"); }
    }

    /// <summary>Grabs what's on screen for the switcher card. Call just before covering it.</summary>
    /// <returns>With full, also a picture of the whole screen at its own size, or nothing if Windows only gave black.</returns>
    public string? Snapshot(bool whole = false)
    {
        var h = Win32.GetForegroundWindow();
        if (h == Home || Find(h) is not { } w || !Win32.GetWindowRect(h, out var r)) return null;
        try
        {
            var m = Win32.MonitorRect(h);
            int l = Math.Max(r.L, m.L), t = Math.Max(r.T, m.T), ww = Math.Min(r.R, m.R) - l, hh = Math.Min(r.B, m.B) - t;
            if (ww < 50 || hh < 50) return null;
            using var full = new Bitmap(ww, hh);
            using (var g = Graphics.FromImage(full))
                try { g.CopyFromScreen(l, t, 0, 0, full.Size); } catch (System.ComponentModel.Win32Exception) { var dc = g.GetHdc(); Win32.PrintWindow(h, dc, 2); g.ReleaseHdc(dc); ww = m.W; hh = m.H; }
            if (Blank(full)) return null; SaveShot(w, full); if (!whole) return null;
            var name = $"behind-{DateTime.Now.Ticks:x}.jpg"; foreach (var old in Directory.GetFiles(Shots, "behind-*.jpg")) try { File.Delete(old); } catch (IOException) { }
            using var all = ww == m.W && hh == m.H ? null : new Bitmap(m.W, m.H); if (all != null) using (var g = Graphics.FromImage(all)) g.CopyFromScreen(m.L, m.T, 0, 0, all.Size);
            using var q = new EncoderParameters(1); q.Param[0] = new(System.Drawing.Imaging.Encoder.Quality, 88L); (all ?? full).Save(Path.Combine(Shots, name), ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), q); return "shots/" + name;
        }
        catch (Exception e) { Log.Warn("snapshot: " + e.Message); return null; }
    }
    static bool Blank(Bitmap b) => !Enumerable.Range(1, 60).Any(i => b.GetPixel(b.Width * (i % 8 + 1) / 10, b.Height * (i / 8 + 1) / 10) is { R: > 12 } or { G: > 12 } or { B: > 12 });
    static string Shots => Path.Combine(Paths.Art, "shots");
    static void SaveShot(Win w, Bitmap full)
    {
        using var small = new Bitmap(full, new Size(720, Math.Max(1, 720 * full.Height / full.Width)));
        Directory.CreateDirectory(Shots);
        var name = $"{w.Hwnd:x}-{DateTime.Now.Ticks:x}.jpg";
        small.Save(Path.Combine(Shots, name), ImageFormat.Jpeg);
        if (w.Shot is { } old) try { File.Delete(Path.Combine(Shots, old)); } catch { }
        w.Shot = name;
    }
    /// <summary>Pictures of your windows never outlive the session.</summary>
    static void ClearShots() { try { if (Directory.Exists(Shots)) Directory.Delete(Shots, true); } catch (Exception e) { Log.Warn("shots: " + e.Message); } }

    /// <summary>Asks windows that were open before Summa to draw themselves, so the switcher has pictures from the start.</summary>
    void SnapshotMissing()
    {
        foreach (var w in List().Where(w => w.Icon is null && w.Shot is null && w.Exe.Length > 0))
            try { using var i = System.Drawing.Icon.ExtractIcon(w.Exe, 0, 128); if (i is null) { w.Icon = null; continue; } using var b = i.ToBitmap(); Directory.CreateDirectory(Shots); var name = $"icon-{Util.Hash(w.Exe)}.png"; if (!File.Exists(Path.Combine(Shots, name))) b.Save(Path.Combine(Shots, name), ImageFormat.Png); w.Icon = name; } catch (Exception e) { Log.Warn("window icon: " + e.Message); w.Icon = null; }
        foreach (var w in List().Where(w => w.Shot is null && w.Looks++ < 5 && !Held.Is(w.App) && !Win32.IsIconic(w.Hwnd) && !Win32.IsHungAppWindow(w.Hwnd)).Take(12))
            try
            {
                if (!Win32.GetWindowRect(w.Hwnd, out var r) || r.W < 200 || r.H < 150) continue;
                using var full = new Bitmap(r.W, r.H); bool ok;
                using (var g = Graphics.FromImage(full)) { var dc = g.GetHdc(); ok = Win32.PrintWindow(w.Hwnd, dc, 2); g.ReleaseHdc(dc); }
                // Some windows hand back solid black; the icon tile looks better than that.
                // A program that leaves scaling to Windows draws itself small; only that part of the picture counts.
                if (ok && Win32.GetDpiForWindow(w.Hwnd) is > 0 and var own && Win32.GetDpiForWindow(Home) is var ours && own < ours) { using var part = full.Clone(new Rectangle(0, 0, (int)(r.W * own / ours), (int)(r.H * own / ours)), full.PixelFormat); SaveShot(w, part); continue; }
                if (ok && !Blank(full)) SaveShot(w, full);
            }
            catch (Exception e) { Log.Warn("snapshot: " + e.Message); }
    }

    // ---------- input mode ----------
    /// <summary>Our own apps in their own windows: the controller works them like the home.</summary>
    public Func<nint, bool> Pages = _ => false;
    public Mode ModeNow()
    {
        var fg = Win32.GetForegroundWindow();
        if (curtain) return Mode.Ui; if (fg == Home) return covered != 0 ? Mode.Game : Mode.Ui;
        if (fg == 0) return modeFor == 0 ? Playing ? Mode.Game : Mode.Ui : modeCache; // nobody has focus for a moment while windows change hands
        if (Pages(fg)) return Mode.Ui;
        if (!Active) return Mode.Game; // on the desktop: hands off
        if (fg == modeFor && Environment.TickCount64 - modeAt < 300) return modeCache;
        modeFor = fg; modeAt = Environment.TickCount64;
        return modeCache = Decide(fg);
    }
    /// <summary>Programs that read the controller themselves, so a pointer would only be in the way.</summary>
    static readonly HashSet<string> PadApps = new(StringComparer.OrdinalIgnoreCase) { "kodi.exe", "Plex HTPC.exe", "Playnite.FullscreenApp.exe", "BigBox.exe", "EmulationStation.exe", "ES-DE.exe", "retrobat.exe", "pegasus-fe.exe", "Moonlight.exe", "chiaki.exe", "chiaki-ng.exe", "GeForceNOW.exe", "retroarch.exe", "VacuumTube.exe" };
    public static bool IsBigPicture(Win w) => Path.GetFileName(w.Exe).StartsWith("steam", StringComparison.OrdinalIgnoreCase) && w.Title.Contains("Big Picture");
    public Mode ModeFor(nint h) => Decide(h);
    nint covered;
    bool Playing { get { lock (gate) return sessions.Any(s => s.IsGame && s.Shown); } }
    /// <summary>The game itself is in front, not a question or a launcher before it. Only the home button does anything of ours then.</summary>
    public bool InGame() { if (curtain) return false; var fg = Win32.GetForegroundWindow(); return SessionAt(fg) is { IsGame: true } s && !Asks(fg, s) && !Small(fg); }
    /// <summary>A game is starting or running, and what's in front is something else that came with it: its launcher, a sign-in, a warning.</summary>
    public bool Beside() { var fg = Win32.GetForegroundWindow(); return fg != Home && Active && (awaiting != null || SessionAt(fg)?.IsGame == true) && !InGame(); }
    Session? SessionAt(nint h) { if (Find(h)?.Session is { } s) return s; var pid = Win32.Pid(h); lock (gate) return sessions.FirstOrDefault(s => s.Pids.Contains(pid)); }
    static bool Small(nint h) { if (!Win32.GetWindowRect(h, out var r)) return false; var m = Win32.MonitorRect(h); return (long)r.W * r.H < (long)m.W * m.H * 45 / 100; }
    /// <summary>Made with something programs are built from, not games. Emulators are too, so it says nothing about theirs.</summary>
    static readonly string[] Toolkits = ["HwndWrapper[", "Qt", "wxWindow", "ThunderRT6", "TForm", "TMainForm", "TkTopLevel"];
    static readonly System.Text.RegularExpressions.Regex Words = new(@"\b(launcher|launching|set-?up|updat(e|er|ing)|config(uration)?|settings|options|warning|error|sign[ -]?in|log[ -]?in|install(er|ing)?|crash|notice)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>
    /// Is this a window to point at rather than play in? A dialog, a window that belongs to another one, or a launcher in a window of its own.
    /// Anything that fills the screen is taken for the game.
    /// </summary>
    static bool Asks(nint h, Session? s)
    {
        var cls = Win32.ClassName(h); if (cls == "#32770") return true;
        if (!Win32.GetWindowRect(h, out var r)) return false; var m = Win32.MonitorRect(h); if ((long)r.W * r.H >= (long)m.W * m.H * 88 / 100) return false;
        long style = (long)Win32.GetWindowLongPtr(h, Win32.GWL_STYLE), ex = (long)Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE);
        if (Win32.GetWindow(h, 4) is var owner && owner != 0 && Win32.IsWindowVisible(owner) || (ex & Win32.WS_EX_DLGMODALFRAME) != 0) return true;
        var captioned = (style & Win32.WS_CAPTION) == Win32.WS_CAPTION; if (captioned && Words.IsMatch(Win32.Title(h))) return true;
        return s?.Entry.Kind != Kind.Rom && Toolkits.Any(t => cls.StartsWith(t, StringComparison.Ordinal));
    }
    Mode Decide(nint fg)
    {
        var w = Find(fg);
        if (w?.Override is { } o) return o;
        if (w is null && (SkipClass.Contains(Win32.ClassName(fg)) || SkipExe.Contains(Path.GetFileName(ExeOf(fg))))) return modeCache; // a notification or an overlay in passing
        var entry = w?.Session?.Entry ?? (w is null ? null : FindGameByExe(w.Exe));
        if (entry is null) { var pid = Win32.Pid(fg); lock (gate) entry = sessions.FirstOrDefault(s => s.Pids.Contains(pid))?.Entry; }
        if (entry?.Input == "mouse") return Mode.Mouse;
        if (Small(fg) || Asks(fg, w?.Session ?? SessionAt(fg))) return Mode.Mouse; // config dialogs and pre-launch windows of games still need pointing at
        if (w != null)
        {
            var exe = Path.GetFileName(w.Exe); if (settings.Pointer.TryGetValue(exe.ToLowerInvariant(), out var chose)) return chose ? Mode.Mouse : Mode.Game;
            if (PadApps.Contains(exe) || IsBigPicture(w)) return Mode.Game;
        }
        if (entry is null) return Mode.Mouse;
        return entry.Input == "pad" || Kind.Playable(entry.EffectiveKind) ? Mode.Game : Mode.Mouse;
    }
    /// <summary>Whether a choice made in this window is about the game, or only about the question it asks.</summary>
    public bool IsItself(nint h) => !Small(h) && !Asks(h, SessionAt(h));
    public Win? SetMouse(nint h, bool on) { if (Find(h) is not { } w) return null; w.Override = on ? Mode.Mouse : Mode.Game; modeFor = 0; return w; }

    // ---------- sessions ----------
    public void Track(Session s)
    {
        // Started again before it had come up, or while it was being called off: that's one game, not two. An emulator with its own program is told apart by that.
        lock (gate) foreach (var old in sessions.Where(o => o.Entry.Id == s.Entry.Id && (o.Quitting && !o.Seen || o.RootPid == 0 && !o.Shown)).ToList()) { sessions.Remove(old); s.HdrOn |= old.HdrOn; s.ClientWasOpen &= old.ClientWasOpen; }
        lock (gate) sessions.Add(s); awaiting = s; if (Active && Win32.GetForegroundWindow() == Home) { Curtain(true); timer.Change(0, period = 100); } TrackSessions();
    }
    public List<Session> Sessions { get { lock (gate) return [.. sessions]; } }
    static readonly string[] Helpers = ["crash", "gameoverlayui", "steamwebhelper", "easyanticheat", "beservice", "epicwebhelper", "reporter"];

    void TrackSessions()
    {
        List<Session> live; lock (gate) live = [.. sessions]; if (live.Count == 0) return;
        var procs = ProcessTable.Snapshot(); var ended = new List<Session>();
        foreach (var s in live)
        {
            var found = new HashSet<uint>();
            foreach (var p in procs)
            {
                if (s.IsGame && p.Pid != s.RootPid && Around.StoreOf(p.Name == "Launcher.exe" ? ProcessTable.PathOf(p) ?? "" : p.Name) != null) continue; // a store's own app isn't the game, even when it was started from there
                if (Helpers.Any(h => p.Name.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;
                if (p.Pid == s.RootPid && s.RootPid != 0) { found.Add(p.Pid); continue; }
                if (live.Any(o => o != s && o.RootPid == p.Pid)) continue; // the same emulator, running another game
                if (s.Named != null && Path.GetFileNameWithoutExtension(p.Name).Equals(s.Named, StringComparison.OrdinalIgnoreCase)) { found.Add(p.Pid); continue; }
                if (s.Dirs.Count == 0 && s.ExePath is null) continue;
                if (ProcessTable.PathOf(p) is { } path && (s.Dirs.Any(d => Util.Under(path, d)) || (s.ExePath != null && path.Equals(s.ExePath, StringComparison.OrdinalIgnoreCase)))) found.Add(p.Pid);
            }
            for (var grew = found.Count > 0; grew;) { grew = false; foreach (var p in procs) if (p.Parent != 0 && found.Contains(p.Parent) && found.Add(p.Pid)) grew = true; }
            found.Remove(me);
            lock (gate) { s.Pids.Clear(); s.Pids.UnionWith(found); }
            if (found.Count > 0) { s.Seen = true; s.LastAlive = DateTime.Now; }
            var quiet = DateTime.Now - s.LastAlive;
            if (s.Seen ? quiet > TimeSpan.FromSeconds(s.Quitting ? 0.9 : 4) : quiet > (s.Quitting ? Latecomer : TimeSpan.FromSeconds(120))) ended.Add(s);
        }
        foreach (var s in ended) { lock (gate) if (!sessions.Remove(s)) continue; SessionEnded?.Invoke(s); }
    }

    public void Dispose() { timer.Dispose(); Held.Release(); Taskbar.Show(true); Win32.Animate(true); ClearShots(); }
}
