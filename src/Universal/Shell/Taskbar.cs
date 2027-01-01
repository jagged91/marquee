using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Universal.Shell;

/// <summary>
/// The taskbar draws over stretched windows, so it's hidden while Universal is in charge. A second, tiny copy of Universal
/// waits in the background and puts it back if the main one is killed or crashes.
/// </summary>
internal static class Taskbar
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);

    public static void Show(bool on)
    {
        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            for (nint h = 0; (h = FindWindowEx(0, h, cls, null)) != 0;)
                if (IsWindowVisible(h) != on) ShowWindow(h, on ? 8 : 0);
    }
    public static void StartGuard() { using var _ = Process.Start(new ProcessStartInfo(Core.Paths.Exe) { ArgumentList = { "--data", Core.Paths.Data, "--guard", Environment.ProcessId.ToString() }, UseShellExecute = false }); }
    public static async Task Guard(int pid)
    {
        try { using var p = Process.GetProcessById(pid); await p.WaitForExitAsync(); } catch (ArgumentException) { }
        // Restarting as administrator overlaps briefly; the new copy hides it again within a beat.
        Show(true); Native.Win32.Animate(true); Held.ReleaseSaved(); Input.SystemPointer.Show(true);
        WindowManager.RestoreSaved();
    }
}
