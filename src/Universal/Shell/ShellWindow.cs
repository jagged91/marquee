using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Universal.Core;
using Universal.Native;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Universal.Shell;

/// <summary>The full-screen home. All UI is the web app in /ui; this only hosts it and carries messages.</summary>
internal sealed class ShellWindow : Window
{
    const string Origin = "https://app.universal";
    readonly WebView2 view = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(11, 13, 23) };
    public nint Handle { get; private set; }
    public CoreWebView2Environment Env { get; private set; } = null!;
    public Func<string, JsonElement, Task<object?>> Handler = (_, _) => Task.FromResult<object?>(null);

    public ShellWindow()
    {
        Title = "Universal"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Background = new SolidColorBrush(Color.FromRgb(11, 13, 23));
        Left = Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight; Content = view;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/universal.ico"));
        SourceInitialized += (_, _) => { Handle = new WindowInteropHelper(this).Handle; Cover(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Cover);
    }
    /// <summary>For one-time use when the player asks to import their account. Never stored.</summary>
    public async Task<string> Cookies(string url) => string.Join("; ", (await Dispatcher.InvokeAsync(() => view.CoreWebView2.CookieManager.GetCookiesAsync(url)).Task.Unwrap()).Select(c => c.Name + "=" + c.Value));
    public Func<string?> Screen = () => null; public Func<bool> Streaming = () => false;
    public void Cover()
    {
        // While a device is watching, the main screen is the one it sees.
        var m = Streaming() ? Win32.MainMonitor() : Win32.MonitorRect(Handle); if (Screen() is { Length: > 0 } want && Win32.MonitorNamed(want) is { } r) m = r; Win32.SetWindowPos(Handle, 0, m.L, m.T, m.W, m.H, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }
    /// <summary>The player's music folder, readable by our page only.</summary>
    public void Music(string? dir) { if (view.CoreWebView2 is not { } c) return; if (dir != null && Directory.Exists(dir)) c.SetVirtualHostNameToFolderMapping("music.universal", dir, CoreWebView2HostResourceAccessKind.DenyCors); else c.ClearVirtualHostNameToFolderMapping("music.universal"); }

    public async Task Load(int debugPort)
    {
        var o = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion" + (debugPort > 0 ? $" --remote-debugging-port={debugPort}" : "") };
        Env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.Data, "webview"), o);
        await view.EnsureCoreWebView2Async(Env); var c = view.CoreWebView2; var s = c.Settings;
        s.AreDefaultContextMenusEnabled = s.IsStatusBarEnabled = s.IsZoomControlEnabled = s.AreBrowserAcceleratorKeysEnabled = s.IsSwipeNavigationEnabled = false; s.AreDevToolsEnabled = debugPort > 0; s.IsBuiltInErrorPageEnabled = false;
        Directory.CreateDirectory(Paths.Art);
        c.SetVirtualHostNameToFolderMapping("app.universal", Path.Combine(Paths.App, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
        Directory.CreateDirectory(Library.AddOns.Root); c.SetVirtualHostNameToFolderMapping("addons.universal", Library.AddOns.Root, CoreWebView2HostResourceAccessKind.DenyCors);
        Directory.CreateDirectory(LaunchVideos.Mine); foreach (var (h, d) in LaunchVideos.Hosts()) if (Directory.Exists(d)) c.SetVirtualHostNameToFolderMapping(h, d, CoreWebView2HostResourceAccessKind.DenyCors);
        Directory.CreateDirectory(Captures.Folder); c.SetVirtualHostNameToFolderMapping("captures.universal", Captures.Folder, CoreWebView2HostResourceAccessKind.DenyCors);
        c.SetVirtualHostNameToFolderMapping("art.universal", Paths.Art, CoreWebView2HostResourceAccessKind.Allow);
        // The bridge can launch programs, so nothing but our own page may ever load here or talk to it.
        c.NavigationStarting += (_, a) => { if (!a.Uri.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true; };
        c.NewWindowRequested += (_, a) => a.Handled = true;
        c.WebMessageReceived += OnMessage;
        c.ProcessFailed += (_, a) => { Log.Error("UI process failed: " + a.ProcessFailedKind); if (a.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited) c.Reload(); };
        // Coming back from the desktop, Windows doesn't always hand the page the keyboard, and then nothing looks selected. The page always acts as if it has it.
        c.NavigationCompleted += async (_, _) => { try { await c.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", """{"enabled":true}"""); } catch (Exception e) { Log.Warn("focus: " + e.Message); } };
        c.Navigate(Origin + "/index.html");
    }

    async void OnMessage(object? _, CoreWebView2WebMessageReceivedEventArgs a)
    {
        if (!a.Source.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase)) return;
        int id = 0;
        try
        {
            using var doc = JsonDocument.Parse(a.WebMessageAsJson); var r = doc.RootElement; id = r.GetProperty("id").GetInt32(); var m = r.GetProperty("m").GetString()!;
            var p = r.TryGetProperty("p", out var x) ? x.Clone() : default;
            var res = await Handler(m, p); Post(new { id, r = res });
        }
        catch (Exception e)
        {
            if (e is not (IOException or Library.LaunchException)) Log.Error("rpc", e);
            Post(new { id, e = e.Message, system = (e as Library.LaunchException)?.System, choose = (e as Library.LaunchException)?.Choose, setup = (e as Library.LaunchException)?.Setup });
        }
    }
    void Post(object o) { var j = Json.Write(o); if (Dispatcher.CheckAccess()) Send(j); else Dispatcher.BeginInvoke(() => Send(j)); }
    void Send(string j) { try { view.CoreWebView2?.PostWebMessageAsJson(j); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } }
    public void Emit(string ev, object? data = null) => Post(new { ev, d = data });
    public void FocusView() { Activate(); System.Windows.Input.Keyboard.ClearFocus(); view.Focus(); }
    public void SetBusy(bool background) { if (view.CoreWebView2 is { } c) c.MemoryUsageTargetLevel = background ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
}
