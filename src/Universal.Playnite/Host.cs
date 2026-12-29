using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Data;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Universal.Playnite
{
    /// <summary>Playnite keeps some of its SDK to itself: arguments only it can fill in, and events only it can listen to.</summary>
    static class Inside
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        public static T With<T>(this T o, string name, object v) { typeof(T).GetProperty(name, Any).GetSetMethod(true).Invoke(o, new[] { v }); return o; }
        public static void Hear<E>(this ControllerBase o, string name, Action<E> f) { for (var t = o.GetType(); t != null; t = t.BaseType) if (t.GetEvent(name, Any | BindingFlags.DeclaredOnly) is EventInfo e) { e.GetAddMethod(true).Invoke(o, new object[] { new EventHandler<E>((s, a) => f(a)) }); return; } }
    }

    class Extension { public string Id, Dir, Name, Type, Module; public List<Plugin> Plugins = new List<Plugin>(); public Script Script; public string Trouble; }

    class Host
    {
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, Extension> on = new System.Collections.Concurrent.ConcurrentDictionary<string, Extension>(); internal Database Db; internal Api Api; string data; bool started, bring;
        internal IEnumerable<Plugin> Plugins => on.Values.SelectMany(x => x.Plugins);

        public object Do(string m, JObject p)
        {
            Extension X() => on.TryGetValue((string)p["ext"], out var x) ? x : throw new InvalidOperationException("That extension isn't running.");
            Game G() => Db.Put((JObject)p["game"]);
            switch (m)
            {
                case "pad": Program.Ui.BeginInvoke(new Action(() => Couch.Press((string)p["button"], (string)p["text"]))); return true;
                case "read": return Reader.Read((string)p["dir"]);
                case "start": return Start(p);
                case "library": return X().Plugins.OfType<LibraryPlugin>().SelectMany(Games).ToList();
                case "details": return Details(X(), G());
                case "event": return Tell((string)p["what"], p["game"] is JObject ? G() : null, p);
                case "menu": if (p["game"] is JObject) Select(G()); return Menu(X(), p["game"] is JObject ? G() : null).Select(x => x.Title).ToList();
                case "do": { var g = p["game"] is JObject ? G() : null; var i = Menu(X(), g).FirstOrDefault(x => x.Title == (string)p["title"]) ?? throw new InvalidOperationException("That entry isn't there any more."); Program.Ui.BeginInvoke(new Action(() => { try { i.Go(); } catch (Exception e) { Program.Say("error", "" + e); Api.Dialogs.ShowErrorMessage(e.Message, X().Name); } })); return true; }
                case "settings": { var x = X(); Program.Ui.BeginInvoke(new Action(() => { try { if (!Settings(x)) Api.Dialogs.ShowMessage("This extension has no settings.", x.Name); } catch (Exception e) { Program.Say("error", "" + e); Api.Dialogs.ShowErrorMessage("Its settings can't be shown outside Playnite. Change them there, then turn the extension off and on again in Universal.", x.Name); } })); return true; }
                case "play": return Play(X(), G());
                case "install": return Install(X(), G(), true);
                case "uninstall": return Install(X(), G(), false);
            }
            throw new InvalidOperationException("unknown: " + m);
        }

        object Start(JObject p)
        {
            data = (string)p["data"]; bring = (bool?)p["bring"] ?? true; Directory.CreateDirectory(Path.Combine(data, "ExtensionsData")); Db = new Database(Path.Combine(data, "library")) { Owner = e => on.TryGetValue(e, out var x) ? x.Plugins.OfType<LibraryPlugin>().FirstOrDefault()?.Id ?? Guid.Empty : Guid.Empty }; Db.Fill((JArray)p["games"], p["statuses"].Select(x => (string)x));
            var language = (string)p["language"] ?? "en_US";
            Program.OnUi(() =>
            {
                Texts.Load(Looks.Dir, "LocSource"); if (language != "en_US") Texts.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite", "Localization"), language); Looks.Add();
                typeof(Serialization).GetMethod("Init", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { new Serializer() });
                typeof(Markup).GetMethod("Init", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { new Marks() });
                typeof(SQLite).GetMethod("Init", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { new Func<string, SqliteOpenFlags, ISQLite>((f, o) => new WinSql(f)) });
                LogManager.Init(new Logs()); Api = new Api(this, data, language); typeof(ResourceProvider).GetMethod("SetGlobalProvider", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { Api.Resources });
                typeof(API).GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, Api); typeof(Game).GetProperty("DatabaseReference", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, Db);
            });
            Program.Homes.AddRange(p["dirs"].Select(x => (string)x)); started = true; var reply = new List<object>();
            foreach (var d in p["dirs"].Select(x => (string)x))
            {
                var x = new Extension { Dir = d, Id = Path.GetFileName(d), Name = Path.GetFileName(d) };
                var t = Task.Run(() =>
                {
                    try { Load(x, language); } catch (Exception e) { e = e is TargetInvocationException i ? i.InnerException : e; Program.Say("error", x.Id + ": " + e); x.Trouble = e is ReflectionTypeLoadException or FileNotFoundException or TypeLoadException or MissingMethodException ? "It needs parts of Playnite that aren't here." : e.Message; }
                    on[x.Id] = x; if (x.Plugins.OfType<LibraryPlugin>().FirstOrDefault() is LibraryPlugin own) Db.Claim(x.Id, own.Id);
                });
                // Some open a window the first time they're made and wait for an answer. The others don't have to wait for that.
                if (t.Wait(12000)) reply.Add(About(x)); else { reply.Add(new { x.Id, x.Name, waiting = true }); t.ContinueWith(_ => { Program.Say("ready", About(x)); Greet(x); }); }
            }
            foreach (var x in on.Values.ToList()) Task.Run(() => Greet(x)); return reply;
        }
        object About(Extension x) => new { x.Id, x.Name, x.Trouble, settings = x.Plugins.Any(HasSettings), details = x.Plugins.Any(q => q is MetadataPlugin), library = x.Plugins.Any(q => q is LibraryPlugin), menu = Try(() => Menu(x, null).Select(i => i.Title).ToList(), new List<string>()) };
        void Greet(Extension x) => One(x, q => q.OnApplicationStarted(new OnApplicationStartedEventArgs()), "OnApplicationStarted");
        static bool HasSettings(Plugin p) => (p is LibraryPlugin l ? (PluginProperties)l.Properties : p is MetadataPlugin m ? m.Properties : (p as GenericPlugin)?.Properties)?.HasSettings == true;
        static T Try<T>(Func<T> f, T or) { try { return f(); } catch (Exception e) { Program.Say("error", "" + e); return or; } }

        void Load(Extension x, string language)
        {
            var y = Serializer.Yaml.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(x.Dir, "extension.yaml"))); string S(string k) => y.TryGetValue(k, out var v) ? v?.ToString() : null;
            x.Name = S("Name") ?? x.Id; x.Type = S("Type"); x.Module = S("Module") ?? throw new InvalidDataException("Its extension.yaml names no module."); var file = Path.GetFullPath(Path.Combine(x.Dir, x.Module)); if (!file.StartsWith(Path.GetFullPath(x.Dir), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Its module is outside its folder.");
            Program.OnUi(() => { Texts.Load(Path.Combine(x.Dir, "Localization"), "en_US"); if (language != "en_US") Texts.Load(Path.Combine(x.Dir, "Localization"), language); });
            if (bring) Bring(file); if (x.Type == "Script" || Path.GetExtension(file).StartsWith(".ps", StringComparison.OrdinalIgnoreCase)) { x.Script = new Script(file, x.Name, Api); return; }
            var types = Assembly.LoadFrom(file).GetTypes().Where(t => typeof(Plugin).IsAssignableFrom(t) && !t.IsAbstract && t.GetCustomAttribute<IgnorePluginAttribute>(false) == null).ToList(); if (types.Any(t => t.GetCustomAttribute<LoadPluginAttribute>(false) != null)) types.RemoveAll(t => t.GetCustomAttribute<LoadPluginAttribute>(false) == null);
            if (types.Count == 0) throw new InvalidDataException("There's no extension inside."); foreach (var t in types) x.Plugins.Add((Plugin)Program.OnUi(() => Activator.CreateInstance(t, Api)));
        }
        /// <summary>
        /// The first time an extension runs here it starts with a copy of the settings it has in Playnite. Playnite's own files are only read.
        /// The settings folder is named after an id that only exists inside the module, so look for it there.
        /// </summary>
        void Bring(string module)
        {
            var from = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite", "ExtensionsData"); if (!Directory.Exists(from)) return; var text = Encoding.Unicode.GetString(File.ReadAllBytes(module)) + Encoding.Unicode.GetString(File.ReadAllBytes(module).Skip(1).ToArray());
            foreach (var d in new DirectoryInfo(from).GetDirectories().Where(d => text.IndexOf(d.Name, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                var to = Path.Combine(data, "ExtensionsData", d.Name); if (Directory.Exists(to)) continue; var l = d.GetFiles("*", SearchOption.AllDirectories); if (l.Sum(f => f.Length) > 600_000_000) l = l.Where(f => f.Length < 5_000_000).ToArray();
                Directory.CreateDirectory(to); foreach (var f in l) try { var t = to + f.FullName.Substring(d.FullName.Length); Directory.CreateDirectory(Path.GetDirectoryName(t)); f.CopyTo(t, true); } catch (IOException) { }
            }
        }

        // ---------- libraries ----------
        IEnumerable<object> Games(LibraryPlugin p)
        {
            using (var c = new CancellationTokenSource(TimeSpan.FromMinutes(4)))
            {
                if (p.Properties?.HasCustomizedGameImport == true) return p.ImportGames(new LibraryImportGamesArgs().With("CancelToken", c.Token)).Select(g => (object)new { id = g.GameId, name = g.Name, installed = g.IsInstalled, folder = g.InstallDirectory, played = g.Playtime, details = new { } }).ToList();
                return p.GetGames(new LibraryGetGamesArgs().With("CancelToken", c.Token)).Where(g => !string.IsNullOrEmpty(g.GameId) && !string.IsNullOrEmpty(g.Name)).Select(Describe).ToList();
            }
        }
        internal static object Describe(GameMetadata g)
        {
            var a = g.GameActions?.FirstOrDefault(x => x.IsPlayAction && x.Type is GameActionType.File or GameActionType.URL); string E(string s) => s?.Replace("{InstallDir}", g.InstallDirectory);
            return new { id = g.GameId, name = g.Name, installed = g.IsInstalled, folder = g.InstallDirectory, played = g.Playtime, last = g.LastActivity, target = a == null ? null : a.Type == GameActionType.File && !Path.IsPathRooted(E(a.Path) ?? "") && g.InstallDirectory != null ? Path.Combine(g.InstallDirectory, E(a.Path)) : E(a.Path), args = E(a?.Arguments), system = Spec(g.Platforms?.FirstOrDefault()), details = Facts(g) };
        }
        static string Spec(MetadataProperty p) => p is MetadataSpecProperty s ? s.Id : null;
        internal static string Spec(object v) => v is Platform p ? p.SpecificationId : v is Region r ? r.SpecificationId : null;
        internal static string Date(ReleaseDate? d) => d is ReleaseDate r ? r.Year.ToString("0000") + (r.Month is int m ? "-" + m.ToString("00") + (r.Day is int y ? "-" + y.ToString("00") : "") : "") : null;
        string Named(MetadataProperty p) => p is MetadataNameProperty n ? n.Name : p is MetadataSpecProperty s ? s.Id : p is MetadataIdProperty i ? new IEnumerable<DatabaseObject>[] { Db.Genres, Db.Tags, Db.Features, Db.Companies, Db.Series, Db.Regions, Db.AgeRatings, Db.Platforms }.SelectMany(x => x).FirstOrDefault(x => x.Id == i.Id)?.Name : null;
        static List<string> All(IEnumerable<MetadataProperty> l) => l?.Select(x => Program.Host.Named(x)).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList() is List<string> r && r.Count > 0 ? r : null;
        static object Facts(GameMetadata g) => new { about = g.Description, genres = All(g.Genres), tags = All(g.Tags), features = All(g.Features), developers = All(g.Developers), publishers = All(g.Publishers), series = All(g.Series), regions = All(g.Regions), age = All(g.AgeRatings)?[0], released = Date(g.ReleaseDate), critic = g.CriticScore, community = g.CommunityScore, links = Links(g.Links), cover = Program.Host.Picture(g.CoverImage), hero = Program.Host.Picture(g.BackgroundImage) };
        static object Links(IEnumerable<Link> l) => l?.Where(x => x.Url?.StartsWith("http") == true).Select(x => new { name = x.Name, url = x.Url }).ToList() is var r && r?.Count > 0 ? r : null;
        string Picture(MetadataFile f)
        {
            if (f == null) return null; if (f.Content?.Length > 0) { var d = Path.Combine(data, "pictures"); Directory.CreateDirectory(d); var to = Path.Combine(d, Guid.NewGuid().ToString("N") + (Path.GetExtension(f.FileName) is string e && e.Length is > 1 and < 6 ? e : ".jpg")); File.WriteAllBytes(to, f.Content); return to; }
            return string.IsNullOrEmpty(f.Path) ? null : f.Path;
        }

        // ---------- details ----------
        object Details(Extension x, Game g)
        {
            foreach (var p in x.Plugins)
            {
                if (p is LibraryPlugin l && l.Id == g.PluginId) { using (var d = l.GetMetadataDownloader()) if (d?.GetMetadata(g) is GameMetadata m) return Facts(m); continue; }
                if (!(p is MetadataPlugin q)) continue;
                using (var c = new CancellationTokenSource(TimeSpan.FromSeconds(45))) using (var o = q.GetMetadataProvider(new MetadataRequestOptions(g, true)))
                {
                    if (o == null) continue; var a = new GetMetadataFieldArgs().With("CancelToken", c.Token); var has = o.AvailableFields; if (has == null || has.Count == 0) continue; var m = new GameMetadata(); var bad = 0;
                    void Get(MetadataField f, Action go) { if (has.Contains(f) && !c.IsCancellationRequested && bad < 2) try { go(); } catch (Exception e) { bad++; Program.Say("error", $"{x.Id} {f}: {e.Message}"); } } HashSet<MetadataProperty> H(IEnumerable<MetadataProperty> v) => v == null ? null : new HashSet<MetadataProperty>(v.Where(z => z != null));
                    Get(MetadataField.Description, () => m.Description = o.GetDescription(a)); Get(MetadataField.Genres, () => m.Genres = H(o.GetGenres(a))); Get(MetadataField.Tags, () => m.Tags = H(o.GetTags(a))); Get(MetadataField.Features, () => m.Features = H(o.GetFeatures(a))); Get(MetadataField.Developers, () => m.Developers = H(o.GetDevelopers(a))); Get(MetadataField.Publishers, () => m.Publishers = H(o.GetPublishers(a)));
                    Get(MetadataField.Series, () => m.Series = H(o.GetSeries(a))); Get(MetadataField.Region, () => m.Regions = H(o.GetRegions(a))); Get(MetadataField.AgeRating, () => m.AgeRatings = H(o.GetAgeRatings(a))); Get(MetadataField.ReleaseDate, () => m.ReleaseDate = o.GetReleaseDate(a)); Get(MetadataField.CriticScore, () => m.CriticScore = o.GetCriticScore(a)); Get(MetadataField.CommunityScore, () => m.CommunityScore = o.GetCommunityScore(a));
                    Get(MetadataField.Links, () => m.Links = o.GetLinks(a)?.ToList()); Get(MetadataField.CoverImage, () => m.CoverImage = o.GetCoverImage(a)); Get(MetadataField.BackgroundImage, () => m.BackgroundImage = o.GetBackgroundImage(a)); return Facts(m);
                }
            }
            return null;
        }

        // ---------- events ----------
        void Each(Action<Plugin> f, string script, params object[] args)
        {
            foreach (var x in on.Values.ToList()) One(x, f, script, args);
        }
        void One(Extension x, Action<Plugin> f, string script, params object[] args)
        {
            foreach (var p in x.Plugins) try { Program.OnUi(() => f(p)); } catch (Exception e) { Program.Say("error", $"{x.Id} {script}: {e}"); } try { x.Script?.Call(script, args); } catch (Exception e) { Program.Say("error", $"{x.Id} {script}: {e.Message}"); }
        }
        Game selected;
        /// <summary>Many extensions prepare a game's data once it's highlighted. Universal tells them when its menu opens or it starts, not on every step through the grid.</summary>
        void Select(Game g)
        {
            if (g == null || selected?.Id == g.Id) return; var a = new OnGameSelectedEventArgs(selected == null ? new List<Game>() : new List<Game> { selected }, new List<Game> { g }); selected = g; Api.Selected = new[] { g };
            Each(x => x.OnGameSelected(a), "OnGameSelected", a);
        }
        object Tell(string what, Game g, JObject p)
        {
            Select(g);
            switch (what)
            {
                case "gameStarting": { var a = new OnGameStartingEventArgs().With("Game", g).With("SelectedRomFile", (string)p["rom"]); if (g != null) g.IsLaunching = true; Each(x => x.OnGameStarting(a), "OnGameStarting", a); return new { cancel = a.CancelStartup }; }
                case "gameStarted": { var a = new OnGameStartedEventArgs().With("Game", g).With("SelectedRomFile", (string)p["rom"]).With("StartedProcessId", (int?)p["pid"] ?? 0); g.IsRunning = true; Each(x => x.OnGameStarted(a), "OnGameStarted", a); break; }
                case "gameStopped": { var a = new OnGameStoppedEventArgs().With("Game", g).With("ElapsedSeconds", (ulong)((long?)p["seconds"] ?? 0)); Each(x => x.OnGameStopped(a), "OnGameStopped", a); break; }
                case "libraryUpdated": { if (p["games"] is JArray l) Db.Fill(l, new string[0]); Each(x => x.OnLibraryUpdated(new OnLibraryUpdatedEventArgs()), "OnLibraryUpdated"); break; }
            }
            return true;
        }
        public void Close() { if (started) { started = false; Each(x => x.OnApplicationStopped(new OnApplicationStoppedEventArgs()), "OnApplicationStopped"); foreach (var p in Plugins) try { p.Dispose(); } catch { } } }

        // ---------- menus and windows ----------
        sealed class Entry { public string Title; public Action Go; }
        static string Label(string section, string text) => string.IsNullOrEmpty(section = string.Join(", ", (section ?? "").TrimStart('@').Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))) ? text : section + ", " + text;
        List<Entry> Menu(Extension x, Game g) => Program.OnUi(() =>
        {
            var l = new List<Entry>();
            foreach (var p in x.Plugins)
                if (g != null) { var games = new List<Game> { g };
                    foreach (var i in p.GetGameMenuItems(new GetGameMenuItemsArgs { Games = games }) ?? new GameMenuItem[0]) if (i?.Action != null && i.Description != "-") l.Add(new Entry { Title = Label(i.MenuSection, i.Description), Go = () => i.Action(new GameMenuItemActionArgs { Games = games, SourceItem = i }) });
                    if (Api.Panels.ContainsKey(p)) l.Add(new Entry { Title = x.Name, Go = () => Panel(x, p, g) });
                    if (!g.IsInstalled && !(p is LibraryPlugin)) foreach (var i in (p.GetInstallActions(new GetInstallActionsArgs { Game = g }) ?? new InstallController[0]).Take(1)) { l.Add(new Entry { Title = Label(x.Name, i.Name ?? Texts.Get("LOCInstallGame")), Go = () => Install(x, g, true) }); i.Dispose(); }
                }
                else
                {
                    foreach (var i in p.GetMainMenuItems(new GetMainMenuItemsArgs()) ?? new MainMenuItem[0]) if (i?.Action != null && i.Description != "-") l.Add(new Entry { Title = Label(i.MenuSection, i.Description), Go = () => i.Action(new MainMenuItemActionArgs { SourceItem = i }) });
                    foreach (var s in (p.GetSidebarItems() ?? new SidebarItem[0]).Where(s => s?.Title != null)) l.Add(new Entry { Title = s.Title, Go = () => { if (s.Type == SiderbarItemType.Button) s.Activated?.Invoke(); else if (s.Opened?.Invoke() is Control c) { var w = Looks.Window(s.Title); w.Content = c; w.Closed += (a, b) => s.Closed?.Invoke(); w.Show(); } } });
                    foreach (var t in (p.GetTopPanelItems() ?? new TopPanelItem[0]).Where(t => t?.Title != null && t.Visible && t.Activated != null)) l.Add(new Entry { Title = t.Title, Go = t.Activated });
                    foreach (var q in (p.Searches ?? new List<SearchSupport>()).Where(q => q?.Context != null)) l.Add(new Entry { Title = q.Name ?? x.Name, Go = () => SearchWindow.Open(q.Name ?? x.Name, q.Context, "") });
                    foreach (var c in (p.GetSearchGlobalCommands() ?? new SearchItem[0]).Where(c => c?.PrimaryAction?.Action != null)) l.Add(new Entry { Title = c.Name, Go = c.PrimaryAction.Action });
                }
            if (x.Script != null) l.AddRange(x.Script.Menu(g).Select(i => new Entry { Title = Label(i.Item1, i.Item2), Go = i.Item3 }));
            return l.Where(i => !string.IsNullOrWhiteSpace(i.Title)).GroupBy(i => i.Title).Select(i => i.First()).ToList();
        });
        /// <summary>What an extension would draw on the game's page in Playnite, in a window of its own.</summary>
        void Panel(Extension x, Plugin p, Game g)
        {
            var all = new StackPanel(); var none = new TextBlock { Text = "Loading…", FontSize = 17 }; none.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush"); all.Children.Add(none); var made = new List<Control>(); var w = Looks.Window(x.Name + " - " + g.Name);
            foreach (var n in Api.Panels[p]) try { if (p.GetGameViewControl(new GetGameViewControlArgs { Name = n, Mode = ApplicationMode.Desktop }) is Control c) { c.Margin = new Thickness(0, 0, 0, 14); all.Children.Add(c); made.Add(c); } } catch (Exception e) { Program.Say("error", $"{x.Id} {n}: {e.GetBaseException().Message}"); }
            foreach (var c in made.OfType<PluginUserControl>()) { try { c.GameContext = g; } catch (Exception e) { Program.Say("error", $"{x.Id}: {e.Message}"); } }
            var tries = 0; var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            t.Tick += (s, e) => { var any = made.Any(c => c.ActualHeight > 2 && c.IsVisible); none.Visibility = any ? Visibility.Collapsed : Visibility.Visible; if (++tries > 24 && !any) none.Text = "It has nothing to show for this game."; if (tries > 120) t.Stop(); }; t.Start();
            w.Closed += (s, e) => { t.Stop(); foreach (var c in made.OfType<PluginUserControl>()) try { c.GameContext = null; } catch { } }; Looks.Fill(w, all, Looks.Button(Texts.Get("LOCCloseLabel"), () => w.Close())); w.Show(); w.Activate();
        }
        internal bool Settings(Extension x) => x.Plugins.Any(Settings);
        internal bool Settings(Plugin p)
        {
            var s = p.GetSettings(false); var v = p.GetSettingsView(false); if (s == null || v == null) return false; s.BeginEdit(); v.DataContext = s; var w = Looks.Window(on.Values.First(x => x.Plugins.Contains(p)).Name); var ok = false;
            var save = Looks.Button(Texts.Get("LOCSaveLabel"), () => { if (s.VerifySettings(out var wrong)) { ok = true; w.Close(); } else Api.Dialogs.ShowErrorMessage(string.Join("\n", wrong ?? new List<string>()), w.Title); }); var stop = Looks.Button(Texts.Get("LOCCancelLabel"), () => w.Close());
            Looks.Fill(w, v, save, stop); w.Closed += (a, b) => { if (ok) s.EndEdit(); else s.CancelEdit(); }; w.Show(); w.Activate(); return true;
        }

        // ---------- starting and installing ----------
        object Play(Extension x, Game g)
        {
            var l = Program.OnUi(() => x.Plugins.SelectMany(p => p.GetPlayActions(new GetPlayActionsArgs { Game = g }) ?? new PlayController[0]).ToList()); var c = l.FirstOrDefault() ?? throw new InvalidOperationException("The extension doesn't know how to start this game.");
            if (c is AutomaticPlayController a) return new { type = a.Type == AutomaticPlayActionType.Url ? "url" : "file", target = a.Path, args = a.Arguments, dir = a.WorkingDir, watch = a.TrackingPath };
            var pid = 0; var up = new ManualResetEventSlim(); c.Hear<GameStartedEventArgs>("Started", e => { pid = e?.StartedProcessId ?? 0; up.Set(); }); c.Hear<GameStoppedEventArgs>("Stopped", e => { Program.Say("stopped", new { id = Database.ToId(g.Id) }); try { c.Dispose(); } catch { } }); Program.OnUi(() => c.Play(new PlayActionArgs())); up.Wait(20000); return new { type = "own", pid };
        }
        object Install(Extension x, Game g, bool put)
        {
            if (put) { var c = Program.OnUi(() => x.Plugins.SelectMany(p => p.GetInstallActions(new GetInstallActionsArgs { Game = g }) ?? new InstallController[0]).FirstOrDefault()) ?? throw new InvalidOperationException("The extension can't install this game."); c.Hear<GameInstalledEventArgs>("Installed", e => Program.Say("scan", true)); Program.OnUi(() => c.Install(new InstallActionArgs())); }
            else { var c = Program.OnUi(() => x.Plugins.SelectMany(p => p.GetUninstallActions(new GetUninstallActionsArgs { Game = g }) ?? new UninstallController[0]).FirstOrDefault()) ?? throw new InvalidOperationException("The extension can't remove this game."); c.Hear<GameUninstalledEventArgs>("Uninstalled", e => Program.Say("scan", true)); Program.OnUi(() => c.Uninstall(new UninstallActionArgs())); }
            return true;
        }
    }
}
