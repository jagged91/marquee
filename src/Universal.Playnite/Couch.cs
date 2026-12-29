using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace Universal.Playnite
{
    /// <summary>
    /// Extensions draw windows for a desk. This makes them fill the screen at a size that reads from a sofa, and moves through them with a controller.
    /// Universal sends the buttons while one of these windows is in front.
    /// </summary>
    static class Couch
    {
        static readonly ControlTemplate Frame = (ControlTemplate)XamlReader.Parse(@"<ControlTemplate TargetType=""Window"" xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"">
  <Border Background=""{TemplateBinding Background}""><AdornerDecorator><DockPanel x:Name=""PART_Couch"" Margin=""28,20"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <DockPanel DockPanel.Dock=""Top"" Margin=""0,0,0,14""><TextBlock x:Name=""PART_Hint"" DockPanel.Dock=""Right"" Foreground=""{TemplateBinding Foreground}"" Opacity=""0.75"" FontSize=""14"" VerticalAlignment=""Center"" Margin=""20,0,0,0"" />
      <TextBlock Text=""{TemplateBinding Title}"" Foreground=""{TemplateBinding Foreground}"" FontSize=""22"" FontWeight=""SemiBold"" TextTrimming=""CharacterEllipsis"" /></DockPanel>
    <ContentPresenter /></DockPanel></AdornerDecorator></Border></ControlTemplate>");
        /// <summary>Web pages keep the pointer, since a page can't be walked through like this.</summary>
        static bool Page(Window w) => w.Content is WebView2;

        public static void Watch()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                if (!(s is Window w) || !w.ShowInTaskbar && w.Owner == null || w.Left < -30000) return; var page = Page(w); if (!page) Dress(w);
                Program.Say("window", new { hwnd = new WindowInteropHelper(w).Handle.ToString(), pad = !page });
            }));
            EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => { if (ReferenceEquals(s, e.NewFocus)) Mark(s as UIElement); }), true);
        }
        static void Dress(Window w)
        {
            if (DependencyPropertyHelper.GetValueSource(w, Control.BackgroundProperty).BaseValueSource <= BaseValueSource.DefaultStyle) { w.SetResourceReference(Control.BackgroundProperty, "WindowBackgourndBrush"); w.SetResourceReference(Control.ForegroundProperty, "TextBrush"); }
            w.SizeToContent = SizeToContent.Manual; w.MaxWidth = w.MaxHeight = double.PositiveInfinity; w.WindowState = WindowState.Normal; if (!w.AllowsTransparency) w.WindowStyle = WindowStyle.None; w.ResizeMode = ResizeMode.NoResize; w.WindowState = WindowState.Maximized;
            w.Template = Frame; w.ApplyTemplate(); if (w.Template.FindName("PART_Couch", w) is FrameworkElement f) { var k = Math.Max(1, SystemParameters.PrimaryScreenHeight / 720); f.LayoutTransform = new ScaleTransform(k, k); }
            if (w.Template.FindName("PART_Hint", w) is TextBlock h) h.Text = "A  " + Texts.Get("LOCSelectLabel") + "     B  " + Texts.Get("LOCBackLabel");
            w.Dispatcher.BeginInvoke(new Action(() => { if (!(Keyboard.FocusedElement is DependencyObject d) || d is Window || !Targets(w).Contains(d)) First(w)?.Focus(); }), DispatcherPriority.Background);
        }

        // ---------- the highlight ----------
        sealed class Ring : Adorner
        {
            public Ring(UIElement e) : base(e) { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext c) { var r = new Rect(AdornedElement.RenderSize); r.Inflate(-0.5, -0.5); c.DrawRoundedRectangle(null, new Pen(Brushes.White, 2.5), r, 5, 5); }
        }
        static Ring ring;
        static void Mark(UIElement e)
        {
            if (ring != null) { (VisualTreeHelper.GetParent(ring) as AdornerLayer)?.Remove(ring); ring = null; }
            if (e == null || e is Window || !Is(e) || !(AdornerLayer.GetAdornerLayer(e) is AdornerLayer l)) return; l.Add(ring = new Ring(e)); (e as FrameworkElement)?.BringIntoView();
        }

        // ---------- finding a way around ----------
        static bool Is(DependencyObject d) => d is ButtonBase && !(d is RepeatButton) || d is TextBoxBase t && !t.IsReadOnly || d is PasswordBox || d is ComboBox || d is Slider || d is ListBoxItem || d is TabItem || d is TreeViewItem || d is MenuItem;
        static bool Whole(DependencyObject d) => d is ButtonBase || d is TextBoxBase || d is PasswordBox || d is ComboBox || d is Slider;
        static IEnumerable<DependencyObject> Below(DependencyObject d, Func<DependencyObject, bool> stop)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); if (c is UIElement u && !u.IsVisible) continue; yield return c; if (!stop(c)) foreach (var x in Below(c, stop)) yield return x; }
        }
        static List<UIElement> Targets(DependencyObject root) => Below(root, Whole).OfType<UIElement>().Where(e => Is(e) && e.IsEnabled && e.Focusable && e.RenderSize.Width > 1 && e.RenderSize.Height > 1).ToList();
        /// <summary>The topmost one. The order in which a window was put together says nothing about where things are.</summary>
        static UIElement First(DependencyObject root) => Targets(root).OrderBy(e => { var p = e.TransformToAncestor((Visual)root).Transform(new Point()); return Math.Round(p.Y / 8) * 10000 + p.X; }).FirstOrDefault();
        static DependencyObject Up(DependencyObject d) => d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        static T Above<T>(DependencyObject d) where T : DependencyObject { for (d = d == null ? null : Up(d); d != null; d = Up(d)) if (d is T t) return t; return null; }
        static DependencyObject Top(DependencyObject d) { for (var u = Up(d); u != null; u = Up(d)) d = u; return d; }
        static bool Within(DependencyObject d, DependencyObject of) { for (; d != null; d = Up(d)) if (d == of) return true; return false; }

        static UIElement Next(UIElement from, DependencyObject root, string way)
        {
            Rect At(UIElement e) => e.TransformToAncestor((Visual)root).TransformBounds(new Rect(e.RenderSize)); var a = At(from); var all = Targets(root).Where(e => e != from).ToList();
            UIElement Best(IEnumerable<UIElement> l)
            {
                UIElement best = null; var least = double.MaxValue; var flat = way == "left" || way == "right";
                foreach (var e in l)
                {
                    var b = At(e); double ahead, aside;
                    // A list row holding buttons overlaps them, so what counts is where the leading edges and centres are.
                    if (flat) { ahead = way == "right" ? b.Left - a.Right : a.Left - b.Right; aside = Math.Max(0, Math.Max(b.Top - a.Bottom, a.Top - b.Bottom)); if (ahead < -2 && !(way == "right" ? Within(e, from) : Within(from, e))) continue; if (aside > 4 && ahead < aside) continue; }
                    else { ahead = way == "down" ? b.Top - a.Bottom : a.Top - b.Bottom; aside = Math.Max(0, Math.Max(b.Left - a.Right, a.Left - b.Right)); if (ahead < -2) continue; }
                    var score = Math.Max(0, ahead) + 2 * aside + 0.05 * Math.Abs(flat ? b.Top - a.Top : b.Left - a.Left); if (score < least) { least = score; best = e; }
                }
                return best;
            }
            // Rows scrolled out of sight come before whatever sits outside the list.
            for (var v = Above<ScrollViewer>(from); v != null; v = Above<ScrollViewer>(v)) if (Best(all.Where(e => Within(e, v))) is UIElement near) return near;
            return Best(all);
        }

        // ---------- buttons ----------
        public static void Press(string b, string text)
        {
            var w = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive) ?? Application.Current.Windows.OfType<Window>().LastOrDefault(x => x.IsVisible && x.WindowState != WindowState.Minimized && x.Left > -30000); if (w == null) return;
            if (menus.Count > 0 && InMenu(b)) return;
            var on = Keyboard.FocusedElement as UIElement; var root = on == null ? w : Top(on); if (root is Window && root != w) { on = null; root = w; }
            var known = on != null && Is(on);
            switch (b)
            {
                case "up": case "down": case "left": case "right":
                    if (on is Slider s && (b == "left" || b == "right")) { s.Value += (b == "left" ? -1 : 1) * (s.TickFrequency > 0 && s.IsSnapToTickEnabled ? s.TickFrequency : Math.Max(s.SmallChange, (s.Maximum - s.Minimum) / 50)); return; }
                    var to = known ? Next(on, root, b) : First(root); if (to != null) to.Focus(); else if (b == "up" || b == "down") Scroll(w, on, b == "up" ? 120 : -120); return;
                case "a": if (known) Choose(on); else First(root)?.Focus(); return;
                case "b": Leave(w, on, root); return;
                case "x": for (DependencyObject d = on; d != null; d = Up(d)) if ((d as FrameworkElement)?.ContextMenu is ContextMenu m) { m.PlacementTarget = (UIElement)d; m.Placement = PlacementMode.Bottom; m.IsOpen = true; menus.Clear(); Enter(m); return; } return;
                case "y": if (on is TextBoxBase || on is PasswordBox) Program.Say("keys", true); return;
                case "lb": case "rb":
                    if (Below(w, x => false).OfType<TabControl>().FirstOrDefault(x => x.Items.Count > 1) is TabControl t) { t.SelectedIndex = (t.SelectedIndex + (b == "lb" ? t.Items.Count - 1 : 1)) % t.Items.Count; (t.ItemContainerGenerator.ContainerFromIndex(t.SelectedIndex) as UIElement)?.Focus(); }
                    return;
                case "type": if (on != null) TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, on, text)); return;
                case "key": Key(on, text); return;
                case "scrollup": Scroll(w, on, 60); return;
                case "scrolldown": Scroll(w, on, -60); return;
            }
        }
        // Menus are kept track of here rather than by keyboard focus, which doesn't always follow into them.
        static readonly Stack<KeyValuePair<ItemsControl, int>> menus = new Stack<KeyValuePair<ItemsControl, int>>();
        static List<MenuItem> Items(ItemsControl m) => Enumerable.Range(0, m.Items.Count).Select(i => m.ItemContainerGenerator.ContainerFromIndex(i) as MenuItem).Where(i => i != null && i.IsEnabled && i.Visibility == Visibility.Visible).ToList();
        static void Enter(ItemsControl m) { menus.Push(new KeyValuePair<ItemsControl, int>(m, 0)); m.Dispatcher.BeginInvoke(new Action(() => Items(m).FirstOrDefault()?.Focus()), DispatcherPriority.Background); }
        static bool Open(ItemsControl m) => m is ContextMenu c ? c.IsOpen : m is MenuItem i && i.IsSubmenuOpen;
        static bool InMenu(string b)
        {
            while (menus.Count > 0 && !Open(menus.Peek().Key)) menus.Pop(); if (menus.Count == 0) return false; var now = menus.Peek(); var l = Items(now.Key); var at = Math.Min(now.Value, l.Count - 1);
            void Back() { var m = menus.Pop().Key; if (m is ContextMenu c) c.IsOpen = false; else { ((MenuItem)m).IsSubmenuOpen = false; m.Focus(); } }
            if (b == "b" || b == "x" || b == "left" && menus.Count > 1) Back();
            else if (l.Count > 0 && (b == "up" || b == "down")) { at = (at + (b == "up" ? l.Count - 1 : 1)) % l.Count; menus.Pop(); menus.Push(new KeyValuePair<ItemsControl, int>(now.Key, at)); l[at].Focus(); }
            else if (l.Count > 0 && (b == "a" || b == "right" && l[at].HasItems))
            {
                if (l[at].HasItems) { l[at].IsSubmenuOpen = true; Enter(l[at]); } else { while (menus.Count > 0) Back(); Click(l[at], "OnClick"); }
            }
            return true;
        }
        static void Key(UIElement on, string code)
        {
            if (on == null) return; var edit = code == "8" ? EditingCommands.Backspace : code == "37" ? EditingCommands.MoveLeftByCharacter : code == "39" ? EditingCommands.MoveRightByCharacter : null; if (edit != null) { edit.Execute(null, on); return; }
            var key = KeyInterop.KeyFromVirtualKey(int.Parse(code)); foreach (var r in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent, Keyboard.KeyUpEvent }) on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), Environment.TickCount, key) { RoutedEvent = r });
        }
        static void Click(object o, string how, params object[] a) => o.GetType().GetMethod(how, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, a.Select(x => x.GetType()).ToArray(), null)?.Invoke(o, a);
        static void Choose(UIElement e)
        {
            switch (e)
            {
                case ButtonBase b: Click(b, "OnClick"); break;
                case TextBoxBase _: case PasswordBox _: Program.Say("keys", true); break;
                case ComboBox c:
                    c.IsDropDownOpen = true; c.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (c.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, c.SelectedIndex)) is UIElement i && i.Focusable && i.IsVisible && !Below(i, x => false).Any(x => x is ToggleButton)) i.Focus();
                        else if (c.Template?.FindName("PART_Popup", c) is Popup p && p.Child != null) Targets(p.Child).FirstOrDefault()?.Focus();
                    }), DispatcherPriority.Background); break;
                case ComboBoxItem i: if (ItemsControl.ItemsControlFromItemContainer(i) is ComboBox of) { of.SelectedItem = of.ItemContainerGenerator.ItemFromContainer(i); of.IsDropDownOpen = false; of.Focus(); } break;
                case ListBoxItem l: if (l.IsSelected) l.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent }); else l.IsSelected = true; break;
                case TabItem t: t.IsSelected = true; break;
                case TreeViewItem t: t.IsSelected = true; if (t.HasItems) t.IsExpanded = !t.IsExpanded; break;
                case MenuItem m: if (m.HasItems) { m.IsSubmenuOpen = true; m.Dispatcher.BeginInvoke(new Action(() => (m.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus()), DispatcherPriority.Background); } else { var menu = Above<ContextMenu>(m) ?? ItemsControl.ItemsControlFromItemContainer(m) as ContextMenu; Click(m, "OnClick"); if (menu != null) menu.IsOpen = false; } break;
            }
        }
        /// <summary>Back closes the innermost thing that's open: a list, a menu, then the window.</summary>
        static void Leave(Window w, UIElement on, DependencyObject root)
        {
            if (Below(w, x => false).OfType<ComboBox>().FirstOrDefault(c => c.IsDropDownOpen) is ComboBox open) { open.IsDropDownOpen = false; open.Focus(); return; }
            if (!(root is Window)) { if ((root as FrameworkElement)?.Parent is Popup p) { p.IsOpen = false; w.Focus(); return; } if (on is ContextMenu c || (c = Above<ContextMenu>(on)) != null) { c.IsOpen = false; return; } }
            w.Close();
        }
        static void Scroll(Window w, UIElement on, int by)
        {
            var can = Below(w, x => false).OfType<FrameworkElement>().Where(e => e is ScrollViewer v ? v.ScrollableHeight > 0 : Html(e.GetType())).ToList(); if (can.Count == 0) return;
            FrameworkElement at = null; if (on != null) for (var v = Above<ScrollViewer>(on); v != null && at == null; v = Above<ScrollViewer>(v)) if (v.ScrollableHeight > 0) at = v;
            at = at ?? can.OrderByDescending(e => e.ActualWidth * e.ActualHeight).First(); if (at is ScrollViewer s) s.ScrollToVerticalOffset(s.VerticalOffset - by); else at.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, by) { RoutedEvent = UIElement.MouseWheelEvent });
        }
        static bool Html(Type t) { for (; t != null; t = t.BaseType) if (t.Name == "HtmlPanel") return true; return false; }
    }
}
