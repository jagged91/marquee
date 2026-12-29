using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace Universal.Shell;

/// <summary>Files, Statistics, Captures or Achievements. The same page as the home, told to show one thing.</summary>
internal sealed class AppWindow : Window
{
    public readonly WebView2 View = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(11, 13, 23) };
    public string App { get; } public nint Handle { get; private set; } readonly ShellWindow shell;
    public AppWindow(ShellWindow shell, string app, string title)
    {
        this.shell = shell; App = app; Title = title; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Background = new SolidColorBrush(Color.FromRgb(11, 13, 23)); Icon = shell.Icon; Content = View;
        Left = shell.Left; Top = shell.Top; Width = shell.Width; Height = shell.Height;
        SourceInitialized += (_, _) => { Handle = new WindowInteropHelper(this).Handle; var m = Native.Win32.MonitorRect(shell.Handle); Native.Win32.SetWindowPos(Handle, 0, m.L, m.T, m.W, m.H, Native.Win32.SWP_NOZORDER | Native.Win32.SWP_NOACTIVATE); };
        Activated += (_, _) => { shell.Emit(this, "front", true); System.Windows.Input.Keyboard.ClearFocus(); View.Focus(); }; Deactivated += (_, _) => shell.Emit(this, "front", false); Closed += (_, _) => View.Dispose();
    }
    public async Task Load(string? at, bool debug)
    {
        await View.EnsureCoreWebView2Async(shell.Env); var c = View.CoreWebView2; ShellWindow.Prepare(c, debug); c.WebMessageReceived += (_, a) => shell.OnMessage(a, View); ShellWindow.KeepLit(c);
        c.Navigate("https://app.universal/index.html?app=" + App + (at is null ? "" : "&at=" + Uri.EscapeDataString(at)));
    }
}
