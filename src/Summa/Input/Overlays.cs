using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Summa.Native;

namespace Summa.Input;

/// <summary>A topmost window that never takes focus, so the app underneath keeps receiving input.</summary>
internal abstract class OverlayWindow : Window
{
    protected nint Handle { get; private set; }
    protected OverlayWindow(bool clickThrough)
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = null; Topmost = true;
        ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            var ex = (long)Win32.GetWindowLongPtr(Handle, Win32.GWL_EXSTYLE) | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | (clickThrough ? Win32.WS_EX_TRANSPARENT : 0);
            Win32.SetWindowLongPtr(Handle, Win32.GWL_EXSTYLE, (nint)ex);
        };
    }
    protected void Raise() => Win32.SetWindowPos(Handle, -1, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    protected static SolidColorBrush Rgb(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
}

/// <summary>
/// Windows' own pointers, made see-through while Summa draws a bigger one in their place. Nothing is saved: Windows reads the
/// player's own pointers again afterwards, and the guard sees to that if Summa stops halfway.
/// </summary>
internal static class SystemPointer
{
    [DllImport("user32")] static extern nint CreateCursor(nint inst, int hotX, int hotY, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32")] static extern bool SetSystemCursor(nint cursor, uint id);
    [DllImport("user32")] static extern bool SystemParametersInfo(uint action, uint p, nint v, uint ini);
    static readonly uint[] All = [32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650];
    public static bool Hidden { get; private set; }
    public static void Hide()
    {
        if (Hidden || Core.Paths.Testing) return; Hidden = true; var and = new byte[128]; Array.Fill(and, (byte)255);
        foreach (var id in All) if (CreateCursor(0, 0, 0, 32, 32, and, new byte[128]) is var c && c != 0) SetSystemCursor(c, id);
    }
    public static void Show(bool sure = false) { if (!Hidden && !sure || Core.Paths.Testing) return; Hidden = false; SystemParametersInfo(0x57, 0, 0, 0); }
}

/// <summary>The pointer the controller moves. Its size follows the one chosen in Windows, times the player's own choice.</summary>
internal sealed class CursorOverlay : OverlayWindow
{
    const double Pad = 14;
    int lastX = int.MinValue, lastY; bool drawn;
    readonly Path arrow;
    public CursorOverlay() : base(true)
    {
        Width = Height = 120;
        arrow = new Path
        {
            Data = Geometry.Parse("M0,0 L0,46 L11,36 L19,54 L28,50 L20,33 L35,33 Z"),
            Fill = Rgb(255, 255, 255), Stroke = Rgb(16, 18, 26), StrokeThickness = 3.5, StrokeLineJoin = PenLineJoin.Round,
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.55 },
        };
        Canvas.SetLeft(arrow, Pad); Canvas.SetTop(arrow, Pad);
        Content = new Canvas { Children = { arrow } };
    }
    /// <param name="size">The player's choice, 1 being the usual.</param>
    /// <param name="instead">Takes the place of Windows' own pointer, which has a size of its own.</param>
    public void ShowAt(double size, bool instead)
    {
        if (instead) SystemPointer.Hide(); size = Math.Clamp(size, 0.5, 4) * Math.Clamp((Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", 32) as int? ?? 32) / 32.0, 1, 6) * 0.69;
        arrow.LayoutTransform = new ScaleTransform(size, size); Width = Height = 60 * size + 30; lastX = int.MinValue; Left = Top = -9000; Show(); Raise(); on = true;
    }
    volatile bool on; public void Away() { on = false; Hide(); SystemPointer.Show(); }
    /// <summary>Called from the controller thread; moves without touching WPF layout.</summary>
    public void Track(int x, int y)
    {
        var draw = Win32.PointerMissing() || SystemPointer.Hidden && Win32.PointerShown(); if (!on || Handle == 0 || (x == lastX && y == lastY && draw == drawn)) return;
        lastX = x; lastY = y; drawn = draw;
        var off = (int)(Pad * dpi);
        Win32.SetWindowPos(Handle, -1, draw ? x - off : -9000, draw ? y - off : -9000, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNC);
    }
    double dpi = 1;
    protected override void OnContentRendered(EventArgs e) { base.OnContentRendered(e); dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; }
}

internal sealed class HudOverlay : OverlayWindow
{
    readonly TextBlock title = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Rgb(255, 255, 255) };
    readonly TextBlock body = new() { FontSize = 16, Foreground = Rgb(196, 202, 216), Margin = new(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 720 };
    readonly DispatcherTimer timer = new();
    public HudOverlay() : base(true)
    {
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = new Border { Background = Rgb(17, 20, 31, 238), CornerRadius = new(16), Padding = new(26, 16, 26, 18), Margin = new(12), Child = new StackPanel { Children = { title, body } } };
        timer.Tick += (_, _) => { timer.Stop(); Hide(); };
    }
    public void Say(string t, string? b = null, double seconds = 3.2)
    {
        title.Text = t; body.Text = b ?? ""; body.Visibility = b is null ? Visibility.Collapsed : Visibility.Visible;
        Show(); UpdateLayout();
        Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2; Top = SystemParameters.PrimaryScreenHeight - ActualHeight - 40;
        Raise(); timer.Stop(); timer.Interval = TimeSpan.FromSeconds(seconds); timer.Start();
    }
}

/// <summary>
/// What the buttons do while the pointer works a launcher or a sign-in. It stays for as long as that window does, and floats
/// above it, so nothing underneath ever moves to make room.
/// </summary>
internal sealed class GuideOverlay : OverlayWindow
{
    public GuideOverlay() : base(true)
    {
        SizeToContent = SizeToContent.WidthAndHeight; var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, what) in new[] { ("A", "Click"), ("X", "Right-click"), ("Y", "Keyboard"), ("B", "Esc"), ("LS", "Move"), ("RS", "Scroll"), ("Home", "Menu") })
        {
            row.Children.Add(new Border { Background = Rgb(236, 239, 247), CornerRadius = new(11), MinWidth = 24, Height = 24, Padding = new(7, 0, 7, 1), Child = new TextBlock { Text = key, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Rgb(16, 18, 26), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            row.Children.Add(new TextBlock { Text = what, FontSize = 15, Foreground = Rgb(236, 239, 247), Margin = new(8, 0, 20, 1), VerticalAlignment = VerticalAlignment.Center });
        }
        ((TextBlock)row.Children[^1]).Margin = new(8, 0, 2, 1);
        Content = new Border { Background = Rgb(17, 20, 31, 236), CornerRadius = new(21), Padding = new(14, 9, 18, 9), Margin = new(10), Child = row };
    }
    public void Set(bool on)
    {
        if (!on) { if (IsVisible) Hide(); return; }
        if (IsVisible) { Raise(); return; }
        Show(); UpdateLayout(); Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2; Top = SystemParameters.PrimaryScreenHeight - ActualHeight - 6; Raise();
    }
}

/// <summary>The X over a page that has nothing else around it. The page is a window of its own, so this floats above it.</summary>
internal sealed class CloseOverlay : OverlayWindow
{
    public event Action? Picked;
    public CloseOverlay() : base(false)
    {
        Topmost = false; SizeToContent = SizeToContent.WidthAndHeight; var x = new TextBlock { Text = "\uE8BB", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, Foreground = Rgb(255, 255, 255), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var b = new Border { Width = 56, Height = 56, CornerRadius = new(28), Background = Rgb(17, 20, 31, 235), BorderBrush = Rgb(255, 255, 255, 90), BorderThickness = new(1.5), Child = x };
        b.MouseEnter += (_, _) => { b.Background = Rgb(255, 255, 255); x.Foreground = Rgb(16, 18, 26); }; b.MouseLeave += (_, _) => { b.Background = Rgb(17, 20, 31, 235); x.Foreground = Rgb(255, 255, 255); };
        b.MouseLeftButtonUp += (_, _) => Picked?.Invoke(); Content = b;
    }
    public void Set(bool on, Window over) { if (!on) { if (IsVisible) Hide(); return; } Owner ??= over; Show(); UpdateLayout(); Left = over.Left + over.ActualWidth - ActualWidth - 24; Top = over.Top + 24; }
}

/// <summary>Controller-first on-screen keyboard. Types into whichever window has focus, including Summa itself.</summary>
internal sealed class KeyboardOverlay : OverlayWindow
{
    record K(string Lower, string Upper, string Symbol, double Span = 1, string? Action = null);
    static K C(string l, string u, string s) => new(l, u, s);
    static readonly K[][] Rows =
    [
        [C("1","!","1"),C("2","@","2"),C("3","#","3"),C("4","$","4"),C("5","%","5"),C("6","^","6"),C("7","&","7"),C("8","*","8"),C("9","(","9"),C("0",")","0"),C("-","_","-"),new("⌫","⌫","⌫",1,"back")],
        [C("q","Q","!"),C("w","W","@"),C("e","E","#"),C("r","R","$"),C("t","T","%"),C("y","Y","^"),C("u","U","&"),C("i","I","*"),C("o","O","("),C("p","P",")"),C("[","{","["),C("]","}","]")],
        [C("a","A","~"),C("s","S","`"),C("d","D","|"),C("f","F","\\"),C("g","G","{"),C("h","H","}"),C("j","J","€"),C("k","K","£"),C("l","L","¥"),C(";",":",";"),C("'","\"","'"),C("=","+","=")],
        [new("⇧","⇧","⇧",1,"shift"),C("z","Z","<"),C("x","X",">"),C("c","C","©"),C("v","V","®"),C("b","B","°"),C("n","N","•"),C("m","M","…"),C(",","<",","),C(".",">","."),C("/","?","/"),C("@","@","@")],
        [new("#+=","#+=","abc",1.5,"sym"),new("◀","◀","◀",1,"left"),new("▶","▶","▶",1,"right"),new("space","space","space",4.5," "),C(".com",".com",".net"),new("Esc","Esc","Esc",1,"esc"),new("Enter","Enter","Enter",2,"enter")],
    ];
    readonly Border[][] cells; readonly TextBlock[][] labels;
    int row = 1, col; bool shift, sym;
    public event Action? Closed_, Opened;
    public bool IsOpen { get; private set; }
    /// <summary>When it was last put away, so a page that grabs the cursor back doesn't bring it straight up again.</summary>
    public DateTime Gone { get; private set; }
    /// <summary>The player's own size for text and buttons, 1 being the usual.</summary>
    public double Scale { get; set; } = 1;

    public KeyboardOverlay() : base(false)
    {
        SizeToContent = SizeToContent.WidthAndHeight;
        var stack = new StackPanel();
        cells = new Border[Rows.Length][]; labels = new TextBlock[Rows.Length][];
        const double unit = 78;
        for (var r = 0; r < Rows.Length; r++)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            cells[r] = new Border[Rows[r].Length]; labels[r] = new TextBlock[Rows[r].Length];
            for (var c = 0; c < Rows[r].Length; c++)
            {
                int rr = r, cc = c;
                var t = new TextBlock { FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var b = new Border { Width = unit * Rows[r][c].Span - 8, Height = 62, Margin = new(4), CornerRadius = new(10), Child = t };
                b.MouseLeftButtonDown += (_, _) => { row = rr; col = cc; Press(); };
                cells[r][c] = b; labels[r][c] = t; line.Children.Add(b);
            }
            stack.Children.Add(line);
        }
        stack.Children.Add(new TextBlock { Text = "A  type     B  close     X  delete     Y  space     LT  shift     RT  symbols     Menu  enter     RS  move", FontSize = 15, Foreground = Rgb(150, 157, 176), HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 10, 0, 0) });
        Content = new Border { Background = Rgb(15, 17, 27, 245), CornerRadius = new(22), Padding = new(18, 16, 18, 14), Margin = new(14), Child = stack };
        Paint();
    }

    /// <param name="end">How far down the screen the field ends, from 0 to 1. The keyboard goes to the top when it would cover it.</param>
    public void Open(double? end = null)
    {
        IsOpen = true; shift = sym = false; row = 1; col = 0; Paint(); var body = (FrameworkElement)Content; double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight;
        // It's a share of the screen, whatever Windows' own scaling is: big enough from the couch, small enough to see what's being typed.
        body.LayoutTransform = Transform.Identity; body.Measure(new(double.PositiveInfinity, double.PositiveInfinity)); var share = Math.Clamp(Scale, 0.8, 1.35); var fit = Math.Min(w * Math.Min(0.94, 0.5 * share) / body.DesiredSize.Width, h * 0.34 * share / body.DesiredSize.Height); body.LayoutTransform = new ScaleTransform(fit, fit);
        Show(); UpdateLayout(); Left = (w - ActualWidth) / 2; Top = end is > 0 and < 1.3 && end * h > h - ActualHeight - 24 ? 24 : h - ActualHeight - 24; fx = fy = 0;
        Raise(); Opened?.Invoke();
    }
    public void Dismiss() { if (!IsOpen) return; IsOpen = false; Gone = DateTime.Now; Hide(); Closed_?.Invoke(); }
    double fx, fy;
    /// <summary>Slides the keyboard, in screen pixels. It can't leave the screen. Called from the controller thread, like the pointer.</summary>
    public void Push(double dx, double dy)
    {
        if (!IsOpen || Handle == 0 || !Win32.GetWindowRect(Handle, out var r)) return; var m = Win32.MonitorRect(Handle); fx += dx * m.H; fy += dy * m.H; int x = (int)fx, y = (int)fy; if (x == 0 && y == 0) return; fx -= x; fy -= y;
        Win32.SetWindowPos(Handle, -1, Math.Clamp(r.L + x, m.L, Math.Max(m.L, m.R - r.W)), Math.Clamp(r.T + y, m.T, Math.Max(m.T, m.B - r.H)), 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    void Paint()
    {
        for (var r = 0; r < Rows.Length; r++)
            for (var c = 0; c < Rows[r].Length; c++)
            {
                var k = Rows[r][c]; var sel = r == row && c == col;
                var active = (k.Action == "shift" && shift) || (k.Action == "sym" && sym);
                labels[r][c].Text = sym ? k.Symbol : shift ? k.Upper : k.Lower;
                labels[r][c].Foreground = sel ? Rgb(16, 18, 26) : Rgb(236, 239, 247);
                cells[r][c].Background = sel ? Rgb(255, 184, 77) : active ? Rgb(92, 70, 36) : k.Action is null ? Rgb(38, 42, 60) : Rgb(29, 32, 47);
            }
    }

    static void Tap(ushort vk) => Win32.Tap(vk);
    static void Type(string text) => Win32.TypeText(text);
    static double Centre(int r, int c) => Rows[r].Take(c).Sum(k => k.Span) + Rows[r][c].Span / 2;
    public void Button(string b)
    {
        switch (b)
        {
            case "left": col = (col + Rows[row].Length - 1) % Rows[row].Length; break;
            case "right": col = (col + 1) % Rows[row].Length; break;
            case "up" or "down":
                var x = Centre(row, col);
                row = (row + (b == "up" ? Rows.Length - 1 : 1)) % Rows.Length;
                col = Enumerable.Range(0, Rows[row].Length).MinBy(c => Math.Abs(Centre(row, c) - x)); break;
            case "a": Press(); return;
            case "b": Dismiss(); return;
            case "x": Tap(0x08); return;
            case "y": Type(" "); return;
            case "lt": shift = !shift; break;
            case "rt": sym = !sym; break;
            case "lb": Tap(0x25); return;
            case "rb": Tap(0x27); return;
            case "menu": Tap(0x0D); Dismiss(); return;
        }
        Paint();
    }

    void Press()
    {
        var k = Rows[row][col];
        switch (k.Action)
        {
            case "back": Tap(0x08); break;
            case "shift": shift = !shift; break;
            case "sym": sym = !sym; break;
            case "left": Tap(0x25); break;
            case "right": Tap(0x27); break;
            case "esc": Tap(0x1B); break;
            case "enter": Tap(0x0D); Dismiss(); return;
            case " ": Type(" "); break;
            default: Type(sym ? k.Symbol : shift ? k.Upper : k.Lower); shift = false; break;
        }
        Paint();
    }
}
