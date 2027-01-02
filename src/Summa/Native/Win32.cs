using System.Runtime.InteropServices;
using System.Text;

namespace Summa.Native;

internal static partial class Win32
{
    public delegate bool EnumProc(nint hwnd, nint l);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public readonly int W => R - L; public readonly int H => B - T; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int Length, Flags, ShowCmd; public POINT Min, Max; public RECT Normal; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int Dx, Dy; public int Data; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT Mouse; [FieldOffset(0)] public KEYBDINPUT Key; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint Type; public INPUTUNION U; }

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const long WS_CAPTION = 0xC00000, WS_THICKFRAME = 0x40000, WS_MAXIMIZEBOX = 0x10000, WS_MINIMIZEBOX = 0x20000, WS_SYSMENU = 0x80000, WS_POPUP = 0x80000000, WS_CHILD = 0x40000000;
    public const long WS_MAXIMIZE = 0x1000000;
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOPMOST = 8, WS_EX_DLGMODALFRAME = 1;
    public const int SW_HIDE = 0, SW_MAXIMIZE = 3, SW_SHOWNOACTIVATE = 4, SW_MINIMIZE = 6, SW_RESTORE = 9;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20, SWP_NOOWNERZORDER = 0x200, SWP_NOSENDCHANGING = 0x400, SWP_ASYNC = 0x4000;
    public const uint WM_CLOSE = 0x10;

    [DllImport("user32")] public static extern bool PrintWindow(nint h, nint dc, uint flags);
    [DllImport("user32")] public static extern bool IsHungAppWindow(nint h);
    [DllImport("user32")] public static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32")] public static extern bool IsZoomed(nint h);
    
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint h, StringBuilder s, int n);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32")] public static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32", EntryPoint = "GetForegroundWindow")] static extern nint RealForeground();
    /// <summary>Tests run on a desktop nobody sees, where Windows has no foreground window. There the highest ordinary window stands in for it.</summary>
    static readonly bool testing = Core.Paths.Testing;
    public static nint GetForegroundWindow()
    {
        var real = RealForeground(); if (!testing || real != 0) return real;
        nint top = 0, over = 0; EnumWindows((h, _) => { if (!IsWindowVisible(h) || IsIconic(h) || ((long)GetWindowLongPtr(h, GWL_EXSTYLE) & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT)) != 0 || !GetWindowRect(h, out var r) || r.W < 50) return true; if (((long)GetWindowLongPtr(h, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0) { if (over == 0) over = h; return true; } top = h; return false; }, 0);
        return top != 0 ? top : over;
    }
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] public static extern bool BringWindowToTop(nint h);
    [DllImport("user32")] public static extern bool ShowWindowAsync(nint h, int cmd);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32")] public static extern bool GetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [DllImport("user32")] public static extern bool SetWindowPlacement(nint h, ref WINDOWPLACEMENT p);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32")] public static extern uint GetCurrentThreadId();
    [DllImport("user32")] public static extern bool PostMessage(nint h, uint m, nint w, nint l);
    [DllImport("user32")] public static extern nint MonitorFromWindow(nint h, uint f);
    [DllImport("user32")] public static extern nint MonitorFromPoint(POINT p, uint f);
    [DllImport("user32")] public static extern bool GetMonitorInfo(nint m, ref MONITORINFO i);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int Size; public uint Flags; public nint Cursor; public POINT At; }
    [DllImport("user32")] static extern bool GetCursorInfo(ref CURSORINFO i);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("user32")] public static extern uint GetDpiForWindow(nint h);
    /// <summary>True when nobody draws a pointer: Windows holds it back until a mouse is used. An app that hides it on purpose doesn't count.</summary>
    public static bool PointerShown() { var i = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() }; return GetCursorInfo(ref i) && (i.Flags & 1) != 0; }
    public static bool PointerMissing() { var i = new CURSORINFO { Size = Marshal.SizeOf<CURSORINFO>() }; return !GetCursorInfo(ref i) || (i.Flags & 2) != 0 || i.Flags == 0 && GetSystemMetrics(19) == 0; }
    [DllImport("user32", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(nint h, int a, out int v, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmGetWindowRect(nint h, int a, out RECT v, int size);

    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint h, uint f, StringBuilder s, ref int n);
    [DllImport("advapi32")] static extern bool OpenProcessToken(nint p, uint a, out nint t);
    [DllImport("advapi32")] static extern bool GetTokenInformation(nint t, int c, out int v, int n, out int r);

    public static string Title(nint h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static string ClassName(nint h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    public static uint Pid(nint h) { GetWindowThreadProcessId(h, out var p); return p; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    /// <summary>Windows puts a frame of its own around some store apps. This is the program inside it.</summary>
    public static uint AppPid(nint h, uint own) => ClassName(h) == "ApplicationFrameWindow" && FindWindowEx(h, 0, "Windows.UI.Core.CoreWindow", null) is not 0 and var core ? Pid(core) : own;
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int size);
    /// <summary>Without this Windows plays its zoom every time a window fills the screen.</summary>
    public static void Still(nint h, bool on) { var v = on ? 1 : 0; DwmSetWindowAttribute(h, 3, ref v, 4); }
    [StructLayout(LayoutKind.Sequential)] struct ANIMATIONINFO { public int Size, On; }
    [DllImport("user32", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint a, int size, ref ANIMATIONINFO i, uint flags);
    /// <summary>The same for every window, including ones that haven't opened yet. Windows forgets it when the player signs out, and their own choice stays in the registry.</summary>
    public static void Animate(bool on) { if (testing) return; var i = new ANIMATIONINFO { Size = 8, On = on && Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop\WindowMetrics", "MinAnimate", "1") as string != "0" ? 1 : 0 }; SystemParametersInfo(0x49, 8, ref i, 0); }
    [DllImport("user32")] static extern nint WindowFromPoint(POINT p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint f);
    /// <summary>What the player is looking at in the middle of the screen, whoever has the keyboard.</summary>
    public static nint Middle(RECT m) => WindowFromPoint(new POINT { X = m.L + m.W / 2, Y = m.T + m.H / 2 }) is var h && h != 0 ? GetAncestor(h, 2) : 0;
    [DllImport("user32")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(nint h, int id, uint mods, uint key);
    public static bool Cloaked(nint h) => DwmGetWindowAttribute(h, 14, out var v, 4) == 0 && v != 0;

    public static string? ProcessPath(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == 0) return null;
        try { var s = new StringBuilder(1024); var n = s.Capacity; return QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null; }
        finally { CloseHandle(h); }
    }

    /// <summary>True when Windows will drop our synthetic input for this process (it runs elevated and we don't).</summary>
    public static bool IsElevated(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == 0) return Marshal.GetLastWin32Error() == 5;
        try
        {
            if (!OpenProcessToken(h, 8, out var t)) return Marshal.GetLastWin32Error() == 5;
            try { return GetTokenInformation(t, 20, out var v, 4, out _) && v != 0; } finally { CloseHandle(t); }
        }
        finally { CloseHandle(h); }
    }

    delegate bool MonitorProc(nint m, nint dc, nint r, nint d);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc f, nint d);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONITORINFOEX { public int Size; public RECT Monitor, Work; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfoEx(nint m, ref MONITORINFOEX i);
    public static RECT? MonitorNamed(string name)
    {
        RECT? hit = null; EnumDisplayMonitors(0, 0, (m, _, _, _) => { var i = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() }; if (GetMonitorInfoEx(m, ref i) && i.Name == name) hit = i.Monitor; return true; }, 0); return hit;
    }
    public static RECT MainMonitor() { var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() }; GetMonitorInfo(MonitorFromPoint(default, 1), ref mi); return mi.Monitor; }
    public static RECT MonitorRect(nint hwnd)
    {
        var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, 1), ref mi);
        return mi.Monitor;
    }
    /// <summary>The part of the screen Windows maximizes into. It leaves room for the taskbar even while that's hidden.</summary>
    public static RECT WorkRect(nint hwnd) { var mi = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() }; GetMonitorInfo(MonitorFromWindow(hwnd, 1), ref mi); return mi.Work; }

    // ---- input ----
    static readonly int InputSize = Marshal.SizeOf<INPUT>();
    public static void Mouse(uint flags, int data = 0, int dx = 0, int dy = 0) =>
        SendInput(1, [new INPUT { Type = 0, U = new() { Mouse = new() { Flags = flags, Data = data, Dx = dx, Dy = dy } } }], InputSize);

    [DllImport("user32")] static extern uint MapVirtualKey(uint code, uint type);
    static readonly HashSet<ushort> Extended = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0xA6, 0xA7];
    public static void Key(ushort vk, bool down) =>
        SendInput(1, [new INPUT { Type = 1, U = new() { Key = new() { Vk = vk, Scan = (ushort)MapVirtualKey(vk, 0), Flags = (down ? 0u : 2u) | (Extended.Contains(vk) ? 1u : 0u) } } }], InputSize);
    public static void Tap(params ushort[] vks)
    {
        foreach (var v in vks) Key(v, true);
        foreach (var v in vks.Reverse()) Key(v, false);
    }
    public static void TypeText(string s)
    {
        foreach (var c in s)
            SendInput(2, [new INPUT { Type = 1, U = new() { Key = new() { Scan = c, Flags = 4 } } }, new INPUT { Type = 1, U = new() { Key = new() { Scan = c, Flags = 6 } } }], InputSize);
    }

    /// <summary>
    /// Controller presses don't count as user input to Windows, so the foreground lock would normally refuse us.
    /// Injecting an empty mouse event makes this process the last one to receive input, which lifts the lock.
    /// </summary>
    public static bool ForceForeground(nint h)
    {
        if (IsIconic(h)) ShowWindowAsync(h, SW_RESTORE);
        if (GetForegroundWindow() == h) return true;
        Mouse(0);
        SetForegroundWindow(h);
        if (GetForegroundWindow() == h) return true;
        uint me = GetCurrentThreadId(), fg = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var attached = fg != 0 && fg != me && AttachThreadInput(me, fg, true);
        BringWindowToTop(h); SetForegroundWindow(h); if (testing) { SetWindowPos(h, -1, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); SetWindowPos(h, -2, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); }
        if (attached) AttachThreadInput(me, fg, false);
        return GetForegroundWindow() == h;
    }
}
