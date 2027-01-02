using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Summa.Core;
using Summa.Input;
using Summa.Store;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Summa.Shell;

/// <summary>A real Chromium browser with couch-sized chrome. The controller pointer drives it; B, LB and RB get browser meanings.</summary>
internal sealed class BrowserWindow : Window
{
    sealed class Tab { public required WebView2 View; public required Border Chip; public required TextBlock Label; public string Title = "New tab"; }
    readonly List<Tab> tabs = []; Tab? current; readonly CoreWebView2Environment env; readonly Settings settings;
    readonly Grid host = new(); readonly StackPanel strip = new() { Orientation = Orientation.Horizontal }; readonly TextBox address; readonly Grid bar;
    static SolidColorBrush B(string h) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(h)!; b.Freeze(); return b; }
    static readonly Brush Bg = B("#0F1220"), Raised = B("#1C2033"), Ink = B("#EEF1F9"), Dim = B("#9AA3BC"), Accent = B("#FFB84D");
    /// <summary>A magnet link, or what's in a torrent file. These go to the download manager.</summary>
    public event Action<object>? Torrent;
    /// <summary>A page is about to open. Signing in to a store ends on one that carries a code.</summary>
    public event Action<Uri>? Going;
    public event Action? AddressFocused; public nint Handle { get; private set; }
    /// <summary>The player picked a text field on the page. Says how far down the page it ends, from 0 to 1, when that's known.</summary>
    public event Action<double?>? Typing;
    /// <summary>The field is gone: another one that isn't text was picked, or the page went somewhere else.</summary>
    public event Action? TypingOver;
    bool bare; readonly CloseOverlay cross = new(); readonly DockPanel top;
    /// <summary>Nothing but the page, with an X in the corner. Used for signing in.</summary>
    public bool Bare { get => bare; set { bare = value; Dress(true); cross.Set(value, this); } }
    void Dress(bool on) => bar.Visibility = top.Visibility = on && !bare ? Visibility.Visible : Visibility.Collapsed;

    public BrowserWindow(CoreWebView2Environment e, Settings s, Window owner)
    {
        env = e; settings = s; Title = "Browser"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Background = Bg; ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Left = owner.Left; Top = owner.Top; Width = owner.Width; Height = owner.Height;
        address = new TextBox { FontSize = 20, Background = Raised, Foreground = Ink, CaretBrush = Accent, BorderThickness = new(0), Padding = new(18, 11, 18, 11), VerticalContentAlignment = VerticalAlignment.Center };
        address.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Go(address.Text); current?.View.Focus(); } };
        address.GotKeyboardFocus += (_, _) => { Dispatcher.BeginInvoke(address.SelectAll); AddressFocused?.Invoke(); };
        bar = new Grid { Margin = new(14, 6, 14, 12) }; for (var i = 0; i < 4; i++) bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); bar.ColumnDefinitions.Add(new()); for (var i = 0; i < 3; i++) bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        void Add(UIElement u, int c) { Grid.SetColumn(u, c); bar.Children.Add(u); }
        Add(Btn("\uE72B", "Back", () => { if (current?.View.CanGoBack == true) current.View.GoBack(); }), 0); Add(Btn("\uE72A", "Forward", () => { if (current?.View.CanGoForward == true) current.View.GoForward(); }), 1);
        Add(Btn("\uE72C", "Reload", () => current?.View.Reload()), 2); Add(Btn("\uE80F", "Start page", () => Go(settings.BrowserHome)), 3);
        Add(new Border { CornerRadius = new(12), Background = Raised, Child = address, Margin = new(8, 0, 8, 0), ClipToBounds = true }, 4);
        Add(Btn("\uE71F", "Smaller", () => Zoom(-0.1)), 5); Add(Btn("\uE8A3", "Larger", () => Zoom(0.1)), 6); Add(Btn("\uE8BB", "Close browser", Close), 7);
        top = new DockPanel { Margin = new(14, 10, 14, 0) }; var plus = Btn("\uE710", "New tab", () => _ = Open(settings.BrowserHome)); DockPanel.SetDock(plus, Dock.Right); top.Children.Add(plus); top.Children.Add(new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bar, Dock.Top); root.Children.Add(top); root.Children.Add(bar); root.Children.Add(host); Content = root;
        SourceInitialized += (_, _) => Handle = new WindowInteropHelper(this).Handle; cross.Picked += Close;
        Closed += (_, _) => { cross.Close(); foreach (var t in tabs) t.View.Dispose(); };
    }

    static Button Btn(string glyph, string tip, Action act)
    {
        var t = new FrameworkElementFactory(typeof(Border)); t.SetValue(Border.CornerRadiusProperty, new CornerRadius(12)); t.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center); c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); t.AppendChild(c);
        var b = new Button { Content = glyph, ToolTip = tip, FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Width = 54, Height = 50, Margin = new(3, 0, 3, 0), Background = Bg, Foreground = Ink, Focusable = false, Template = new ControlTemplate(typeof(Button)) { VisualTree = t } };
        b.MouseEnter += (_, _) => { b.Background = Accent; b.Foreground = Bg; }; b.MouseLeave += (_, _) => { b.Background = Bg; b.Foreground = Ink; }; b.Click += (_, _) => act(); return b;
    }

    public async Task Open(string url)
    {
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(15, 18, 32) };
        var label = new TextBlock { Text = "New tab", FontSize = 16, MaxWidth = 230, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center };
        var x = new TextBlock { Text = "\uE8BB", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Dim, Padding = new(12, 6, 4, 6), VerticalAlignment = VerticalAlignment.Center };
        var chip = new Border { CornerRadius = new(12), Padding = new(16, 8, 12, 8), Margin = new(0, 0, 8, 6), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, x } } };
        var tab = new Tab { View = view, Chip = chip, Label = label }; tabs.Add(tab); strip.Children.Add(chip); host.Children.Add(view); Select(tab);
        chip.MouseLeftButtonUp += (_, _) => Select(tab); x.MouseLeftButtonUp += (_, a) => { a.Handled = true; CloseTab(tab); };
        await view.EnsureCoreWebView2Async(env); var core = view.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false; core.NewWindowRequested += (_, a) => { a.Handled = true; if (Torrents.IsMagnet(a.Uri)) Torrent?.Invoke(a.Uri); else _ = Open(a.Uri); };
        core.NavigationStarting += (_, a) => { if (Uri.TryCreate(a.Uri, UriKind.Absolute, out var to)) Going?.Invoke(to); if (Torrents.IsMagnet(a.Uri)) { a.Cancel = true; Torrent?.Invoke(a.Uri); } }; core.LaunchingExternalUriScheme += (_, a) => { if (Torrents.IsMagnet(a.Uri)) { a.Cancel = true; Torrent?.Invoke(a.Uri); } }; core.DownloadStarting += Downloading;
        core.DocumentTitleChanged += (_, _) => { tab.Title = label.Text = core.DocumentTitle; if (tab == current) Title = core.DocumentTitle.Length > 0 ? core.DocumentTitle : "Browser"; };
        core.SourceChanged += (_, _) => { if (tab == current && !address.IsKeyboardFocused) address.Text = core.Source; };
        core.ContainsFullScreenElementChanged += (_, _) => { Dress(!core.ContainsFullScreenElement); cross.Set(bare && !core.ContainsFullScreenElement, this); };
        core.WindowCloseRequested += (_, _) => CloseTab(tab);
        void Heard(CoreWebView2WebMessageReceivedEventArgs a, bool frame) { if (tab == current) Field(a.WebMessageAsJson, frame); }
        void Inside(CoreWebView2Frame f) { f.WebMessageReceived += (_, a) => Heard(a, true); f.FrameCreated += (_, a) => Inside(a.Frame); }
        core.WebMessageReceived += (_, a) => Heard(a, false); core.FrameCreated += (_, a) => Inside(a.Frame); core.NavigationStarting += (_, _) => { if (tab == current && !address.IsKeyboardFocused) TypingOver?.Invoke(); };
        await core.AddScriptToExecuteOnDocumentCreatedAsync(Fields);
        view.ZoomFactor = 1.25; core.Navigate(Resolve(url)); view.Focus();
    }
    /// <summary>
    /// Tells when a text field is picked, in the page and in the frames inside it. Nothing that's typed is looked at. A page that puts the
    /// cursor somewhere by itself doesn't count unless the player just pressed something, the way phones do it.
    /// </summary>
    const string Fields = """
        (() => {
          const plain = /^(button|checkbox|radio|submit|reset|file|image|range|color|hidden)$/i, view = window.chrome && window.chrome.webview; if (!view) return;
          const text = (e) => !!e && (e.isContentEditable || e.tagName === "TEXTAREA" && !e.readOnly && !e.disabled || e.tagName === "INPUT" && !plain.test(e.type) && !e.readOnly && !e.disabled);
          const now = () => { let a = document.activeElement; while (a && a.shadowRoot && a.shadowRoot.activeElement) a = a.shadowRoot.activeElement; return a; };
          let on = false; const tell = (by) => { const e = now(); if (!text(e)) return; on = true; view.postMessage({ field: "on", by, end: e.getBoundingClientRect().bottom / innerHeight }); };
          addEventListener("focusin", () => tell(!!navigator.userActivation && navigator.userActivation.isActive), true);
          addEventListener("click", (e) => { if (e.isTrusted) setTimeout(() => tell(true), 0); }, true);
          addEventListener("focusout", () => setTimeout(() => { if (on && !text(now())) { on = false; view.postMessage({ field: "off" }); } }, 150), true);
        })()
        """;
    void Field(string json, bool frame)
    {
        try
        {
            using var d = System.Text.Json.JsonDocument.Parse(json); if (d.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !d.RootElement.TryGetProperty("field", out var f) || f.ValueKind != System.Text.Json.JsonValueKind.String) return;
            if (f.GetString() == "off") { if (!address.IsKeyboardFocused) TypingOver?.Invoke(); return; } if (!bare && !(d.RootElement.TryGetProperty("by", out var by) && by.ValueKind == System.Text.Json.JsonValueKind.True)) return;
            Typing?.Invoke(!frame && d.RootElement.TryGetProperty("end", out var end) && end.TryGetDouble(out var at) ? (at * host.ActualHeight + ActualHeight - host.ActualHeight) / Math.Max(1, ActualHeight) : null);
        }
        catch (System.Text.Json.JsonException) { }
    }
    /// <summary>A torrent file is read and thrown away, because the download it stands for is what the player wants. Every other download is the browser's.</summary>
    void Downloading(object? _, CoreWebView2DownloadStartingEventArgs a)
    {
        var d = a.DownloadOperation; if (!d.MimeType.Equals("application/x-bittorrent", StringComparison.OrdinalIgnoreCase) && !a.ResultFilePath.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)) return;
        var to = Path.Combine(Path.GetTempPath(), $"summa-{Guid.NewGuid():n}.torrent"); a.ResultFilePath = to; a.Handled = true;
        d.StateChanged += (_, _) =>
        {
            if (d.State == CoreWebView2DownloadState.InProgress) return; byte[]? file = null;
            try { if (d.State == CoreWebView2DownloadState.Completed && new FileInfo(to).Length < 50 << 20) file = File.ReadAllBytes(to); File.Delete(to); } catch (IOException e) { Log.Warn("torrent file: " + e.Message); }
            if (file != null) Torrent?.Invoke(file);
        };
    }
    void Select(Tab t) { current = t; foreach (var o in tabs) { o.View.Visibility = o == t ? Visibility.Visible : Visibility.Collapsed; o.Chip.Background = o == t ? Raised : Bg; } address.Text = t.View.CoreWebView2?.Source ?? ""; if (t.Title.Length > 0) Title = t.Title; }
    void CloseTab(Tab t) { var i = tabs.IndexOf(t); if (i < 0) return; tabs.Remove(t); strip.Children.Remove(t.Chip); host.Children.Remove(t.View); t.View.Dispose(); if (tabs.Count == 0) Close(); else if (current == t) Select(tabs[Math.Min(i, tabs.Count - 1)]); }
    void Zoom(double d) { if (current != null) current.View.ZoomFactor = Math.Clamp(current.View.ZoomFactor + d, 0.5, 3); }
    void Go(string s) { if (Torrents.IsMagnet(s.Trim())) Torrent?.Invoke(s.Trim()); else Visit(s); }
    void Visit(string s) => current?.View.CoreWebView2?.Navigate(Resolve(s));

    internal static string Resolve(string s)
    {
        s = s.Trim(); if (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" or "about") return u.AbsoluteUri;
        if (!s.Contains(' ') && (s.Contains('.') || s.StartsWith("localhost")) && Uri.TryCreate((s.StartsWith("localhost") ? "http://" : "https://") + s, UriKind.Absolute, out u)) return u.AbsoluteUri;
        return "https://duckduckgo.com/?q=" + Uri.EscapeDataString(s);
    }

    /// <summary>Goes somewhere in the tab that's open.</summary>
    public void Show(string url) => Go(url);
    /// <summary>Where the open tab is, and what a script finds there. The script only runs on a page the caller asked about.</summary>
    public async Task<(Uri? At, List<string> Found)> Look(Func<Uri, bool> on, string script)
    {
        if (current?.View.CoreWebView2 is not { } c || !Uri.TryCreate(c.Source, UriKind.Absolute, out var at)) return (null, []); if (!on(at)) return (at, []);
        try { return (at, System.Text.Json.JsonSerializer.Deserialize<List<string>>(await c.ExecuteScriptAsync(script)) ?? []); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return (at, []); }
    }

    /// <summary>Returns true if the browser used the button itself.</summary>
    public bool Pad(Input.Btn b)
    {
        switch (b)
        {
            case Input.Btn.B:
                if (current?.View.CoreWebView2?.ContainsFullScreenElement == true) return false; // Esc leaves full-screen video
                if (current?.View.CanGoBack == true) current.View.GoBack(); else if (current != null) CloseTab(current); return true;
            case Input.Btn.LB or Input.Btn.RB: if (tabs.Count > 1) Select(tabs[(tabs.IndexOf(current!) + (b == Input.Btn.RB ? 1 : tabs.Count - 1)) % tabs.Count]); return true;
            case Input.Btn.View: if (!bare) address.Focus(); return true;
        }
        return false;
    }
}
