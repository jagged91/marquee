using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

namespace Summa.Setup;

internal static class Program
{
    /// <summary>/quiet shows nothing and answers with 0 or 1. /dir= says where, /nodesktop leaves out that shortcut, /data also deletes settings and saves.</summary>
    [STAThread]
    static int Main(string[] args)
    {
        bool Has(string n) => args.Any(a => a.TrimStart('/', '-').Equals(n, StringComparison.OrdinalIgnoreCase));
        string? Get(string n) => args.Select(a => a.TrimStart('/', '-')).FirstOrDefault(a => a.StartsWith(n + "=", StringComparison.OrdinalIgnoreCase))?.Substring(n.Length + 1).Trim('"');
        var install = Work.Payload != null; var here = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); var dir = Get("dir");
        // A program can't delete itself, so removing is done by a copy of it in the temp folder.
        if (!install && dir is null)
        {
            var away = Path.Combine(Path.GetTempPath(), "summa-remove-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(away); var copy = Path.Combine(away, "Uninstall.exe"); File.Copy(Assembly.GetExecutingAssembly().Location, copy);
            var p = Process.Start(new ProcessStartInfo(copy, $"\"/dir={here}\" {string.Join(" ", args)}") { UseShellExecute = false, WorkingDirectory = away }); if (!Has("quiet")) return 0; p.WaitForExit(); return p.ExitCode;
        }
        dir = install ? Work.Into(dir ?? Work.Installed ?? Work.Usual) : Path.GetFullPath(dir!).TrimEnd('\\'); var code = 0;
        try
        {
            if (!Has("quiet")) return code = new Application().Run(new Face(install, dir));
            if (install) Work.Install(dir, !Has("nodesktop"), _ => { }); else Work.Remove(dir, Has("data"), _ => { });
        }
        catch (Exception e) { code = 1; if (Get("log") is { } log) File.WriteAllText(log, e.ToString()); }
        finally { if (!install) Vanish(here); }
        return code;
    }
    /// <summary>The copy in the temp folder goes once it has closed.</summary>
    static void Vanish(string here)
    {
        if (!Path.GetFileName(here).StartsWith("summa-remove-") || !here.StartsWith(Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & rd /s /q \"{here}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }
}

/// <summary>The languages Summa speaks, in the order of words.txt.</summary>
internal static class Words
{
    static readonly string[] Order = ["en", "es", "de", "fr", "pt", "it", "pl", "ru", "zh"]; static readonly Dictionary<string, string> here = Load(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    static Dictionary<string, string> Load(string lang)
    {
        var at = Math.Max(0, Array.IndexOf(Order, Environment.GetEnvironmentVariable("SUMMA_TEST_LANG") ?? lang)); using var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("words")!);
        return r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r').Split('|')).Where(l => l.Length == Order.Length).ToDictionary(l => l[0], l => l[at]);
    }
    public static string Say(string s) => here.TryGetValue(s, out var t) ? t : s;
}

/// <summary>One window, one question at a time.</summary>
internal sealed class Face : Window
{
    readonly bool install; string dir; readonly StackPanel body = new() { VerticalAlignment = VerticalAlignment.Center }; readonly StackPanel foot = new() { Orientation = Orientation.Horizontal }; bool busy, desktop = true, data;
    static readonly Brush Ink = B("#000000"), Text = B("#ffffff"), Dim = B("#b9bcc4"), Lamp = B("#ffffff"), Plate = B("#1c1e23"); static Brush B(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }
    static string Say(string s) => Words.Say(s);

    public Face(bool install, string dir)
    {
        this.install = install; this.dir = dir; Title = Say(install ? "Summa setup" : "Remove Summa"); Width = 760; Height = 500; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new RadialGradientBrush(((SolidColorBrush)B("#23262d")).Color, ((SolidColorBrush)Ink).Color) { GradientOrigin = new(.95, 0), Center = new(.95, 0), RadiusX = .75, RadiusY = .9 }; Foreground = Text; FontFamily = new("Segoe UI Variable Display, Segoe UI"); FontSize = 15; UseLayoutRounding = true;
        Icon = new BitmapImage(new Uri("pack://application:,,,/summa.ico"));
        var g = new Grid { Margin = new(44, 32, 44, 32) }; g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new()); g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var head = new StackPanel { Orientation = Orientation.Horizontal }; head.Children.Add(new Image { Source = Big(), Width = 36, Height = 36, Margin = new(0, 0, 12, 0) }); head.Children.Add(new TextBlock { Text = "S\u200AU\u200AM\u200AM\u200AA", FontSize = 22, FontWeight = FontWeights.Light, VerticalAlignment = VerticalAlignment.Center });
        g.Children.Add(head); Grid.SetRow(body, 1); g.Children.Add(body); Grid.SetRow(foot, 2); g.Children.Add(foot); Content = g;
        Closing += (_, e) => e.Cancel = busy; KeyDown += (_, e) => { if (e.Key == Key.Escape && !busy) Close(); };
        SourceInitialized += (_, _) => { var on = 1; try { DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, 4); } catch (EntryPointNotFoundException) { } };
        if (install) Ask(); else AskRemove();
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    static BitmapSource Big() => BitmapDecoder.Create(new Uri("pack://application:,,,/summa.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(f => f.PixelWidth).First();

    // ---------- pieces ----------
    void Page(string title, params UIElement?[] what) { body.Children.Clear(); foot.Children.Clear(); body.Children.Add(new TextBlock { Text = Say(title), FontSize = 32, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) }); foreach (var w in what) if (w != null) body.Children.Add(w); }
    static TextBlock Line(string s, bool dim = true) => new() { Text = s, Foreground = dim ? Dim : Text, TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new(0, 0, 0, 10) };
    void Do(string name, Action go, bool main = false)
    {
        var b = new Button { Content = Say(name), IsDefault = main, MinWidth = 130, Height = 44, Margin = new(0, 0, 12, 0), Padding = new(22, 0, 22, 0), FontSize = 15, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Cursor = Cursors.Hand, Foreground = main ? B("#000000") : Text, Background = main ? Lamp : Plate, Template = Round(), FocusVisualStyle = null };
        b.Click += (_, _) => go(); foot.Children.Add(b); if (main) Dispatcher.BeginInvoke(new Action(() => b.Focus()));
    }
    static ControlTemplate Round()
    {
        var edge = new FrameworkElementFactory(typeof(Border), "edge"); edge.SetValue(Border.CornerRadiusProperty, new CornerRadius(22)); edge.SetValue(Border.BorderThicknessProperty, new Thickness(3)); edge.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        edge.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }); edge.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var c = new FrameworkElementFactory(typeof(ContentPresenter)); c.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center); c.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); edge.AppendChild(c);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = edge }; foreach (var p in new[] { IsKeyboardFocusedProperty, IsMouseOverProperty }) { var on = new Trigger { Property = p, Value = true }; on.Setters.Add(new Setter(Border.BorderBrushProperty, Text, "edge")); t.Triggers.Add(on); }
        return t;
    }
    static CheckBox Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = Say(text), TextWrapping = TextWrapping.Wrap, Margin = new(6, 0, 0, 0) }, IsChecked = on, Foreground = Text, Margin = new(0, 8, 0, 6), VerticalContentAlignment = VerticalAlignment.Center }; c.Click += (_, _) => set(c.IsChecked == true); return c;
    }

    // ---------- installing ----------
    void Ask()
    {
        var again = Work.Installed == dir; var where = Line(dir, false); where.TextTrimming = TextTrimming.CharacterEllipsis;
        Page(again ? "Update Summa" : "Install Summa", Line(Say(again ? "Your library, settings and saves stay as they are." : "Play everything. A full games console, running on your PC. It's installed just for you, without administrator rights.")), Line(Say("Folder")), where, Check("Put a shortcut on the desktop", desktop, v => desktop = v));
        Do(again ? "Update" : "Install", () => Go(() => Work.Install(dir, desktop, Show), Done, Ask), true);
        if (!again) Do("Choose another folder", () => { using var p = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Path.GetDirectoryName(dir), ShowNewFolderButton = true }; if (p.ShowDialog() == System.Windows.Forms.DialogResult.OK) { dir = Work.Into(p.SelectedPath); Ask(); } });
        Do("Cancel", Close);
    }
    void Done()
    {
        Page("Summa is ready", Line(Say("It's in the Start menu. The first start walks you through your stores, accounts and games.")), Work.HasWebView ? null : Line(Say("Summa also needs Microsoft's WebView2, which is missing on this PC."), false));
        if (!Work.HasWebView) Do("Get WebView2", () => Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/"));
        Do("Open Summa", () => { Process.Start(new ProcessStartInfo(Path.Combine(dir, "Summa.exe")) { WorkingDirectory = dir }); Close(); }, true); Do("Close", Close);
    }

    // ---------- removing ----------
    void AskRemove()
    {
        var d = Work.Data;
        Page("Remove Summa?", Line(Say("Your games in Steam and other stores stay where they are.")), d.Length == 0 ? null : Check("Also delete Summa's own data: settings, library, emulators with their saves, and games Summa installed", data, v => data = v), d.Length == 0 ? null : Line(string.Join("\n", d)));
        Do("Remove", () => Go(() => Work.Remove(dir, data, Show), () => { Page("Summa is gone", Line(Say(data || d.Length == 0 ? "Nothing of it is left on this PC." : "Your settings, library and saves are still there if you install it again."))); Do("Close", Close, true); }, AskRemove)); Do("Cancel", Close, true);
    }

    // ---------- working ----------
    readonly ProgressBar bar = new() { Height = 8, Maximum = 1, Foreground = Lamp, Background = Plate, BorderThickness = new(0), Margin = new(0, 12, 0, 0) };
    void Show(double part) => Dispatcher.BeginInvoke(new Action(() => bar.Value = part));
    async void Go(Action work, Action done, Action again)
    {
        busy = true; bar.Value = 0; Page(install ? "Installing" : "Removing", bar);
        try { await Task.Run(() => OnSta(work)); busy = false; done(); }
        catch (Exception e) { busy = false; Page("That didn't work", Line(e is Trouble ? Say(e.Message) : e.Message, false), Line(Say(install ? "Nothing was changed." : "Some of it may still be there."))); Do("Try again", again, true); Do("Close", Close); }
    }
    /// <summary>Shortcuts are made by a part of Windows that wants a thread of this kind.</summary>
    static void OnSta(Action work) { Exception? bad = null; var t = new Thread(() => { try { work(); } catch (Exception e) { bad = e; } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); if (bad != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bad).Throw(); }
}
