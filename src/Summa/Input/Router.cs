using Summa.Core;
using Summa.Native;

namespace Summa.Input;

internal enum Mode { Ui, Mouse, Game }

/// <summary>
/// Decides where controller input goes: to the Summa UI, to the on-screen keyboard, to a synthetic mouse
/// (for windows that were never built for a pad), or nowhere (a game is reading the pad itself).
/// </summary>
internal sealed class Router
{
    public const Btn Dirs = Btn.Up | Btn.Down | Btn.Left | Btn.Right | Btn.SUp | Btn.SDown | Btn.SLeft | Btn.SRight;

    public Func<Mode> CurrentMode = () => Mode.Ui;
    public Func<bool> KeyboardOpen = () => false;
    /// <summary>The game itself is in front. Then nothing of ours opens but through the home button.</summary>
    public Func<bool> InGame = () => false;
    public Settings Settings = new();

    public event Action<string, bool>? UiButton;       // button, isRepeat
    public event Action<string, bool>? KeyboardButton;
    public event Action? Home;
    public event Action<Btn>? Chord;
    public event Action<bool>? MouseActive;
    /// <summary>The pointer only went away for the on-screen keyboard, so it comes back where it was.</summary>
    public bool SamePlace { get; private set; }
    public event Action? ToggleKeyboard;
    /// <summary>The right stick while the keyboard is open, as parts of the screen's height since the last time.</summary>
    public event Action<double, double>? KeyboardPush;
    public event Action<int, int>? CursorMoved;
    /// <summary>How far the right stick is pushed down, for scrolling Summa's own pages. Repeated while it's held.</summary>
    public event Action<double>? UiStick; double stickY, stickIn;
    public event Func<Btn, bool>? AppButton;           // lets the built-in browser take B/LB/RB

    Btn prev, swallow, held;
    Mode lastMode = Mode.Ui; bool lastKb, mouseShown;
    bool chordUsed, comboFired;
    double comboHeld, repeatIn, scrollIn, fx, fy, scrollY, scrollX;
    string? repeatDir;

    public void Tick(PadState s, double dt)
    {
        var now = s.Buttons;
        var mode = CurrentMode(); var kb = KeyboardOpen();
        if (mode != lastMode || kb != lastKb)
        {
            // A button held across a switch belongs to the old screen; ignore it until it's let go.
            swallow |= now & ~Btn.Guide; ReleaseMouse(); repeatDir = null;
            lastMode = mode; lastKb = kb;
        }
        swallow &= now;
        var live = now & ~swallow;
        var down = live & ~prev; var up = prev & ~live;
        prev = live;

        var showMouse = mode == Mode.Mouse && !kb;
        if (showMouse != mouseShown) { mouseShown = showMouse; if (!showMouse) SamePlace = mode == Mode.Mouse; MouseActive?.Invoke(showMouse); } else if (!showMouse && mode != Mode.Mouse) SamePlace = false;

        var y = mode == Mode.Ui && !kb ? s.RY : 0; stickIn -= dt;
        if (Math.Abs(y - stickY) > 0.04 || y == 0 && stickY != 0 || y != 0 && stickIn <= 0) { stickY = y; stickIn = 0.2; UiStick?.Invoke(y); }

        if (HandleGuide(live, down, up, dt)) return;

        if (kb) { if (s.RX != 0 || s.RY != 0) KeyboardPush?.Invoke(s.RX * Math.Abs(s.RX) * 1.1 * dt, -s.RY * Math.Abs(s.RY) * 1.1 * dt); Navigate(live, down, dt, KeyboardButton); }
        else if (mode == Mode.Ui) Navigate(live, down, dt, UiButton);
        else if (mode == Mode.Mouse) DriveMouse(s, live, down, up, dt);
    }

    bool HandleGuide(Btn live, Btn down, Btn up, double dt)
    {
        if (down.HasFlag(Btn.Guide)) { chordUsed = false; }
        if (live.HasFlag(Btn.Guide))
        {
            var other = down & ~Btn.Guide & ~Dirs;
            if (other != 0) { chordUsed = true; swallow |= other; prev &= ~other; Chord?.Invoke(other); }
            return true;
        }
        if (up.HasFlag(Btn.Guide)) { if (!chordUsed) Home?.Invoke(); return true; }

        // Pads without a usable home button (or when Steam claims it): hold View + Menu.
        const Btn combo = Btn.View | Btn.Menu;
        if (Settings.HoldMenuForHome && (live & combo) == combo)
        {
            comboHeld += dt;
            if (comboHeld > 0.6 && !comboFired) { comboFired = true; swallow |= combo; prev &= ~combo; Home?.Invoke(); }
            return true;
        }
        comboHeld = 0; comboFired = false;
        return false;
    }

    static string? Dir(Btn b) =>
        (b & (Btn.Up | Btn.SUp)) != 0 ? "up" : (b & (Btn.Down | Btn.SDown)) != 0 ? "down" : (b & (Btn.Left | Btn.SLeft)) != 0 ? "left" : (b & (Btn.Right | Btn.SRight)) != 0 ? "right" : null;

    static readonly (Btn, string)[] Names = [(Btn.A, "a"), (Btn.B, "b"), (Btn.X, "x"), (Btn.Y, "y"), (Btn.LB, "lb"), (Btn.RB, "rb"), (Btn.LT, "lt"), (Btn.RT, "rt"), (Btn.View, "view"), (Btn.Menu, "menu"), (Btn.L3, "l3"), (Btn.R3, "r3")];

    void Navigate(Btn live, Btn down, double dt, Action<string, bool>? emit)
    {
        var d = Dir(down & Dirs);
        if (d != null) { repeatDir = d; repeatIn = 0.36; emit?.Invoke(d, false); }
        else if (repeatDir != null)
        {
            if (Dir(live & Dirs) is not { } still) repeatDir = null;
            else if ((repeatIn -= dt) <= 0) { repeatDir = still; repeatIn = 0.085; emit?.Invoke(still, true); }
        }
        foreach (var (b, n) in Names) if (down.HasFlag(b)) emit?.Invoke(n, false);
    }

    void DriveMouse(PadState s, Btn live, Btn down, Btn up, double dt)
    {
        // Ease-in curve: fine control near the centre, a full screen sweep in about a second at the edge.
        var mag = Math.Min(1, Math.Sqrt(s.LX * s.LX + s.LY * s.LY));
        if (mag > 0)
        {
            Win32.GetCursorPos(out var p);
            var speed = 1900 * Settings.CursorSpeed * Math.Pow(mag, 1.8) * (s.LT > 0.5 ? 0.3 : 1) * dt;
            fx += s.LX / mag * speed; fy += s.LY / mag * speed;
            int dx = (int)fx, dy = (int)fy; fx -= dx; fy -= dy;
            if (dx != 0 || dy != 0)
            {
                Win32.SetCursorPos(p.X + dx, p.Y + dy);
                Win32.Mouse(1, 0, 0, 0); // an actual move event, so hover states update
            }
        }
        if (Win32.GetCursorPos(out var c)) CursorMoved?.Invoke(c.X, c.Y);

        scrollY -= s.RY * Math.Abs(s.RY) * 2600 * dt; scrollX += s.RX * Math.Abs(s.RX) * 2600 * dt;
        if (Math.Abs(scrollY) >= 30) { Win32.Mouse(0x800, (int)scrollY); scrollY = 0; }
        if (Math.Abs(scrollX) >= 30) { Win32.Mouse(0x1000, (int)scrollX); scrollX = 0; }

        void Click(Btn b, uint dn, uint upf) { if (down.HasFlag(b)) { Win32.Mouse(dn); held |= b; } if (up.HasFlag(b) && held.HasFlag(b)) { Win32.Mouse(upf); held &= ~b; } }
        Click(Btn.A, 2, 4); Click(Btn.X, 8, 16); Click(Btn.R3, 0x20, 0x40);

        if (down.HasFlag(Btn.Y) && !InGame()) ToggleKeyboard?.Invoke();
        foreach (var (b, vk) in new (Btn, ushort)[] { (Btn.Up, 0x26), (Btn.Down, 0x28), (Btn.Left, 0x25), (Btn.Right, 0x27), (Btn.Menu, 0x0D) })
            if (down.HasFlag(b)) Win32.Tap(vk);
        foreach (var b in new[] { Btn.B, Btn.LB, Btn.RB, Btn.View })
            if (down.HasFlag(b) && AppButton?.Invoke(b) != true)
                switch (b)
                {
                    case Btn.B: Win32.Tap(0x1B); break;
                    case Btn.LB: Win32.Tap(0x10, 0x09); break;
                    case Btn.RB: Win32.Tap(0x09); break;
                }
    }

    void ReleaseMouse()
    {
        if (held.HasFlag(Btn.A)) Win32.Mouse(4);
        if (held.HasFlag(Btn.X)) Win32.Mouse(16);
        if (held.HasFlag(Btn.R3)) Win32.Mouse(0x40);
        held = 0;
    }
}
