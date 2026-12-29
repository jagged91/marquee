using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Universal.Playnite
{
    class Nothing : IDisposable { public static readonly Nothing It = new Nothing(); public void Dispose() { } }

    /// <summary>One kind of thing in the library, held in memory. Universal keeps the real one.</summary>
    class Shelf<T> : IItemCollection<T> where T : DatabaseObject
    {
        readonly Dictionary<Guid, T> all = new Dictionary<Guid, T>(); readonly object gate = new object();
        public Action<List<T>> Touched;
        public Shelf(GameDatabaseCollection kind) { CollectionType = kind; }
        public GameDatabaseCollection CollectionType { get; }
        public event EventHandler<ItemCollectionChangedEventArgs<T>> ItemCollectionChanged; public event EventHandler<ItemUpdatedEventArgs<T>> ItemUpdated;
        public int Count { get { lock (gate) return all.Count; } } public bool IsReadOnly => false;
        public T this[Guid id] { get => Get(id); set => Update(value); }
        public T Get(Guid id) { lock (gate) return all.TryGetValue(id, out var x) ? x : null; }
        public List<T> Get(IList<Guid> ids) { lock (gate) return ids.Where(all.ContainsKey).Select(i => all[i]).ToList(); }
        public bool ContainsItem(Guid id) { lock (gate) return all.ContainsKey(id); } public bool Contains(T i) => i != null && ContainsItem(i.Id);
        public void Fill(IEnumerable<T> items) { lock (gate) { all.Clear(); foreach (var i in items) all[i.Id] = i; } }
        public void Put(T i) { lock (gate) all[i.Id] = i; }
        public T Named(string name) => Add(name, (x, n) => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
        public T Add(string name) => Named(name);
        public T Add(string name, Func<T, string, bool> same)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentNullException(nameof(name)); T x; lock (gate) x = all.Values.FirstOrDefault(i => same(i, name)); if (x != null) return x;
            x = (T)Activator.CreateInstance(typeof(T), name); Add(x); return x;
        }
        public IEnumerable<T> Add(List<string> names) => names.Select(Add).ToList();
        public IEnumerable<T> Add(List<string> names, Func<T, string, bool> same) => names.Select(n => Add(n, same)).ToList();
        public T Add(MetadataProperty p)
        {
            switch (p) { case MetadataNameProperty n: return Add(n.Name); case MetadataIdProperty i: return Get(i.Id); case MetadataSpecProperty s: { T x; lock (gate) x = all.Values.FirstOrDefault(v => Host.Spec(v) == s.Id); return x ?? Add(s.Id); } } return null;
        }
        public IEnumerable<T> Add(IEnumerable<MetadataProperty> ps) => ps.Select(Add).Where(x => x != null).ToList();
        public void Add(T i) => Add(new[] { i });
        public void Add(IEnumerable<T> items) { var l = items.ToList(); lock (gate) foreach (var i in l) all[i.Id] = i; Touched?.Invoke(l); ItemCollectionChanged?.Invoke(this, new ItemCollectionChangedEventArgs<T>(l, new List<T>())); }
        public bool Remove(Guid id) => Get(id) is T x && Remove(new[] { x }); public bool Remove(T i) => Remove(i.Id);
        public bool Remove(IEnumerable<T> items) { var l = items.ToList(); lock (gate) foreach (var i in l) all.Remove(i.Id); ItemCollectionChanged?.Invoke(this, new ItemCollectionChangedEventArgs<T>(new List<T>(), l)); return true; }
        public void Update(T i) => Update(new[] { i });
        public void Update(IEnumerable<T> items)
        {
            var l = items.ToList(); var ev = new List<ItemUpdateEvent<T>>(); lock (gate) foreach (var i in l) { ev.Add(new ItemUpdateEvent<T>(all.TryGetValue(i.Id, out var old) ? old : i, i)); all[i.Id] = i; }
            Touched?.Invoke(l); ItemUpdated?.Invoke(this, new ItemUpdatedEventArgs<T>(ev));
        }
        public IDisposable BufferedUpdate() => Nothing.It; public void BeginBufferUpdate() { } public void EndBufferUpdate() { }
        public IEnumerable<T> GetClone() { lock (gate) return all.Values.ToList(); }
        public void Clear() { } public void CopyTo(T[] a, int i) { lock (gate) all.Values.CopyTo(a, i); }
        public IEnumerator<T> GetEnumerator() { List<T> l; lock (gate) l = all.Values.ToList(); return l.GetEnumerator(); } IEnumerator IEnumerable.GetEnumerator() => GetEnumerator(); public void Dispose() { }
    }

    /// <summary>What extensions see as Playnite's database. Changes they make to games are passed on to Universal.</summary>
    class Database : IGameDatabaseAPI
    {
        static readonly Dictionary<string, Guid> Stores = new Dictionary<string, Guid>
        {
            ["steam"] = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab"), ["epic"] = new Guid("00000002-dbd1-46c6-b5d0-b1ba559d10e4"), ["gog"] = new Guid("aebe8b7c-6dc3-4a66-af31-e7375c6b5e9e"), ["ubisoft"] = new Guid("c2f038e5-8b92-4877-91f1-da9094155fc5"), ["xbox"] = new Guid("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287"), ["amazon"] = new Guid("402674cd-4af6-4886-b6ec-0e695bfa0688"), ["battlenet"] = new Guid("e3c26a3d-d695-4cb7-a769-5ff7612c7edd"), ["humble"] = new Guid("96e8c4bc-ec5c-4c8b-87e7-18ee5a690626"), ["itch"] = new Guid("00000001-ebb2-4eec-abcb-7c89937a42bb"), ["rockstar"] = new Guid("88409022-088a-4de8-805a-fdbac291f00a"),
        };
        static readonly Dictionary<string, string> Titles = new Dictionary<string, string> { ["steam"] = "Steam", ["epic"] = "Epic", ["gog"] = "GOG", ["ubisoft"] = "Ubisoft Connect", ["xbox"] = "Xbox", ["ea"] = "EA app", ["battlenet"] = "Battle.net", ["amazon"] = "Amazon", ["humble"] = "Humble", ["itch"] = "itch.io" };
        readonly Shelf<Game> games = new Shelf<Game>(GameDatabaseCollection.Games); readonly Shelf<Platform> platforms = new Shelf<Platform>(GameDatabaseCollection.Platforms); readonly Shelf<Genre> genres = new Shelf<Genre>(GameDatabaseCollection.Genres); readonly Shelf<Company> companies = new Shelf<Company>(GameDatabaseCollection.Companies);
        readonly Shelf<Tag> tags = new Shelf<Tag>(GameDatabaseCollection.Tags); readonly Shelf<Category> categories = new Shelf<Category>(GameDatabaseCollection.Categories); readonly Shelf<Series> series = new Shelf<Series>(GameDatabaseCollection.Series); readonly Shelf<AgeRating> ages = new Shelf<AgeRating>(GameDatabaseCollection.AgeRatings); readonly Shelf<Region> regions = new Shelf<Region>(GameDatabaseCollection.Regions);
        readonly Shelf<GameSource> sources = new Shelf<GameSource>(GameDatabaseCollection.Sources); readonly Shelf<GameFeature> features = new Shelf<GameFeature>(GameDatabaseCollection.Features); readonly Shelf<CompletionStatus> statuses = new Shelf<CompletionStatus>(GameDatabaseCollection.CompletionStatuses);
        readonly Dictionary<Guid, JObject> known = new Dictionary<Guid, JObject>(); readonly string root;
        public Database(string dir) { root = dir; games.Touched = Tell; }

        public static Guid ToGuid(string id) => Guid.ParseExact(id + "4d61727175656521", "N"); public static string ToId(Guid g) => g.ToString("N").Substring(0, 16);
        static List<Guid> Ids<T>(Shelf<T> s, JToken l) where T : DatabaseObject => l is JArray a && a.Count > 0 ? a.Select(x => s.Named((string)x).Id).ToList() : null;
        /// <summary>The library extension a game came from, once that extension is running.</summary>
        public Func<string, Guid> Owner = _ => Guid.Empty; readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> belongs = new System.Collections.Concurrent.ConcurrentDictionary<Guid, string>();
        public void Claim(string ext, Guid plugin) { foreach (var kv in belongs) if (kv.Value == ext && games.Get(kv.Key) is Game g) g.PluginId = plugin; }
        /// <summary>A game as Universal describes it.</summary>
        public Game Read(JObject j)
        {
            var g = new Game((string)j["name"]) { Id = ToGuid((string)j["id"]) }; var f = j["facts"] as JObject ?? new JObject(); var src = (string)j["source"] ?? "";
            g.IsInstalled = (bool?)j["installed"] ?? true; g.Favorite = (bool?)j["fav"] ?? false; g.Hidden = (bool?)j["hidden"] ?? false; g.Playtime = (ulong)((long?)j["played"] ?? 0); g.PlayCount = (ulong)((long?)j["count"] ?? 0); g.LastActivity = (DateTime?)j["last"]; g.Added = (DateTime?)j["added"]; g.Notes = (string)j["notes"]; g.UserScore = (int?)j["score"]; g.InstallDirectory = (string)j["dir"]; g.InstallSize = (ulong?)(long?)j["size"];
            g.PluginId = Stores.TryGetValue(src, out var pid) ? pid : Guid.Empty; if ((string)j["ext"] is string ext) { g.PluginId = Owner(ext); belongs[g.Id] = ext; } g.GameId = (string)j["storeId"] ?? (string)j["id"]; if (Titles.TryGetValue(src, out var title)) g.SourceId = sources.Named(title).Id;
            var sys = (string)j["system"]; if (string.IsNullOrEmpty(sys)) sys = "pc_windows"; g.PlatformIds = new List<Guid> { Platform(sys, (string)j["systemName"]).Id }; if (j["roms"] is JArray r) g.Roms = new System.Collections.ObjectModel.ObservableCollection<GameRom>(r.Select(x => new GameRom(Path.GetFileNameWithoutExtension((string)x), (string)x)));
            if ((string)j["status"] is string st) g.CompletionStatusId = statuses.Named(st).Id; g.CategoryIds = Ids(categories, j["lists"]);
            g.GenreIds = Ids(genres, f["genres"]); g.TagIds = Ids(tags, f["tags"]); g.FeatureIds = Ids(features, f["features"]); g.DeveloperIds = Ids(companies, f["developers"]); g.PublisherIds = Ids(companies, f["publishers"]); g.SeriesIds = Ids(series, f["series"]); g.RegionIds = Ids(regions, f["regions"]); if ((string)f["age"] is string ag) g.AgeRatingIds = new List<Guid> { ages.Named(ag).Id };
            g.CriticScore = (int?)f["critic"]; g.CommunityScore = (int?)f["community"]; g.Description = (string)f["about"]; if ((string)f["released"] is string rd && ReleaseDate.TryDeserialize(string.Join("-", rd.Split('-').Select(x => x.TrimStart('0'))), out var d)) g.ReleaseDate = d;
            if (f["links"] is JArray ls) g.Links = new System.Collections.ObjectModel.ObservableCollection<Link>(ls.Select(x => new Link((string)x["name"], (string)x["url"]))); return g;
        }
        Platform Platform(string spec, string name) { var p = platforms.FirstOrDefault(x => x.SpecificationId == spec); if (p == null) platforms.Put(p = new Platform(name ?? (spec == "pc_windows" ? "PC (Windows)" : spec)) { SpecificationId = spec }); return p; }
        public void Fill(JArray l, IEnumerable<string> names) { foreach (var n in names) statuses.Named(n); var made = l.Cast<JObject>().Select(Read).ToList(); lock (known) { known.Clear(); foreach (var g in made) known[g.Id] = Shape(g); } games.Fill(made); }
        public Game Put(JObject j) { var g = Read(j); lock (known) known[g.Id] = Shape(g); games.Put(g); return g; }

        static List<string> Names<T>(Shelf<T> s, List<Guid> ids) where T : DatabaseObject => ids?.Select(s.Get).Where(x => x != null).Select(x => x.Name).ToList() ?? new List<string>();
        JObject Shape(Game g) => JObject.FromObject(new
        {
            name = g.Name, fav = g.Favorite, hidden = g.Hidden, notes = g.Notes, score = g.UserScore, status = statuses.Get(g.CompletionStatusId)?.Name, lists = Names(categories, g.CategoryIds),
            about = g.Description, genres = Names(genres, g.GenreIds), tags = Names(tags, g.TagIds), features = Names(features, g.FeatureIds), developers = Names(companies, g.DeveloperIds), publishers = Names(companies, g.PublisherIds), series = Names(series, g.SeriesIds), regions = Names(regions, g.RegionIds), age = Names(ages, g.AgeRatingIds).FirstOrDefault(),
            critic = g.CriticScore, community = g.CommunityScore, released = Host.Date(g.ReleaseDate), links = (g.Links ?? new System.Collections.ObjectModel.ObservableCollection<Link>()).Select(x => new { name = x.Name, url = x.Url }).ToList(),
        });
        void Tell(List<Game> l)
        {
            foreach (var g in l)
            {
                JObject was; var now = Shape(g); lock (known) { if (!known.TryGetValue(g.Id, out was)) continue; known[g.Id] = now; }
                var diff = new JObject(now.Properties().Where(p => !JToken.DeepEquals(p.Value, was[p.Name]))); if (diff.Count > 0) Program.Say("changed", new { id = ToId(g.Id), set = diff });
            }
        }
        public Game ImportGame(GameMetadata m) => ImportGame(m, null);
        public Game ImportGame(GameMetadata m, LibraryPlugin p)
        {
            var g = new Game(m.Name) { GameId = m.GameId, IsInstalled = m.IsInstalled, InstallDirectory = m.InstallDirectory, PluginId = p?.Id ?? Guid.Empty }; games.Put(g); Program.Say("import", new { from = p?.Name, game = Host.Describe(m) }); return g;
        }
        public string DatabasePath => root; public bool IsOpen => true; public event EventHandler DatabaseOpened;
        public string GetFileStoragePath(Guid g) { var d = Path.Combine(root, "files", g.ToString()); Directory.CreateDirectory(d); return d; }
        public string GetFullFilePath(string p) => string.IsNullOrEmpty(p) ? null : Path.Combine(root, "files", p);
        public string AddFile(string path, Guid g) { var n = Path.Combine(g.ToString(), Guid.NewGuid() + Path.GetExtension(path)); var to = GetFullFilePath(n); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(path, to, true); return n; }
        public void SaveFile(string id, string path) => File.Copy(GetFullFilePath(id), path, true);
        public void RemoveFile(string id) { var f = GetFullFilePath(id); if (f != null && Path.GetFullPath(f).StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase) && File.Exists(f)) File.Delete(f); }
        public IDisposable BufferedUpdate() => Nothing.It; public void BeginBufferUpdate() { } public void EndBufferUpdate() { }
        public IItemCollection<Game> Games => games; public IItemCollection<Platform> Platforms => platforms; public IItemCollection<Emulator> Emulators { get; } = new Shelf<Emulator>(GameDatabaseCollection.Emulators); public IItemCollection<Genre> Genres => genres; public IItemCollection<Company> Companies => companies; public IItemCollection<Tag> Tags => tags; public IItemCollection<Category> Categories => categories; public IItemCollection<Series> Series => series;
        public IItemCollection<AgeRating> AgeRatings => ages; public IItemCollection<Region> Regions => regions; public IItemCollection<GameSource> Sources => sources; public IItemCollection<GameFeature> Features => features; public IItemCollection<GameScannerConfig> GameScanners { get; } = new Shelf<GameScannerConfig>(GameDatabaseCollection.GameScanners); public IItemCollection<CompletionStatus> CompletionStatuses => statuses;
        public IItemCollection<global::Playnite.ImportExclusionItem> ImportExclusions { get; } = new Shelf<global::Playnite.ImportExclusionItem>(GameDatabaseCollection.ImportExclusions); public IItemCollection<FilterPreset> FilterPresets { get; } = new Shelf<FilterPreset>(GameDatabaseCollection.FilterPresets);
        public bool GetGameMatchesFilter(Game g, FilterPresetSettings f) => GetGameMatchesFilter(g, f, false); public IEnumerable<Game> GetFilteredGames(FilterPresetSettings f) => GetFilteredGames(f, false); public IEnumerable<Game> GetFilteredGames(FilterPresetSettings f, bool fuzzy) => games.Where(g => GetGameMatchesFilter(g, f, fuzzy)).ToList();
        public bool GetGameMatchesFilter(Game g, FilterPresetSettings f, bool fuzzy) => f == null || (!f.Favorite || g.Favorite) && (f.Hidden == g.Hidden) && (string.IsNullOrEmpty(f.Name) || (g.Name ?? "").IndexOf(f.Name, StringComparison.OrdinalIgnoreCase) >= 0) && (f.IsInstalled == f.IsUnInstalled || f.IsInstalled == g.IsInstalled);
    }
}
