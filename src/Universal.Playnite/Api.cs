using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Universal.Playnite
{
    /// <summary>The parts of Playnite an extension can ask for. What has no meaning on a couch does nothing.</summary>
    class Api : IPlayniteAPI, IPlaynitePathsAPI, IPlayniteInfoAPI, INotificationsAPI, IResourceProvider, IUriHandlerAPI, IPlayniteSettingsAPI, IAddons, IEmulationAPI, IMainViewAPI, IFullscreenSettingsAPI, ICompletionStatusSettignsApi
    {
        readonly Host host; readonly string data;
        public Api(Host h, string dir, string language) { host = h; data = dir; Language = language; Dialogs = new Dialogs(); WebViews = new WebViews(Path.Combine(dir, "web")); }
        public IMainViewAPI MainView => this; public IGameDatabaseAPI Database => host.Db; public IDialogsFactory Dialogs { get; } public IPlaynitePathsAPI Paths => this; public INotificationsAPI Notifications => this; public IPlayniteInfoAPI ApplicationInfo => this; public IWebViewFactory WebViews { get; } public IResourceProvider Resources => this; public IUriHandlerAPI UriHandler => this; public IPlayniteSettingsAPI ApplicationSettings => this; public IAddons Addons => this; public IEmulationAPI Emulation => this;
        public string ExpandGameVariables(Game g, string s) => ExpandGameVariables(g, s, null);
        public string ExpandGameVariables(Game g, string s, string emu)
        {
            if (string.IsNullOrEmpty(s)) return s; var rom = g.Roms?.FirstOrDefault()?.Path; var dir = g.InstallDirectory;
            foreach (var kv in new Dictionary<string, string> { ["{InstallDir}"] = dir, ["{InstallDirName}"] = dir == null ? null : Path.GetFileName(dir.TrimEnd('\\')), ["{ImagePath}"] = rom, ["{ImageName}"] = rom == null ? null : Path.GetFileName(rom), ["{ImageNameNoExt}"] = rom == null ? null : Path.GetFileNameWithoutExtension(rom), ["{Name}"] = g.Name, ["{GameId}"] = g.GameId, ["{DatabaseId}"] = g.Id.ToString(), ["{PluginId}"] = g.PluginId.ToString(), ["{PlayniteDir}"] = ApplicationPath, ["{EmulatorDir}"] = emu }) s = s.Replace(kv.Key, kv.Value ?? ""); return s;
        }
        public GameAction ExpandGameVariables(Game g, GameAction a) { a = a.GetCopy(); a.Path = ExpandGameVariables(g, a.Path); a.Arguments = ExpandGameVariables(g, a.Arguments); a.WorkingDir = ExpandGameVariables(g, a.WorkingDir); return a; }
        public void StartGame(Guid id) => Program.Say("play", new { id = Universal.Playnite.Database.ToId(id) }); public void StartGameAction(Guid id, GameAction a) => StartGame(id); public void InstallGame(Guid id) => Program.Say("show", new { id = Universal.Playnite.Database.ToId(id) }); public void UninstallGame(Guid id) => InstallGame(id);
        public readonly Dictionary<Plugin, List<string>> Panels = new Dictionary<Plugin, List<string>>(); public void AddCustomElementSupport(Plugin p, AddCustomElementSupportArgs a) { if (a?.ElementList != null) lock (Panels) Panels[p] = a.ElementList.Distinct().ToList(); } public void AddSettingsSupport(Plugin p, AddSettingsSupportArgs a) { } public void AddConvertersSupport(Plugin p, AddConvertersSupportArgs a) { } public List<GamepadController> GetConnectedControllers() => new List<GamepadController>(); public IReadOnlyList<IGamepad> GetConnectedControllers2() => new List<IGamepad>();
        // paths and information
        public bool IsPortable => false; public string ApplicationPath => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); public string ConfigurationPath => data; public string ExtensionsDataPath => Path.Combine(data, "ExtensionsData");
        public Version ApplicationVersion => new Version(10, 40); public ApplicationMode Mode => ApplicationMode.Desktop; public bool InOfflineMode => false; public bool IsDebugBuild => false; public bool ThrowAllErrors => false;
        // notifications
        public ObservableCollection<NotificationMessage> Messages { get; } = new ObservableCollection<NotificationMessage>(); public int Count => Messages.Count;
        public void Add(NotificationMessage m) { Program.OnUi(() => { Remove(m.Id); Messages.Add(m); }); Program.Say("note", new { title = m.Text, bad = m.Type == NotificationType.Error }); } public void Add(string id, string text, NotificationType type) => Add(new NotificationMessage(id, text, type));
        public void Remove(string id) => Program.OnUi(() => { foreach (var m in Messages.Where(x => x.Id == id).ToList()) Messages.Remove(m); }); public void RemoveAll() => Program.OnUi(() => Messages.Clear());
        // texts
        public string GetString(string key) => Texts.Get(key); public object GetResource(string key) => Program.OnUi(() => Application.Current.TryFindResource(key));
        public void RegisterSource(string s, Action<PlayniteUriEventArgs> h) { } public void RemoveSource(string s) { }
        // settings
        public int Version => 1; public int GridItemWidthRatio => 2; public int GridItemHeightRatio => 3; public bool FirstTimeWizardComplete => true; public bool DisableHwAcceleration => false; public bool AsyncImageLoading => true; public bool DownloadMetadataOnImport => true; public bool StartInFullscreen => true; public string DatabasePath => host.Db.DatabasePath; public bool MinimizeToTray => false; public bool CloseToTray => false; public bool EnableTray => false; public string Language { get; } public bool UpdateLibStartup => true; public string DesktopTheme => ""; public string FullscreenTheme => ""; public bool StartMinimized => false; public bool StartOnBoot => false; public bool ForcePlayTimeSync => false;
        public PlaytimeImportMode PlaytimeImportMode => PlaytimeImportMode.NewImportsOnly; public string FontFamilyName => "Segoe UI"; public bool DiscordPresenceEnabled => false; public AgeRatingOrg AgeRatingOrgPriority => AgeRatingOrg.PEGI; public bool SidebarVisible => false; public Dock SidebarPosition => Dock.Left; public IFullscreenSettingsAPI Fullscreen => this; public ICompletionStatusSettignsApi CompletionStatus => this; public bool GetGameExcludedFromImport(string id, Guid lib) => false;
        public bool IsMusicMuted { get; set; } public bool SwapConfirmCancelButtons => false; public bool SwapStartDetailsAction => false; public bool GuideButtonFocus => false; public Guid DefaultStatus => Guid.Empty; public Guid PlayedStatus => Guid.Empty;
        public List<string> DisabledAddons => new List<string>(); List<string> IAddons.Addons => host.Plugins.Select(p => p.Id.ToString()).ToList(); public List<Plugin> Plugins => host.Plugins.ToList();
        public EmulatedPlatform GetPlatform(string id) => Platforms.FirstOrDefault(p => p.Id == id); public EmulatedRegion GetRegion(string id) => null; public EmulatorDefinition GetEmulator(string id) => null;
        IList<EmulatedPlatform> platforms; public IList<EmulatedPlatform> Platforms => platforms ?? (platforms = LoadPlatforms()); public IList<EmulatedRegion> Regions { get; } = new List<EmulatedRegion>(); public IList<EmulatorDefinition> Emulators { get; } = new List<EmulatorDefinition>();
        static IList<EmulatedPlatform> LoadPlatforms() { try { var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite", "Emulation", "Platforms.yaml"); if (File.Exists(f)) return new Serializer().FromYamlFile<List<EmulatedPlatform>>(f); } catch (Exception e) { Program.Say("error", "platforms: " + e.Message); } return new List<EmulatedPlatform>(); }
        // main window
        public bool OpenPluginSettings(Guid id) => Program.OnUi(() => host.Plugins.FirstOrDefault(p => p.Id == id) is Plugin p && host.Settings(p)); public void SwitchToLibraryView() { } public void SelectGame(Guid id) => Program.Say("show", new { id = Universal.Playnite.Database.ToId(id) }); public void SelectGames(IEnumerable<Guid> ids) { } public void ApplyFilterPreset(Guid id) { } public void ApplyFilterPreset(FilterPreset p) { } public Guid GetActiveFilterPreset() => Guid.Empty; public FilterPresetSettings GetCurrentFilterSettings() => new FilterPresetSettings(); public void OpenSearch(string s) { } public void OpenSearch(SearchContext c, string s) => Program.OnUi(() => SearchWindow.Open(null, c, s));
        public bool? OpenEditDialog(Guid id) => false; public bool? OpenEditDialog(List<Guid> ids) => false; public List<FilterPreset> GetSortedFilterPresets() => new List<FilterPreset>(); public List<FilterPreset> GetSortedFilterFullscreenPresets() => new List<FilterPreset>(); public void ToggleFullscreenView() { }
        public DesktopView ActiveDesktopView { get; set; } public FullscreenView ActiveFullscreenView => default; public SortOrder SortOrder => SortOrder.Name; public SortOrderDirection SortOrderDirection { get; set; } public GroupableField Grouping { get; set; } public Dispatcher UIDispatcher => Program.Ui; public IEnumerable<Game> Selected = new Game[0]; public IEnumerable<Game> SelectedGames => Selected; public List<Game> FilteredGames => host.Db.Games.ToList();
    }

    static class Texts
    {
        public static void Load(string dir, string name)
        {
            var f = Path.Combine(dir, name + ".xaml"); if (!File.Exists(f)) return;
            try { using (var s = File.OpenRead(f)) if (XamlReader.Load(s) is ResourceDictionary d) Application.Current.Resources.MergedDictionaries.Add(d); } catch (Exception e) { Program.Say("error", f + ": " + e.Message); }
        }
        /// <summary>A phrase nobody translated reads as its own key, so "LOCSaveLabel" becomes "Save".</summary>
        public static string Get(string key) => Program.OnUi(() => Application.Current.TryFindResource(key) as string) ?? Regex.Replace(Regex.Replace(Regex.Replace(key ?? "", "^LOC_?", ""), "(Label|Message)$", ""), "(?<=[a-z])(?=[A-Z])", " ");
    }

    static class Looks
    {
        public static string Dir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Look");
        public static void Add()
        {
            var r = Application.Current.Resources; r["CustomResizeMode"] = ResizeMode.CanResize; r["FontIcoFont"] = new FontFamily(new Uri(Dir + Path.DirectorySeparatorChar), "./#IcoFont"); foreach (var c in Converter.All()) r[c.Key] = c.Value;
            // Playnite's default look, because extensions are drawn to match it. Files lean on each other, so whatever fails gets another go once the rest is in.
            var look = Dir; var left = new[] { "Constants.xaml", "Common.xaml" }.Select(f => Path.Combine(look, f)).Concat(Directory.GetFiles(Path.Combine(look, "DefaultControls"))).Concat(Directory.GetFiles(Path.Combine(look, "DerivedStyles"))).ToList();
            for (var round = 0; left.Count > 0; round++)
            {
                var again = new List<string>(); string why = null;
                foreach (var f in left) try { using (var x = File.OpenRead(f)) r.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(x)); } catch (Exception e) { again.Add(f); why = Path.GetFileName(f) + ": " + (e.InnerException ?? e).Message; }
                if (again.Count == left.Count || round > 5) { Program.Say("error", "look: " + why); break; } left = again;
            }
            // Extensions build on Playnite's style for each kind of control. Empty ones cover the kinds that have none.
            foreach (var t in typeof(Button).Assembly.GetTypes().Where(t => t.IsPublic && !t.IsAbstract && !t.IsGenericType && typeof(FrameworkElement).IsAssignableFrom(t) && t.Namespace.StartsWith("System.Windows.Controls") && t != typeof(TextBlock))) if (!r.Contains(t)) { var s = new Style(t); if (typeof(Control).IsAssignableFrom(t)) s.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush"))); r[t] = s; }
        }
        public static Window Window(string title) { var w = new Window { Title = string.IsNullOrEmpty(title) ? "Add-on" : title, Width = 1200, Height = 760, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), FontSize = 14 }; w.SetResourceReference(Control.BackgroundProperty, "WindowBackgourndBrush"); w.SetResourceReference(Control.ForegroundProperty, "TextBrush"); return w; }
        public static Button Button(string t, Action go) { var b = new Button { Content = t, MinWidth = 130, Padding = new Thickness(18, 8, 18, 8), Margin = new Thickness(0, 0, 12, 0), FontSize = 16 }; b.Click += (s, e) => go(); return b; }
        /// <summary>Bigger than on a desk, because this is read from a sofa.</summary>
        public static void Fill(Window w, UIElement body, params Button[] buttons)
        {
            var d = new DockPanel(); var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) }; foreach (var b in buttons) row.Children.Add(b);
            DockPanel.SetDock(row, Dock.Bottom); d.Children.Add(row); d.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); w.Content = d;
        }
    }

    /// <summary>An extension's search, which Playnite would put in its own search box.</summary>
    static class SearchWindow
    {
        public static void Open(string title, SearchContext context, string start)
        {
            var w = Looks.Window(title ?? context.Label ?? context.Description); var box = new TextBox { Text = start ?? "", FontSize = 18, Padding = new Thickness(8) }; var found = new StackPanel(); var p = new StackPanel(); var hint = new TextBlock { FontSize = 14, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker"); p.Children.Add(hint); p.Children.Add(box); p.Children.Add(found); var c = context; CancellationTokenSource now = null;
            void Switch(SearchContext to) { c = to; box.Text = ""; Look(); }
            void Do(SearchItemAction a) { if (a is ContextSwitchSearchItemAction s) { Switch(s.Context); return; } if (a.CloseSearch) w.Close(); try { a.Action?.Invoke(); } catch (Exception e) { Program.Say("error", "" + e); } }
            async void Look()
            {
                now?.Cancel(); var mine = now = new CancellationTokenSource(); var at = c; var term = box.Text; hint.Text = at.Hint ?? at.Description ?? ""; hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                try
                {
                    await Task.Delay(Math.Max(350, at.Delay), mine.Token);
                    var l = await Task.Run(() => (at.GetSearchResults(new GetSearchResultsArgs().With("SearchTerm", term).With("CancelToken", mine.Token).With("SwitchContextAction", new Action<SearchContext>(x => Program.Ui.BeginInvoke(new Action(() => Switch(x)))))) ?? new SearchItem[0]).Take(60).ToList()); if (mine.IsCancellationRequested) return;
                    found.Children.Clear();
                    foreach (var i in l.Where(i => i?.PrimaryAction != null)) { var b = Looks.Button(i.Name + (string.IsNullOrEmpty(i.Description) ? "" : "\n" + i.Description), () => Do(i.PrimaryAction)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 6, 0, 0); found.Children.Add(b); }
                }
                catch (OperationCanceledException) { } catch (Exception e) { Program.Say("error", "search: " + e); }
            }
            box.TextChanged += (s, e) => Look(); w.Closed += (s, e) => now?.Cancel(); Looks.Fill(w, p, Looks.Button(Texts.Get("LOCCloseLabel"), () => w.Close())); w.Loaded += (s, e) => box.Focus(); w.Show(); w.Activate(); Look();
        }
    }

    class Dialogs : IDialogsFactory
    {
        static T Ask<T>(string title, T none, Func<Action<T>, Tuple<UIElement, Button[]>> build) => Program.OnUi(() => { var r = none; var w = Looks.Window(title); w.Width = 900; w.Height = 480; var x = build(v => { r = v; w.Close(); }); Looks.Fill(w, x.Item1, x.Item2); w.Topmost = true; w.Loaded += (s, e) => { w.Activate(); w.Topmost = false; }; w.ShowDialog(); return r; });
        static UIElement Text(string s) => new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = 17, Foreground = (Brush)Application.Current.Resources["TextBrush"] };
        public MessageBoxResult ShowErrorMessage(string t) => ShowMessage(t); public MessageBoxResult ShowErrorMessage(string t, string c) => ShowMessage(t, c); public MessageBoxResult ShowMessage(string t) => ShowMessage(t, ""); public MessageBoxResult ShowMessage(string t, string c) => ShowMessage(t, c, MessageBoxButton.OK); public MessageBoxResult ShowMessage(string t, string c, MessageBoxButton b) => ShowMessage(t, c, b, MessageBoxImage.None);
        public MessageBoxResult ShowMessage(string t, string c, MessageBoxButton b, MessageBoxImage i)
        {
            var l = b == MessageBoxButton.OK ? new[] { MessageBoxResult.OK } : b == MessageBoxButton.OKCancel ? new[] { MessageBoxResult.OK, MessageBoxResult.Cancel } : b == MessageBoxButton.YesNo ? new[] { MessageBoxResult.Yes, MessageBoxResult.No } : new[] { MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel };
            return Ask(c, l.Last(), done => Tuple.Create(Text(t), l.Select(r => Looks.Button(Texts.Get("LOC" + r + "Label"), () => done(r))).ToArray()));
        }
        public MessageBoxOption ShowMessage(string t, string c, MessageBoxImage i, List<MessageBoxOption> o) => Ask(c, o.FirstOrDefault(x => x.IsCancel), done => Tuple.Create(Text(t), o.Select(x => Looks.Button(Texts.Get(x.Title), () => done(x))).ToArray()));
        public StringSelectionDialogResult SelectString(string t, string c, string v) => SelectString(t, c, v, null);
        public StringSelectionDialogResult SelectString(string t, string c, string v, List<MessageBoxToggle> o) => Ask(c, new StringSelectionDialogResult(false, null), done =>
        {
            var p = new StackPanel(); p.Children.Add(Text(t)); var b = new TextBox { Text = v, FontSize = 18, Padding = new Thickness(8), Margin = new Thickness(0, 14, 0, 0) }; p.Children.Add(b); foreach (var x in o ?? new List<MessageBoxToggle>()) { var k = new CheckBox { Content = Texts.Get(x.Title), IsChecked = x.Selected, Margin = new Thickness(0, 10, 0, 0) }; k.Click += (s, e) => x.Selected = k.IsChecked == true; p.Children.Add(k); }
            return Tuple.Create<UIElement, Button[]>(p, new[] { Looks.Button(Texts.Get("LOCOKLabel"), () => done(new StringSelectionDialogResult(true, b.Text))), Looks.Button(Texts.Get("LOCCancelLabel"), () => done(new StringSelectionDialogResult(false, null))) });
        });
        public void ShowSelectableString(string t, string c, string v) => SelectString(t, c, v);
        static T Choose<T>(string c, IEnumerable<T> items, Func<string, List<T>> search, string start) where T : GenericItemOption => Ask<T>(c, null, done =>
        {
            var p = new StackPanel(); var l = new StackPanel(); void Show(IEnumerable<T> i) { l.Children.Clear(); foreach (var x in i ?? new T[0]) { var b = Looks.Button(x.Name + (string.IsNullOrEmpty(x.Description) ? "" : "\n" + x.Description), () => done(x)); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 6, 0, 0); if (x is ImageFileOption f) b.Content = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(f.Path)), MaxHeight = 200 }; l.Children.Add(b); } }
            if (search != null) { var t = new TextBox { Text = start, FontSize = 18, Padding = new Thickness(8) }; p.Children.Add(t); p.Children.Add(Looks.Button(Texts.Get("LOCSearchLabel"), () => Show(search(t.Text)))); if (items == null && !string.IsNullOrEmpty(start)) items = search(start); }
            Show(items); p.Children.Add(l); return Tuple.Create<UIElement, Button[]>(p, new[] { Looks.Button(Texts.Get("LOCCancelLabel"), () => done(null)) });
        });
        public ImageFileOption ChooseImageFile(List<ImageFileOption> files, string c = null, double w = 240, double h = 180) => Choose(c, files, null, null);
        public GenericItemOption ChooseItemWithSearch(List<GenericItemOption> items, Func<string, List<GenericItemOption>> f, string start = null, string c = null) => Choose(c, items, f, start);
        public string SelectFolder() => SelectFolder(null); public string SelectFolder(string at) => Program.OnUi(() => { using (var d = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = at ?? "" }) return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? d.SelectedPath : null; });
        static List<string> Files(string filter, string at, bool many) => Program.OnUi(() => { var d = new Microsoft.Win32.OpenFileDialog { Filter = filter, Multiselect = many, InitialDirectory = at ?? "" }; return d.ShowDialog() == true ? d.FileNames.ToList() : null; });
        const string Images = "Images|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.tga;*.webp", Icons = "Icons|*.ico;*.png;*.jpg;*.exe";
        public string SelectFile(string f) => SelectFile(f, null); public string SelectFile(string f, string at) => Files(f, at, false)?[0]; public List<string> SelectFiles(string f) => SelectFiles(f, null); public List<string> SelectFiles(string f, string at) => Files(f, at, true); public string SelectIconFile() => SelectIconFile(null); public string SelectIconFile(string at) => SelectFile(Icons, at); public string SelectImagefile() => SelectImagefile(null); public string SelectImagefile(string at) => SelectFile(Images, at);
        public string SaveFile(string f) => SaveFile(f, true, null); public string SaveFile(string f, string at) => SaveFile(f, true, at); public string SaveFile(string f, bool ask) => SaveFile(f, ask, null); public string SaveFile(string f, bool ask, string at) => Program.OnUi(() => { var d = new Microsoft.Win32.SaveFileDialog { Filter = f, OverwritePrompt = ask, InitialDirectory = at ?? "" }; return d.ShowDialog() == true ? d.FileName : null; });
        public GlobalProgressResult ActivateGlobalProgress(Action<GlobalProgressActionArgs> f, GlobalProgressOptions o) => ActivateGlobalProgress(a => Task.Run(() => f(a)), o);
        public GlobalProgressResult ActivateGlobalProgress(Func<GlobalProgressActionArgs, Task> f, GlobalProgressOptions o) => Program.OnUi(() =>
        {
            var c = new CancellationTokenSource(); Exception wrong = null; var w = Looks.Window(""); w.Width = 800; w.Height = 320; var a = new GlobalProgressActionArgs(SynchronizationContext.Current, Program.Ui, c.Token) { Text = o.Text, IsIndeterminate = o.IsIndeterminate }; var t = new TextBlock { FontSize = 17, TextWrapping = TextWrapping.Wrap, DataContext = a }; t.SetBinding(TextBlock.TextProperty, "Text"); var b = new ProgressBar { Height = 14, Margin = new Thickness(0, 20, 0, 0), DataContext = a }; b.SetBinding(ProgressBar.IsIndeterminateProperty, "IsIndeterminate"); b.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, "ProgressMaxValue"); b.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new System.Windows.Data.Binding("CurrentProgressValue") { Mode = System.Windows.Data.BindingMode.OneWay });
            var p = new StackPanel(); p.Children.Add(t); p.Children.Add(b); var end = false; Looks.Fill(w, p, o.Cancelable ? new[] { Looks.Button(Texts.Get("LOCCancelLabel"), c.Cancel) } : new Button[0]); w.Closing += (s, e) => { if (!end) { e.Cancel = true; if (o.Cancelable) c.Cancel(); } };
            w.Loaded += async (s, e) => { try { await f(a); } catch (Exception x) { wrong = x; } end = true; w.Close(); }; w.ShowDialog(); return new GlobalProgressResult(wrong == null, c.IsCancellationRequested, wrong);
        });
        public Window CreateWindow(WindowCreationOptions o) => Program.OnUi(() => Looks.Window(null)); public Window GetCurrentAppWindow() => Program.OnUi(() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive));
    }

    class Logs : ILogProvider, ILogger
    {
        readonly string name; public Logs(string n = "") { name = n; } public ILogger GetLogger(string n) => new Logs(n); void W(string l, string m, Exception e = null) { if (l == "E" || l == "W") Program.Say("log", $"{l} {name}: {m} {e?.Message}"); }
        public void Info(string m) { } public void Info(Exception e, string m) { } public void Debug(string m) { } public void Debug(Exception e, string m) { } public void Trace(string m) { } public void Trace(Exception e, string m) { } public void Warn(string m) => W("W", m); public void Warn(Exception e, string m) => W("W", m, e); public void Error(string m) => W("E", m); public void Error(Exception e, string m) => W("E", m, e);
    }
    class Marks : IMarkupConverter { public string MarkdownToHtml(string s) => "<p>" + System.Net.WebUtility.HtmlEncode(s ?? "").Replace("\n\n", "</p><p>").Replace("\n", "<br>") + "</p>"; }

    class Serializer : IDataSerializer
    {
        internal static readonly YamlDotNet.Serialization.IDeserializer Yaml = new YamlDotNet.Serialization.DeserializerBuilder().IgnoreUnmatchedProperties().Build();
        sealed class Shape : DefaultContractResolver { protected override List<MemberInfo> GetSerializableMembers(Type t) => t.GetMembers(BindingFlags.Public | BindingFlags.Instance).Where(m => (m is PropertyInfo || m is FieldInfo) && m.GetCustomAttribute<DontSerializeAttribute>() == null && m.GetCustomAttribute<JsonIgnoreAttribute>() == null).ToList(); protected override JsonProperty CreateProperty(MemberInfo m, MemberSerialization s) { var p = base.CreateProperty(m, s); if (m.GetCustomAttribute<DontSerializeAttribute>() != null) p.Ignored = true; if (m.GetCustomAttribute<SerializationPropertyNameAttribute>() is SerializationPropertyNameAttribute n) p.PropertyName = n.PropertyName; return p; } }
        static readonly JsonSerializerSettings Set = new JsonSerializerSettings { ContractResolver = new Shape(), NullValueHandling = NullValueHandling.Ignore, MaxDepth = 128 };
        static bool Go<T>(Func<T> f, out T r, out Exception e) { try { r = f(); e = null; return true; } catch (Exception x) { r = default; e = x; return false; } }
        public string ToYaml(object o) => new YamlDotNet.Serialization.SerializerBuilder().Build().Serialize(o); public T FromYaml<T>(string s) where T : class => Yaml.Deserialize<T>(s); public bool TryFromYaml<T>(string s, out T r) where T : class => Go(() => FromYaml<T>(s), out r, out _); public bool TryFromYaml<T>(string s, out T r, out Exception e) where T : class => Go(() => FromYaml<T>(s), out r, out e); public T FromYamlFile<T>(string f) where T : class => FromYaml<T>(File.ReadAllText(f)); public bool TryFromYamlFile<T>(string f, out T r) where T : class => Go(() => FromYamlFile<T>(f), out r, out _); public bool TryFromYamlFile<T>(string f, out T r, out Exception e) where T : class => Go(() => FromYamlFile<T>(f), out r, out e);
        public string ToJson(object o, bool pretty) => JsonConvert.SerializeObject(o, pretty ? Formatting.Indented : Formatting.None, Set); public void ToJsonStream(object o, Stream s, bool pretty) { using (var w = new StreamWriter(s, new System.Text.UTF8Encoding(false), 4096, true)) w.Write(ToJson(o, pretty)); }
        public T FromJson<T>(string s) where T : class => JsonConvert.DeserializeObject<T>(s, Set); public bool TryFromJson<T>(string s, out T r) where T : class => Go(() => FromJson<T>(s), out r, out _); public bool TryFromJson<T>(string s, out T r, out Exception e) where T : class => Go(() => FromJson<T>(s), out r, out e); public T FromJsonStream<T>(Stream s) where T : class { using (var t = new StreamReader(s)) return FromJson<T>(t.ReadToEnd()); } public bool TryFromJsonStream<T>(Stream s, out T r) where T : class => Go(() => FromJsonStream<T>(s), out r, out _); public bool TryFromJsonStream<T>(Stream s, out T r, out Exception e) where T : class => Go(() => FromJsonStream<T>(s), out r, out e); public T FromJsonFile<T>(string f) where T : class => FromJson<T>(File.ReadAllText(f)); public bool TryFromJsonFile<T>(string f, out T r) where T : class => Go(() => FromJsonFile<T>(f), out r, out _); public bool TryFromJsonFile<T>(string f, out T r, out Exception e) where T : class => Go(() => FromJsonFile<T>(f), out r, out e);
        static T No<T>() => throw new NotSupportedException("TOML files aren't supported here."); public T FromToml<T>(string s) where T : class => No<T>(); public bool TryFromToml<T>(string s, out T r) where T : class => Go(No<T>, out r, out _); public bool TryFromToml<T>(string s, out T r, out Exception e) where T : class => Go(No<T>, out r, out e); public T FromTomlFile<T>(string f) where T : class => No<T>(); public bool TryFromTomlFile<T>(string f, out T r) where T : class => Go(No<T>, out r, out _); public bool TryFromTomlFile<T>(string f, out T r, out Exception e) where T : class => Go(No<T>, out r, out e);
        public T GetClone<T>(T o) where T : class => FromJson<T>(ToJson(o, false)); public U GetClone<T, U>(T o) where T : class where U : class => FromJson<U>(ToJson(o, false)); public bool AreObjectsEqual(object a, object b) => ToJson(a, false) == ToJson(b, false);
    }
}
