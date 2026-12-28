using System.Diagnostics;
using System.Runtime.InteropServices;
using Marquee.Core;
using SDL;
using static SDL.SDL3;

namespace Marquee.Input;

[Flags]
internal enum Btn
{
    None = 0, A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, LT = 64, RT = 128, View = 256, Menu = 512, Guide = 1024,
    L3 = 2048, R3 = 4096, Up = 8192, Down = 16384, Left = 32768, Right = 65536,
    SUp = 1 << 17, SDown = 1 << 18, SLeft = 1 << 19, SRight = 1 << 20,
}

/// <summary>Everything pressed right now, merged over all connected pads so whichever one you pick up works.</summary>
internal readonly record struct PadState(Btn Buttons, float LX, float LY, float RX, float RY, float LT, float RT);

internal sealed record PadInfo(string Name, string Family, int Battery, bool Wireless);

/// <summary>Polls every controller through SDL3 on its own thread, including while other windows have focus.</summary>
internal sealed unsafe class Controllers : IDisposable
{
    readonly Dictionary<SDL_JoystickID, nint> pads = [];
    volatile bool stop;
    Thread? thread;
    PadState injected;
    long injectUntil;

    public event Action<PadState, double>? Tick;
    public event Action? DevicesChanged;
    public bool SwapAB { get; set; }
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
        SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        SteamController = SteamController;
        SDL_SetHint("SDL_NO_SIGNAL_HANDLERS", "1");
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD)) { Log.Error("SDL_Init: " + SDL_GetError()); return; }
        Log.Info($"SDL {SDL_GetVersion()} ready, steam controller direct={SteamController}");
        if (UseVirtualPad) AttachVirtualPad();
        var clock = Stopwatch.StartNew();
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
                if (now > nextInfo) { nextInfo = now + 30; Refresh(); }
                Tick?.Invoke(Read(), Math.Min(now - last, 0.05));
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
        var g = SDL_OpenGamepad(id);
        if (g == null) { Log.Warn("open gamepad: " + SDL_GetError()); return; }
        pads[id] = (nint)g;
        Log.Info($"controller connected: {SDL_GetGamepadName(g)} ({SDL_GetGamepadType(g)})");
        Refresh(); DevicesChanged?.Invoke();
    }

    void Remove(SDL_JoystickID id)
    {
        if (!pads.Remove(id, out var g)) return;
        SDL_CloseGamepad((SDL_Gamepad*)g);
        Log.Info("controller disconnected");
        Refresh(); DevicesChanged?.Invoke();
    }

    void Refresh()
    {
        var before = Connected;
        Connected = [.. pads.Values.Select(p =>
        {
            var g = (SDL_Gamepad*)p; int pct = -1;
            var st = SDL_GetGamepadPowerInfo(g, &pct);
            var family = SDL_GetGamepadType(g).ToString() switch
            {
                var t when t.Contains("PS") => "playstation",
                var t when t.Contains("NINTENDO") || t.Contains("JOYCON") || t.Contains("GAMECUBE") => "nintendo",
                _ => "xbox",
            };
            return new PadInfo(SDL_GetGamepadName(g) ?? "Controller", family, pct, st == SDL_PowerState.SDL_POWERSTATE_ON_BATTERY);
        })];
        if (!before.SequenceEqual(Connected)) DevicesChanged?.Invoke();
    }

    PadState Read()
    {
        Btn b = 0; float lx = 0, ly = 0, rx = 0, ry = 0, lt = 0, rt = 0;
        static float Big(float a, float c) => Math.Abs(c) > Math.Abs(a) ? c : a;
        foreach (var p in pads.Values)
        {
            var g = (SDL_Gamepad*)p;
            void On(SDL_GamepadButton s, Btn m) { if (SDL_GetGamepadButton(g, s)) b |= m; }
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
            lx = Big(lx, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX)); ly = Big(ly, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY));
            rx = Big(rx, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX)); ry = Big(ry, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY));
            lt = Big(lt, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)); rt = Big(rt, Ax(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER));
        }
        if (lt > 0.5) b |= Btn.LT;
        if (rt > 0.5) b |= Btn.RT;
        if (ly < -0.55) b |= Btn.SUp; if (ly > 0.55) b |= Btn.SDown; if (lx < -0.55) b |= Btn.SLeft; if (lx > 0.55) b |= Btn.SRight;
        return new(b, lx, ly, rx, ry, lt, rt);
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

    public void Rumble(ushort low, ushort high, uint ms) { foreach (var p in pads.Values) SDL_RumbleGamepad((SDL_Gamepad*)p, low, high, ms); }

    public void Dispose() { stop = true; thread?.Join(1000); }
}
