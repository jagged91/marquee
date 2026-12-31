using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Universal.Native;

namespace Universal.Input;

/// <summary>
/// "Achievement unlocked", at the bottom center of whatever is being played. A round picture pops up, opens into a bar with
/// the name in it, and closes again. It never takes the controller or the keyboard away from the game.
/// </summary>
internal sealed class TrophyOverlay : OverlayWindow
{
    /// <summary>Rare is for ones that fewer than one in ten players have.</summary>
    internal sealed record Card(string Top, string Name, string? Pic, bool Rare, string? Side, Action? Sound);
    const double Tall = 92, Wide = 620;
    static readonly Color Amber = Color.FromRgb(255, 184, 77), Gold = Color.FromRgb(255, 224, 138);
    readonly Queue<Card> waiting = []; readonly DispatcherTimer timer = new(); bool busy;
    readonly Border bar = new() { Height = Tall, Width = Tall, CornerRadius = new(Tall / 2), Background = Rgb(17, 20, 31, 242), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new(1.5) };
    readonly Ellipse face = new() { Width = Tall - 16, Height = Tall - 16 }, ring = new() { Width = Tall - 8, Height = Tall - 8, StrokeThickness = 3 };
    readonly TextBlock star = new() { Text = "\uE734", FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Rgb(255, 184, 77) };
    readonly TextBlock top = new() { FontSize = 17, Foreground = Rgb(206, 211, 224) }, name = new() { FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = Rgb(255, 255, 255), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 1, 0, 0) }, side = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(18, 0, 30, 0) };
    readonly DockPanel words = new() { Margin = new(Tall + 8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; readonly ScaleTransform size = new(1, 1); readonly StackPanel lines = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Rectangle shine = new() { Width = 120, Height = Tall, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0, RenderTransform = new TranslateTransform(-140, 0) };
    public TrophyOverlay() : base(true)
    {
        Width = Wide + 60; Height = Tall + 60; lines.Children.Add(top); lines.Children.Add(name); DockPanel.SetDock(side, Dock.Right); words.Children.Add(side); words.Children.Add(lines);
        var disc = new Grid { Width = Tall, Height = Tall, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-1.5), Children = { star, face, ring } };
        shine.Fill = new LinearGradientBrush([new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(90, 255, 240, 200), .5), new(Color.FromArgb(0, 255, 255, 255), 1)], 0);
        bar.Child = new Grid { ClipToBounds = true, Children = { words, shine, disc } }; bar.RenderTransform = size; bar.RenderTransformOrigin = new(.5, .5); bar.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = .5 };
        Content = new Grid { Children = { bar } }; timer.Tick += (_, _) => { timer.Stop(); next?.Invoke(); };
    }
    Action? next; void After(double seconds, Action a) { next = a; timer.Stop(); timer.Interval = TimeSpan.FromSeconds(seconds); timer.Start(); }

    /// <summary>Several at once wait for each other.</summary>
    public void Add(Card c) { if (waiting.Count < 12) waiting.Enqueue(c); if (!busy) Next(); }
    void Next()
    {
        if (!waiting.TryDequeue(out var c)) { busy = false; Hide(); return; }
        busy = true; var hue = new SolidColorBrush(c.Rare ? Gold : Amber); hue.Freeze(); top.Text = c.Top; name.Text = c.Name; side.Text = c.Side ?? ""; side.Visibility = c.Side is null ? Visibility.Collapsed : Visibility.Visible; side.Foreground = hue; top.Foreground = c.Rare ? hue : Rgb(206, 211, 224); star.Foreground = hue; ring.Stroke = hue; bar.BorderBrush = new SolidColorBrush(c.Rare ? Gold : Colors.White) { Opacity = c.Rare ? .55 : .14 };
        face.Fill = Picture(c.Pic); star.Visibility = face.Fill is null ? Visibility.Visible : Visibility.Hidden;
        lines.MaxWidth = Wide - Tall - 8 - (c.Side is null ? 34 : 130); lines.Margin = new(0, 0, c.Side is null ? 34 : 0, 0); bar.BeginAnimation(WidthProperty, null); bar.Width = Wide; words.BeginAnimation(OpacityProperty, null); words.Opacity = 0; if (SystemParameters.ClientAreaAnimation) { size.BeginAnimation(ScaleTransform.ScaleXProperty, null); size.BeginAnimation(ScaleTransform.ScaleYProperty, null); size.ScaleX = size.ScaleY = 0; } Show(); Place();
        words.Measure(new(double.PositiveInfinity, Tall)); var wide = Math.Clamp(Math.Ceiling(words.DesiredSize.Width) + 6, 300, Wide); words.InvalidateMeasure(); bar.Width = Tall; c.Sound?.Invoke(); // measured once it is on its screen, as text comes out a little wider or narrower on each
        if (!SystemParameters.ClientAreaAnimation) { size.BeginAnimation(ScaleTransform.ScaleXProperty, null); size.BeginAnimation(ScaleTransform.ScaleYProperty, null); size.ScaleX = size.ScaleY = 1; bar.Width = wide; words.Opacity = 1; After(5.5, Next); return; }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var pop = new DoubleAnimation(0, 1, Ms(420)) { EasingFunction = new BackEase { Amplitude = .5, EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, pop); size.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        bar.BeginAnimation(WidthProperty, new DoubleAnimation(Tall, wide, Ms(480)) { BeginTime = Ms(620).TimeSpan, EasingFunction = ease }); words.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(260)) { BeginTime = Ms(900).TimeSpan });
        if (c.Rare) { var glow = new DoubleAnimationUsingKeyFrames { BeginTime = Ms(1250).TimeSpan, KeyFrames = { new DiscreteDoubleKeyFrame(1, TimeSpan.Zero), new DiscreteDoubleKeyFrame(0, Ms(1100).TimeSpan) } }; shine.BeginAnimation(OpacityProperty, glow); shine.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Tall / 2, wide - 150, Ms(1000)) { BeginTime = Ms(1250).TimeSpan }); }
        After(6, () =>
        {
            words.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, Ms(160))); bar.BeginAnimation(WidthProperty, new DoubleAnimation(wide, Tall, Ms(360)) { BeginTime = Ms(100).TimeSpan, EasingFunction = ease });
            var off = new DoubleAnimation(1, 0, Ms(240)) { BeginTime = Ms(500).TimeSpan }; size.BeginAnimation(ScaleTransform.ScaleXProperty, off); size.BeginAnimation(ScaleTransform.ScaleYProperty, off); After(1, Next);
        });
    }
    static Duration Ms(double n) => TimeSpan.FromMilliseconds(n);
    /// <summary>On the screen the game is on, whichever that is and however Windows scales it.</summary>
    void Place()
    {
        var m = Win32.MonitorRect(Win32.GetForegroundWindow()); Win32.SetWindowPos(Handle, -1, (m.L + m.R) / 2, (m.T + m.B) / 2, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE); UpdateLayout(); // first over there, so the size is right for it
        if (!Win32.GetWindowRect(Handle, out var r)) return; Win32.SetWindowPos(Handle, -1, (m.L + m.R - (r.R - r.L)) / 2, m.B - (r.B - r.T) - (m.B - m.T) / 40, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }
    static ImageBrush? Picture(string? file)
    {
        if (file is null) return null;
        try { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.UriSource = new(file); i.EndInit(); i.Freeze(); return new(i) { Stretch = Stretch.UniformToFill }; } catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException) { return null; }
    }

    // ---------- the sound ----------
    static readonly Dictionary<(bool, int), byte[]> made = []; static System.Media.SoundPlayer? player;
    /// <summary>Three rising notes like small bells, and a fourth for a rare one. Made here, so there's no recording to ship.</summary>
    public static void Chime(bool rare, double volume)
    {
        var v = (int)Math.Clamp(volume * 100, 0, 100); if (v == 0) return; if (!made.TryGetValue((rare, v), out var wav)) made[(rare, v)] = wav = Bells(rare ? [659.3, 830.6, 987.8, 1318.5] : [587.3, 740, 1174.7], v / 100.0);
        try { player?.Dispose(); player = new(new MemoryStream(wav)); player.Play(); } catch (InvalidOperationException) { }
    }
    internal static byte[] Bells(double[] notes, double volume)
    {
        const int rate = 44100; const double gap = .105; var n = (int)(rate * (gap * notes.Length + 1.1)); var s = new double[n];
        for (var k = 0; k < notes.Length; k++) for (var i = (int)(k * gap * rate); i < n; i++) { var t = i / (double)rate - k * gap; var rise = Math.Min(1, t / .004); s[i] += rise * (Math.Sin(2 * Math.PI * notes[k] * t) * Math.Exp(-t * 4.5) + .28 * Math.Sin(2 * Math.PI * notes[k] * 2.76 * t) * Math.Exp(-t * 11)); }
        var top = s.Max(Math.Abs); using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        for (var i = 0; i < n; i++) w.Write((short)(s[i] / top * volume * .42 * short.MaxValue * Math.Min(1, (n - i) / (rate * .05)))); w.Flush(); return ms.ToArray();
    }
}
