using System.Diagnostics;
using System.Runtime.InteropServices;
using Universal.Core;
using SDL;
using static SDL.SDL3;

namespace Universal.Input;

[Flags]
internal enum Btn
{
    None = 0, A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, LT = 64, RT = 128, View = 256, Menu = 512, Guide = 1024,
    L3 = 2048, R3 = 4096, Up = 8192, Down = 16384, Left = 32768, Right = 65536,
    SUp = 1 << 17, SDown = 1 << 18, SLeft = 1 << 19, SRight = 1 << 20,
}

/// <summary>Everything pressed right now, merged over all connected pads so whichever one you pick up works.</summary>
internal readonly record struct PadState(Btn Buttons, float LX, float LY, float RX, float RY, float LT, float RT);

/// <summary>Key identifies the controller across reconnects, Path the connection it has right now. The list they come in is the player order.</summary>
internal sealed record PadInfo(string Key, string Path, string Name, string Family, int Battery, bool Wireless, bool Valve = false);

/// <summary>
/// A worn button or a weak connection lets go for a few milliseconds in the middle of a press, and one controller can be there twice when Steam
/// passes it on. A press counts at once, letting go only once it lasts, so either way it stays one press.
/// </summary>
internal sealed class Steady
{
    readonly double[] up = new double[32]; Btn on; public Action<Btn, double>? Bounced;
    public Btn Next(Btn raw, double seconds)
    {
        for (var i = 0; i < 32; i++)
        {
            var b = (Btn)(1 << i); if ((raw & b) != 0) { if (up[i] > 0) Bounced?.Invoke(b, seconds - up[i]); up[i] = 0; on |= b; continue; }
            if ((on & b) == 0) continue; if (up[i] <= 0) up[i] = Math.Max(seconds, 1e-9); else if (seconds - up[i] >= (b == Btn.Guide ? 0.06 : 0.028)) { on &= ~b; up[i] = 0; }
        }
        return on;
    }
    /// <summary>The way a stick points. It has to come back further than it went out, and a small change of angle doesn't turn one way into another.</summary>
    public static Btn Stick(Btn was, float x, float y)
    {
        const Btn all = Btn.SUp | Btn.SDown | Btn.SLeft | Btn.SRight; was &= all; float ax = Math.Abs(x), ay = Math.Abs(y);
        var along = (was & (Btn.SUp | Btn.SDown)) != 0 ? ay : ax; var held = was != 0 && along > 0.4f && (was == Btn.SUp ? y < 0 : was == Btn.SDown ? y > 0 : was == Btn.SLeft ? x < 0 : x > 0);
        if (held && Math.Max(ax, ay) < along + 0.2f) return was; if (Math.Max(ax, ay) < 0.55f) return 0;
        return ay > ax ? y < 0 ? Btn.SUp : Btn.SDown : x < 0 ? Btn.SLeft : Btn.SRight;
    }
}

/// <summary>Polls every controller through SDL3 on its own thread, including while other windows have focus.</summary>
internal sealed unsafe class Controllers : IDisposable
{
    sealed class Pad { public nint G; public string Key = "", Path = ""; public Btn Mute; public bool WasA; }
    readonly Dictionary<SDL_JoystickID, Pad> pads = [];
    volatile bool reorder; volatile List<string>? asking; string? last;
    volatile bool stop; Btn stick; bool ltDown, rtDown; double toldBounce = -60;
    readonly Steady steady = new();
    Thread? thread;
    PadState injected;
    long injectUntil;

    public event Action<PadState, double>? Tick;
    public event Action? DevicesChanged;
    public bool SwapAB { get; set; }
    /// <summary>Every controller Universal has met, player 1 first. One that's switched off keeps its place.</summary>
    public List<string> Order { get; set { field = value; reorder = true; } } = [];
    public event Action<List<string>>? OrderChanged;
    /// <summary>Pressing A on each controller in turn sets the order. Raised with the keys so far, and whether that was the last one.</summary>
    public event Action<List<string>, bool>? Asked;
    /// <summary>The controller that was used most recently.</summary>
    public string? LastUsed => last;
    /// <summary>
    /// Read Valve's controllers ourselves. Steam only shows them as gamepads to games it started, so without this a
    /// Steam Controller does nothing here while Steam is open. Both can read it at once. SDL applies changes live.
    /// </summary>
    public bool SteamController { get; set { field = value; SDL_SetHint("SDL_JOYSTICK_HIDAPI_STEAM", value ? "1" : "0"); } } = true;
    public IReadOnlyList<PadInfo> Connected { get; private set; } = [];

    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);

    public void Start()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "controllers", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    void Run()
    {
        timeBeginPeriod(1);
        foreach (var (k, v) in Emulation.PadSetup.Pins) SDL_SetHint(k, v);
        SteamController = SteamController;
        SDL_SetHint("SDL_NO_SIGNAL_HANDLERS", "1");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD)) { Log.Error("SDL_Init: " + SDL_GetError()); return; }
        Log.Info($"SDL {SDL_GetVersion()} ready, steam controller direct={SteamController}");
        if (UseVirtualPad) AttachVirtualPad();
        var clock = Stopwatch.StartNew(); steady.Bounced = (b, s) => { if (s < 0.012 || clock.Elapsed.TotalSeconds - toldBounce < 10) return; toldBounce = clock.Elapsed.TotalSeconds; Log.Info($"controller: {b} let go for {s * 1000:0} ms and came back, counted as one press"); };
        double last = 0, nextInfo = 0;
        while (!stop)
        {
            try
            {
                if (virtualPad != 0) DriveVirtualPad();
                SDL_Event e;
                while (SDL_PollEvent(&e))
                {
                    if (e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_ADDED) Add(e.gdevice.which);
                    else if (e.Type == SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED) Remove(e.gdevice.which);
                }
                var now = clock.Elapsed.TotalSeconds;
                if (reorder) { reorder = false; Refresh(); }
                if (now > nextInfo) { nextInfo = now + 30; Refresh(); }
                var s = Read(); Tick?.Invoke(s with { Buttons = steady.Next(s.Buttons, now) }, Math.Min(now - last, 0.05));
                last = now;
            }
            catch (Exception ex) { Log.Error("controller loop", ex); Thread.Sleep(200); }
            Thread.Sleep(pads.Count == 0 && Environment.TickCount64 > injectUntil ? 40 : 7);
        }
        SDL_Quit();
    }

    void Add(SDL_JoystickID id)
    {
        if (pads.ContainsKey(id)) return;
        if (Paths.Testing && !SDL_IsJoystickVirtual(id)) return; // someone may be playing with it while tests run
        var g = SDL_OpenGamepad(id);
        if (g == null) { Log.Warn("open gamepad: " + SDL_GetError()); return; }
        var path = SDL_GetGamepadPath(g) ?? $"pad-{(uint)id}"; var serial = SDL_GetGamepadSerial(g); if (serial is null || serial.Trim('0', ' ', ':', '-').Length < 4) serial = null;
        var key = serial ?? path; if (pads.Values.Any(p => p.Key == key)) key = path;
        pads[id] = new Pad { G = (nint)g, Key = key, Path = path };
        if (!Order.Contains(key))
        {
            List<string> next = [.. Order, key]; // a new one goes last, so nobody who is already playing moves
            while (next.Count > 24 && next.FindIndex(k => pads.Values.All(p => p.Key != k)) is >= 0 and var gone) next.RemoveAt(gone);
            Order = next; OrderChanged?.Invoke(next);
        }
        Log.Info($"controller connected: {SDL_GetGamepadName(g)} ({SDL_GetGamepadType(g)})");
        Refresh(); DevicesChanged?.Invoke();
    }

    void Remove(SDL_JoystickID id)
    {
        if (!pads.Remove(id, out var g)) return;
        SDL_CloseGamepad((SDL_Gamepad*)g.G);
        Log.Info("controller disconnected");
        Refresh(); DevicesChanged?.Invoke();
    }

    void Refresh()
    {
        var before = Connected;
        var order = Order;
        Connected = [.. pads.Values.OrderBy(p => order.IndexOf(p.Key) is >= 0 and var i ? i : 99).Select((p, player) =>
        {
            var g = (SDL_Gamepad*)p.G; if (SDL_GetGamepadPlayerIndex(g) != player) SDL_SetGamepadPlayerIndex(g, player); // lights the player number where there is one
            int pct = -1;
            var st = SDL_GetGamepadPowerInfo(g, &pct);
            var family = SDL_GetGamepadType(g).ToString() switch
            {
                var t when t.Contains("PS") => "playstation",
                var t when t.Contains("NINTENDO") || t.Contains("JOYCON") || t.Contains("GAMECUBE") => "nintendo",
                _ => "xbox",
            };
            return new PadInfo(p.Key, p.Path, SDL_GetGamepadName(g) ?? "Controller", family, pct, st == SDL_PowerState.SDL_POWERSTATE_ON_BATTERY, SDL_GetGamepadVendor(g) == 0x28DE);
        })];
        if (!before.SequenceEqual(Connected)) DevicesChanged?.Invoke();
    }

    PadState Read()
    {
        Btn b = 0; float lx = 0, ly = 0, rx = 0, ry = 0, lt = 0, rt = 0;
        static float Big(float a, float c) => Math.Abs(c) > Math.Abs(a) ? c : a;
        foreach (var p in pads.Values)
        {
            var g = (SDL_Gamepad*)p.G; Btn mine = 0;
            void On(SDL_GamepadButton s, Btn m) { if (SDL_GetGamepadButton(g, s)) mine |= m; }
            float Ax(SDL_GamepadAxis a) { var v = SDL_GetGamepadAxis(g, a) / 32767f; return Math.Abs(v) < 0.16f ? 0 : Math.Clamp((v - Math.Sign(v) * 0.16f) / 0.84f, -1, 1); }
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, SwapAB ? Btn.B : Btn.A);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, SwapAB ? Btn.A : Btn.B);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, SwapAB ? Btn.Y : Btn.X);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, SwapAB ? Btn.X : Btn.Y);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Btn.LB);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, Btn.RB);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, Btn.View);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, Btn.Menu);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, Btn.Guide);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, Btn.L3);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, Btn.R3);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, Btn.Up);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, Btn.Down);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, Btn.Left);
            On(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Btn.Right);
            if (mine != 0) last = p.Key;
            if (asking is { } seen) Ask(p, mine, seen);
            p.WasA = mine.HasFlag(Btn.A); p.Mute &= mine; b |= mine & ~p.Mute;
            lx = Big(lx, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX)); ly = Big(ly, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY));
            rx = Big(rx, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX)); ry = Big(ry, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY));
            lt = Big(lt, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)); rt = Big(rt, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));
        }
        if (ltDown = lt > (ltDown ? 0.3 : 0.5)) b |= Btn.LT;
        if (rtDown = rt > (rtDown ? 0.3 : 0.5)) b |= Btn.RT;
        b |= stick = Steady.Stick(stick, lx, ly);
        return new(b, lx, ly, rx, ry, lt, rt);
    }

    // ---------- who is who ----------
    public void Ask(bool on)
    {
        if (on) { asking = []; return; }
        if (asking is { Count: > 0 } some) Place(some); // stopped early: those who pressed go first, in that order
        asking = null;
    }
    void Ask(Pad p, Btn now, List<string> seen)
    {
        p.Mute |= Btn.A; // here A means "me", not "select"
        if (!now.HasFlag(Btn.A) || p.WasA || seen.Contains(p.Key)) return;
        seen.Add(p.Key); SDL_RumbleGamepad((SDL_Gamepad*)p.G, 0x5000, 0x7000, 180); var done = seen.Count == pads.Count;
        if (done) { Place(seen); asking = null; }
        Asked?.Invoke([.. seen], done);
    }
    void Place(List<string> first) { Order = [.. first, .. Order.Except(first)]; OrderChanged?.Invoke(Order); }
    /// <summary>Swaps a controller into a player's seat, counting only the ones that are connected.</summary>
    public void Seat(string key, int player)
    {
        var on = Connected.Select(c => c.Key).ToList(); if (!on.Remove(key)) return;
        on.Insert(Math.Clamp(player, 0, on.Count), key); Place(on);
    }

    // ---------- test pad ----------
    /// <summary>Under --test-port, SDL gets a virtual gamepad, so tests go through the same connect, mapping and polling code as a real one.</summary>
    public bool UseVirtualPad { get; init; }
    nint virtualPad;
    void AttachVirtualPad()
    {
        SDL_VirtualJoystickDesc d = default; d.version = (uint)sizeof(SDL_VirtualJoystickDesc); d.type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD;
        d.naxes = (ushort)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_COUNT; d.nbuttons = (ushort)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT;
        var id = SDL_AttachVirtualJoystick(&d); virtualPad = (nint)SDL_OpenJoystick(id);
        if (virtualPad == 0) Log.Error("virtual pad: " + SDL_GetError());
    }
    void DriveVirtualPad()
    {
        var j = (SDL_Joystick*)virtualPad; var s = Environment.TickCount64 < injectUntil ? injected : default;
        void Set(SDL_GamepadButton b, Btn m) => SDL_SetJoystickVirtualButton(j, (int)b, (s.Buttons & m) != 0);
        void Axis(SDL_GamepadAxis a, float v) => SDL_SetJoystickVirtualAxis(j, (int)a, (short)(Math.Clamp(v, -1, 1) * 32767));
        Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, Btn.A); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, Btn.B); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, Btn.X); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, Btn.Y);
        Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, Btn.LB); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, Btn.RB); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, Btn.View); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, Btn.Menu); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, Btn.Guide);
        Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, Btn.L3); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, Btn.R3);
        Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, Btn.Up); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, Btn.Down); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, Btn.Left); Set(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, Btn.Right);
        Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX, s.LX); Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY, s.LY); Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX, s.RX); Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY, s.RY);
        // Triggers rest at the bottom of their range.
        Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER, (s.Buttons & Btn.LT) != 0 ? 1 : -1); Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, (s.Buttons & Btn.RT) != 0 ? 1 : -1);
    }
    public void Inject(PadState s, int ms) { injected = s; injectUntil = Environment.TickCount64 + ms; }

    /// <summary>One controller, or whichever was used last.</summary>
    public void Rumble(ushort low, ushort high, uint ms, string? key = null) { key ??= last; foreach (var p in pads.Values.ToArray()) if (p.Key == key) SDL_RumbleGamepad((SDL_Gamepad*)p.G, low, high, ms); }

    public void Dispose() { stop = true; thread?.Join(1000); }
}
