using System.IO;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;
using Microsoft.Win32;

namespace Universal.Library;

/// <summary>
/// Games that belong to you but aren't on this PC, plus the smaller stores. Everything comes from files the store apps
/// keep on this PC; only Steam's need the internet, to turn numbers into names.
/// </summary>
internal static class Owned
{
    /// <summary>Descriptions and artwork addresses the stores keep locally, by entry id.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Meta> Seeds = new();
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Common => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    public static List<Entry> All(bool online)
    {
        var all = new List<Entry>();
        foreach (var (n, f) in new (string, Func<IEnumerable<Entry>>)[] { ("steam", () => Steam(online)), ("epic", () => Epic(Path.Combine(Common, @"Epic\EpicGamesLauncher\Data\Catalog\catcache.bin"))), ("gog", () => Gog(Path.Combine(Common, @"GOG.com\Galaxy\storage\galaxy-2.0.db"))), ("ubisoft", () => Ubisoft(UbisoftDir is { } u ? Path.Combine(u, @"cache\configuration\configurations") : "")), ("amazon", () => Amazon(Path.Combine(Local, @"Amazon Games\Data\Games\Sql"))), ("itch", () => Itch(Path.Combine(Roaming, @"itch\db\butler.db"))), ("humble", () => Humble(Path.Combine(Roaming, @"Humble App\config.json"))), ("legacy", () => Legacy(Path.Combine(Roaming, @"legacy-games-launcher\app-state.json"))) })
            try { var l = f().ToList(); if (l.Count > 0) Log.Info($"owned {n}: {l.Count}"); all.AddRange(l); }
            catch (Exception e) { Log.Error("owned " + n, e); }
        return all;
    }

    // ---------- Steam ----------
    sealed class SteamNames { public Dictionary<string, string> Games { get; set; } = []; public HashSet<string> Other { get; set; } = []; public List<string> Account { get; set; } = []; }
    static string NamesPath => Path.Combine(Paths.Cache, "steam-names.json"); static readonly object names = new();

    /// <summary>Minutes and last day played for every Steam game this PC knows about.</summary>
    public static Dictionary<string, (long Seconds, DateTime? Last)> SteamTimes()
    {
        var d = new Dictionary<string, (long, DateTime?)>();
        foreach (var f in SteamUsers().Select(u => Path.Combine(u, "config", "localconfig.vdf")).Where(File.Exists))
            foreach (var (id, s, l) in ParseTimes(File.ReadAllText(f))) d[id] = d.TryGetValue(id, out var o) ? (o.Item1 + s, l > o.Item2 || o.Item2 is null ? l : o.Item2) : (s, l);
        return d;
    }
    internal static IEnumerable<(string Id, long Seconds, DateTime? Last)> ParseTimes(string t)
    {
        // Only the "apps" list is read; the rest of this file is about friends and chat.
        var stack = new List<string>(); string? key = null; string? id = null; long secs = 0; DateTime? last = null;
        foreach (Match m in Regex.Matches(t, "\"((?:[^\"\\\\]|\\\\.)*)\"|[{}]"))
        {
            if (m.Value == "{") { stack.Add(key ?? ""); key = null; if (stack.Count == 6 && stack[4].Equals("apps", StringComparison.OrdinalIgnoreCase)) { id = stack[5]; secs = 0; last = null; } continue; }
            if (m.Value == "}") { if (stack.Count == 6 && id != null) { if ((secs > 0 || last != null) && id.All(char.IsAsciiDigit)) yield return (id, secs, last); id = null; } if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); key = null; continue; }
            var v = m.Groups[1].Value; if (key is null) { key = v; continue; }
            if (id != null && stack.Count == 6 && long.TryParse(v, out var n)) { if (key.Equals("Playtime", StringComparison.OrdinalIgnoreCase)) secs = n * 60; else if (key.Equals("LastPlayed", StringComparison.OrdinalIgnoreCase) && n > 86400) last = DateTimeOffset.FromUnixTimeSeconds(n).LocalDateTime; }
            key = null;
        }
    }
    static IEnumerable<string> SteamUsers() => Stores.SteamDir is { } d && Directory.Exists(Path.Combine(d, "userdata")) ? Directory.GetDirectories(Path.Combine(d, "userdata")).Where(u => Path.GetFileName(u) is not ("0" or "ac" or "anonymous")) : [];

    static IEnumerable<Entry> Steam(bool online)
    {
        SteamNames known; lock (names) known = Json.Load<SteamNames>(NamesPath) ?? new();
        var ids = SteamTimes().Keys.ToHashSet(); ids.UnionWith(known.Account);
        foreach (var u in SteamUsers()) { var c = Path.Combine(u, "config", "librarycache"); if (Directory.Exists(c)) ids.UnionWith(Directory.EnumerateFiles(c, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => n.All(char.IsAsciiDigit))); }
        var ask = ids.Where(i => !known.Games.ContainsKey(i) && !known.Other.Contains(i)).ToList();
        if (online && ask.Count > 0)
        {
            foreach (var chunk in ask.Chunk(50))
                try
                {
                    foreach (var (id, it) in SteamStore.Items(chunk).GetAwaiter().GetResult()) if (it.TryGetProperty("type", out var ty) && ty.GetInt32() == 0 && it.TryGetProperty("name", out var nm)) known.Games[id] = nm.GetString()!; else known.Other.Add(id);
                    foreach (var i in chunk) if (!known.Games.ContainsKey(i)) known.Other.Add(i);
                }
                catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException) { Log.Warn("steam names: " + e.Message); break; }
            lock (names) Json.Save(NamesPath, known);
        }
        return ids.Where(known.Games.ContainsKey).Select(id => new Entry { Id = Util.Hash("steam:" + id), Name = Stores.Trim(known.Games[id]), Kind = Kind.Game, Source = "steam", SteamAppId = id, Installed = false, InstallUri = "steam://install/" + id, Launch = new() { Type = "uri", Target = "steam://rungameid/" + id } });
    }

    /// <summary>The whole account, after the player signed in to Steam in Universal's browser. The token is used once and not kept.</summary>
    public static async Task<int> SteamAccount(string cookies)
    {
        using var q = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://store.steampowered.com/pointssummary/ajaxgetasyncconfig"); q.Headers.TryAddWithoutValidation("Cookie", cookies);
        using var r = await Net.Http.SendAsync(q); r.EnsureSuccessStatusCode(); var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        if (j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object && d.TryGetProperty("webapi_token", out var t) && t.GetString() is { Length: > 0 } token && Regex.Match(cookies, @"steamLoginSecure=(\d{17})") is { Success: true } who)
        {
            var o = await Net.Http.GetFromJsonAsync<JsonElement>($"https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?access_token={Uri.EscapeDataString(token)}&steamid={who.Groups[1].Value}&include_appinfo=true&include_played_free_games=true");
            if (!o.GetProperty("response").TryGetProperty("games", out var games)) return 0;
            lock (names)
            {
                var known = Json.Load<SteamNames>(NamesPath) ?? new(); known.Account = [.. games.EnumerateArray().Select(g => g.GetProperty("appid").GetInt32().ToString())];
                foreach (var g in games.EnumerateArray()) if (g.TryGetProperty("name", out var n)) { var id = g.GetProperty("appid").GetInt32().ToString(); known.Games[id] = n.GetString()!; known.Other.Remove(id); }
                Json.Save(NamesPath, known); return known.Account.Count;
            }
        }
        throw new IOException("Steam doesn't see you as signed in yet.");
    }

    // ---------- Epic ----------
    internal static IEnumerable<Entry> Epic(string file)
    {
        if (!File.Exists(file)) yield break;
        using var doc = JsonDocument.Parse(Convert.FromBase64String(File.ReadAllText(file)));
        foreach (var x in doc.RootElement.EnumerateArray())
        {
            string S(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var cats = x.TryGetProperty("categories", out var cs) ? cs.EnumerateArray().Select(c => c.GetProperty("path").GetString() ?? "").ToList() : [];
            if (!cats.Contains("games") || cats.Any(c => c.StartsWith("addons") || c is "digitalextras" or "engines" or "software") || x.TryGetProperty("mainGameItem", out var mg) && mg.ValueKind == JsonValueKind.Object && mg.TryGetProperty("id", out var mi) && mi.GetString() is { Length: > 0 }) continue;
            if (!x.TryGetProperty("releaseInfo", out var ri) || ri.GetArrayLength() == 0 || !ri[0].TryGetProperty("appId", out var ap) || ap.GetString() is not { Length: > 0 } app || S("title").Length == 0) continue;
            var id = Util.Hash("epic:" + app); var path = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(S("namespace") + ":" + S("id") + ":" + app)}";
            string? Img(params string[] types) => x.TryGetProperty("keyImages", out var ki) ? types.Select(t => ki.EnumerateArray().FirstOrDefault(i => i.TryGetProperty("type", out var ty) && ty.GetString() == t)).Where(i => i.ValueKind == JsonValueKind.Object).Select(i => i.GetProperty("url").GetString()).FirstOrDefault() : null;
            Seeds[id] = new Meta { About = S("description") is { Length: > 40 } a ? a : null, Developers = S("developer") is { Length: > 0 } dv ? [dv] : null, Cover = Img("DieselGameBoxTall", "OfferImageTall"), Hero = Img("DieselGameBox", "OfferImageWide"), From = "Epic Games Store" };
            yield return new Entry { Id = id, Name = Stores.Trim(S("title")), Kind = Kind.Game, Source = "epic", Installed = false, InstallUri = path + "?action=install", Launch = new() { Type = "uri", Target = path + "?action=launch&silent=true" } };
        }
    }

    // ---------- GOG ----------
    internal static IEnumerable<Entry> Gog(string db)
    {
        if (!File.Exists(db)) yield break;
        var pieces = Sqlite.Query(db, "select p.releaseKey k, t.type t, p.value v from GamePieces p join GamePieceTypes t on t.id = p.gamePieceTypeId where t.type in ('title','originalTitle','summary','meta','originalImages') and p.releaseKey in (select releaseKey from LibraryReleases where releaseKey like 'gog\\_%' escape '\\')").GroupBy(r => r["k"]);
        var dlc = Sqlite.Query(db, "select releaseKey k from ReleaseProperties where isDlc = 1").Select(r => r["k"]).ToHashSet(); var time = Sqlite.Query(db, "select releaseKey k, max(minutesInGame) m from GameTimes group by releaseKey").ToDictionary(r => r["k"], r => long.TryParse(r.GetValueOrDefault("m"), out var m) ? m * 60 : 0);
        foreach (var g in pieces.Where(g => !dlc.Contains(g.Key)))
        {
            JsonElement J(string t) => g.FirstOrDefault(r => r["t"] == t) is { } r && r.TryGetValue("v", out var v) ? JsonDocument.Parse(v).RootElement : default;
            string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            List<string>? L(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? [.. v.EnumerateArray().Select(i => i.GetString()!)] : null;
            if ((S(J("title"), "title") ?? S(J("originalTitle"), "title")) is not { } name) continue;
            var pid = g.Key[4..]; var id = Util.Hash("gog:" + pid); var m = J("meta"); var im = J("originalImages");
            Seeds[id] = new Meta { About = S(J("summary"), "summary"), Genres = L(m, "genres"), Tags = L(m, "themes"), Developers = L(m, "developers"), Publishers = L(m, "publishers"), Released = m.ValueKind == JsonValueKind.Object && m.TryGetProperty("releaseDate", out var rd) && rd.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(rd.GetInt64()).ToString("yyyy-MM-dd") : null, Critic = m.ValueKind == JsonValueKind.Object && m.TryGetProperty("criticsScore", out var cr) && cr.ValueKind == JsonValueKind.Number ? (int)cr.GetDouble() : null, Cover = Plain(S(im, "verticalCover")), Hero = Plain(S(im, "background")), From = "GOG" };
            yield return new Entry { Id = id, Name = Stores.Trim(name), Kind = Kind.Game, Source = "gog", Installed = false, InstallUri = "goggalaxy://openGameView/" + pid, StorePlay = time.GetValueOrDefault(g.Key), Launch = new() { Type = "uri", Target = "goggalaxy://openGameView/" + pid } };
        }
        static string? Plain(string? u) => u?.Replace(".webp", ".jpg"); // the same address serves either format
    }

    // ---------- Ubisoft ----------
    static string? UbisoftDir => Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Ubisoft\Launcher", "InstallDir", null) as string;
    internal static IEnumerable<Entry> Ubisoft(string file)
    {
        if (!File.Exists(file)) yield break;
        foreach (var (id, y) in Records(File.ReadAllBytes(file)))
        {
            if (!y.Contains("start_game:") || Regex.IsMatch(y, @"^\s*is_(dlc|ulc):\s*(yes|true)", RegexOptions.Multiline)) continue;
            string? K(string k) => Regex.Match(y, $@"^\s+{k}:\s*""?(.*?)""?\s*$", RegexOptions.Multiline) is { Success: true } m && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;
            var name = K("name"); if (name != null && Regex.IsMatch(name, @"^(l\d+|GAMENAME|NAME)$", RegexOptions.IgnoreCase)) name = K(name);
            if (name is null) continue;
            yield return new Entry { Id = Util.Hash("ubisoft:" + id), Name = Stores.Trim(name), Kind = Kind.Game, Source = "ubisoft", Installed = false, InstallUri = "uplay://install/" + id, Launch = new() { Type = "uri", Target = $"uplay://launch/{id}/0" } };
        }
        // Each record is a small protobuf: field 1 is the product id, 2 the launch id, 3 the YAML that describes it.
        static IEnumerable<(ulong, string)> Records(byte[] b)
        {
            var i = 0; ulong V(ref int p) { ulong v = 0; for (var s = 0; p < b.Length; s += 7) { var x = b[p++]; v |= (ulong)(x & 127) << s; if (x < 128) break; } return v; }
            while (i < b.Length)
            {
                var tag = V(ref i); if (tag != 0x0A) yield break; var end = (int)V(ref i) + i; if (end > b.Length) yield break;
                ulong a = 0, l = 0; string? y = null;
                while (i < end) { var t = V(ref i); if ((t & 7) == 0) { var v = V(ref i); if (t >> 3 == 1) a = v; else if (t >> 3 == 2) l = v; } else if ((t & 7) == 2) { var n = (int)V(ref i); if (i + n > end) break; if (t >> 3 == 3) y = Encoding.UTF8.GetString(b, i, n); i += n; } else break; }
                i = end; if (y != null) yield return (l != 0 ? l : a, y);
            }
        }
    }

    // ---------- Amazon, itch, Humble: installed and not ----------
    internal static IEnumerable<Entry> Amazon(string dir)
    {
        var own = Path.Combine(dir, "GameProductInfo.sqlite"); var got = Path.Combine(dir, "GameInstallInfo.sqlite");
        var here = File.Exists(got) ? Sqlite.Query(got, "select * from DbSet where Installed = 1") : [];
        foreach (var r in here.Where(r => Directory.Exists(r.GetValueOrDefault("InstallDirectory")))) yield return Make(r["Id"], r["ProductTitle"], r["InstallDirectory"]);
        if (File.Exists(own)) foreach (var r in Sqlite.Query(own, "select * from DbSet")) if ((r.GetValueOrDefault("ProductIdStr") ?? r.GetValueOrDefault("Id")) is { } id && r.GetValueOrDefault("ProductTitle") is { } t && !here.Any(h => h["Id"] == id)) yield return Make(id, t, null);
        static Entry Make(string id, string name, string? at) => new() { Id = Util.Hash("amazon:" + id), Name = Stores.Trim(name), Kind = Kind.Game, Source = "amazon", Installed = at != null, InstallDir = at, InstallUri = "amazon-games://install/" + id, Launch = new() { Type = "uri", Target = "amazon-games://play/" + id } };
    }
    internal static IEnumerable<Entry> Itch(string db)
    {
        if (!File.Exists(db)) yield break;
        var caves = Sqlite.Query(db, "select c.id cave, c.game_id id, c.seconds_run secs, c.custom_install_folder custom, c.install_folder_name folder, l.path root from caves c left join install_locations l on l.id = c.install_location_id").GroupBy(c => c["id"]).ToDictionary(g => g.Key, g => g.First());
        foreach (var g in Sqlite.Query(db, "select g.id, g.title, g.short_text, g.cover_url, g.published_at from games g where g.classification in ('game','tool') and (g.id in (select game_id from caves) or g.id in (select game_id from download_keys))"))
        {
            var id = Util.Hash("itch:" + g["id"]); var c = caves.GetValueOrDefault(g["id"]); var at = c?.GetValueOrDefault("custom") is { Length: > 0 } cu ? cu : c?.GetValueOrDefault("root") is { } root && c.GetValueOrDefault("folder") is { } f ? Path.Combine(root, f) : null;
            Seeds[id] = new Meta { About = g.GetValueOrDefault("short_text"), Cover = g.GetValueOrDefault("cover_url"), Released = g.GetValueOrDefault("published_at") is { Length: >= 10 } p ? p[..10] : null, From = "itch.io" };
            yield return new Entry { Id = id, Name = Stores.Trim(g["title"]), Kind = Kind.Game, Source = "itch", Installed = c != null, InstallDir = Directory.Exists(at) ? at : null, StorePlay = long.TryParse(c?.GetValueOrDefault("secs"), out var s) ? s : 0, InstallUri = $"itch://install?game_id={g["id"]}", Launch = new() { Type = "uri", Target = c != null ? $"itch://caves/{c["cave"]}/launch" : "itch://games/" + g["id"] } };
        }
    }
    /// <summary>Games are in bundles, and the account lists which bundles it has. Its own app does the installing.</summary>
    internal static IEnumerable<Entry> Legacy(string file, string? app = null)
    {
        if (!File.Exists(file)) yield break; app ??= Store.Clients.Exe("legacy"); if (app is null) yield break; using var doc = JsonDocument.Parse(File.ReadAllText(file));
        static JsonElement? At(JsonElement? x, params string[] path) { foreach (var k in path) { if (x is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty(k, out var v)) return null; x = v; } return x; } static IEnumerable<JsonElement> L(JsonElement? x) => x is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
        var r = doc.RootElement; var mine = L(At(r, "user", "giveawayDownloads")).Concat(L(At(r, "user", "profile", "downloads"))).Select(d => At(d, "product_id") is { } v ? v.ToString() : "").ToHashSet(); var seen = new HashSet<string>();
        foreach (var b in L(At(r, "siteData", "catalog")).Concat(L(At(r, "siteData", "giveawayCatalog"))).Where(b => At(b, "id") is { } v && mine.Contains(v.ToString())))
            foreach (var g in L(At(b, "games")))
            {
                string? S(string k) => At(g, k) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s ? s : null; if (S("installer_uuid") is not { } uuid || S("game_name") is not { } name || !seen.Add(uuid)) continue; var id = Stores.LegacyId(uuid);
                Seeds[id] = new Meta { About = S("game_description") is { } d ? SteamStore.Plain(d) : null, Cover = S("game_coverart"), From = "Legacy Games" };
                yield return new Entry { Id = id, Name = Stores.Trim(name), Kind = Kind.Game, Source = "legacy", Installed = false, InstallUri = app, Launch = new() { Type = "uri", Target = app } };
            }
    }
    internal static IEnumerable<Entry> Humble(string file)
    {
        if (!File.Exists(file)) yield break;
        using var doc = JsonDocument.Parse(File.ReadAllText(file)); if (!doc.RootElement.TryGetProperty("game-collection-4", out var l) || l.ValueKind != JsonValueKind.Array) yield break;
        foreach (var x in l.EnumerateArray())
        {
            string? S(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            if (S("machineName") is not { } mn || S("gameName") is not { } name) continue; var have = S("status") is "installed" or "downloaded"; var id = Util.Hash("humble:" + mn);
            Seeds[id] = new Meta { About = S("description") is { } d ? SteamStore.Plain(d) : null, Cover = S("imagePath"), From = "Humble" };
            yield return new Entry { Id = id, Name = Stores.Trim(name), Kind = Kind.Game, Source = "humble", Installed = have, InstallDir = have && Directory.Exists(S("filePath")) ? S("filePath") : null, InstallUri = "humble://download/" + mn, UninstallUri = "humble://uninstall/" + mn, Launch = new() { Type = "uri", Target = "humble://launch/" + mn } };
        }
    }
}

/// <summary>Steam's public store data. No key or account needed.</summary>
internal static class SteamStore
{
    static readonly SemaphoreSlim one = new(1);
    public static async Task<Dictionary<string, JsonElement>> Items(IEnumerable<string> ids)
    {
        var ask = JsonSerializer.Serialize(new { ids = ids.Select(i => new { appid = uint.Parse(i) }), context = new { language = "english", country_code = "US" }, data_request = new { include_reviews = true, include_basic_info = true, include_tag_count = 10, include_release = true, include_assets = true, include_screenshots = true, include_ratings = true } });
        await one.WaitAsync();
        try
        {
            var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(ask)); await Task.Delay(300);
            return j.GetProperty("response").TryGetProperty("store_items", out var l) ? l.EnumerateArray().Where(i => i.TryGetProperty("success", out var s) && s.GetInt32() == 1 && i.TryGetProperty("appid", out _)).GroupBy(i => i.GetProperty("appid").GetUInt32().ToString()).ToDictionary(g => g.Key, g => g.First().Clone()) : [];
        }
        finally { one.Release(); }
    }

    static readonly Dictionary<int, string> Features = new() { [2] = "Single-player", [1] = "Multiplayer", [20] = "MMO", [9] = "Co-op", [38] = "Online co-op", [36] = "Online versus", [24] = "Same screen", [37] = "Same screen", [39] = "Same screen", [44] = "Remote Play Together", [27] = "Cross-platform play", [28] = "Full controller support", [18] = "Some controller support", [22] = "Achievements", [23] = "Cloud saves", [53] = "VR", [54] = "VR", [31] = "VR", [61] = "HDR" };
    static readonly HashSet<string> Genres = ["Action", "Adventure", "Casual", "Racing", "RPG", "Simulation", "Sports", "Strategy", "Platformer", "Puzzle", "Shooter", "Fighting", "Horror", "Stealth", "Survival", "Rhythm", "Visual Novel", "Card Game", "Board Game", "Pinball", "Arcade", "Tower Defense", "Roguelike", "Metroidvania", "MMORPG", "Point & Click", "Shoot 'Em Up", "Beat 'em up", "Hack and Slash", "City Builder", "FPS", "Party Game", "Trivia", "Education"];
    static Dictionary<int, string>? tags;
    static async Task<Dictionary<int, string>> Tags()
    {
        if (tags != null) return tags; var f = Path.Combine(Paths.Cache, "steam-tags.json");
        if (Json.Load<Dictionary<int, string>>(f) is { Count: > 0 } t && File.GetLastWriteTime(f) > DateTime.Now.AddDays(-30)) return tags = t;
        var j = await Net.Http.GetFromJsonAsync<JsonElement>("https://api.steampowered.com/IStoreService/GetTagList/v1?language=english");
        tags = j.GetProperty("response").GetProperty("tags").EnumerateArray().DistinctBy(x => x.GetProperty("tagid").GetInt32()).ToDictionary(x => x.GetProperty("tagid").GetInt32(), x => x.GetProperty("name").GetString()!); Json.Save(f, tags); return tags;
    }

    /// <summary>The wide picture at twice the usual size, for big screens. Many games have one.</summary>
    public static string? Large(JsonElement x) => x.TryGetProperty("assets", out var a) && a.TryGetProperty("library_hero_2x", out var h) && a.TryGetProperty("asset_url_format", out var f) && h.GetString() is { } name && f.GetString() is { } fmt ? "https://shared.steamstatic.com/store_item_assets/" + fmt.Replace("${FILENAME}", name) : null;
    public static async Task<Meta> Read(string appid, JsonElement x) => Read(appid, x, await Tags());
    internal static Meta Read(string appid, JsonElement x, Dictionary<int, string> tagNames)
    {
        JsonElement P(JsonElement e, params string[] path) { foreach (var k in path) if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(k, out e)) return default; return e; }
        List<string>? Names(string k) => P(x, "basic_info", k) is { ValueKind: JsonValueKind.Array } a && a.GetArrayLength() > 0 ? [.. a.EnumerateArray().Select(i => i.GetProperty("name").GetString()!).Distinct()] : null;
        var t = P(x, "tagids") is { ValueKind: JsonValueKind.Array } ta ? ta.EnumerateArray().Select(i => tagNames.GetValueOrDefault(i.GetInt32())).OfType<string>().ToList() : [];
        var f = new[] { "supported_player_categoryids", "feature_categoryids", "controller_categoryids" }.SelectMany(k => P(x, "categories", k) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Select(i => Features.GetValueOrDefault(i.GetInt32())) : []).OfType<string>().Distinct().ToList();
        string? Asset(string k) => P(x, "assets", k) is { ValueKind: JsonValueKind.String } a && P(x, "assets", "asset_url_format").GetString() is { } fmt ? "https://shared.steamstatic.com/store_item_assets/" + fmt.Replace("${FILENAME}", a.GetString()) : null;
        var when = P(x, "release", "original_release_date") is { ValueKind: JsonValueKind.Number } o && o.GetInt64() > 0 ? o : P(x, "release", "steam_release_date");
        return new Meta
        {
            SteamId = appid, About = P(x, "basic_info", "short_description") is { ValueKind: JsonValueKind.String } d ? Plain(d.GetString()!) : null, Developers = Names("developers"), Publishers = Names("publishers"), Series = Names("franchises")?.Where(s => !(Names("developers") ?? []).Concat(Names("publishers") ?? []).Any(d => d.StartsWith(s, StringComparison.OrdinalIgnoreCase) || s.StartsWith(d, StringComparison.OrdinalIgnoreCase))).ToList() is { Count: > 0 } sr ? sr : null,
            Genres = t.Where(Genres.Contains).Take(4).ToList() is { Count: > 0 } g ? g : null, Tags = t.Where(n => !Genres.Contains(n)).Take(6).ToList() is { Count: > 0 } tl ? tl : null, Features = f.Count > 0 ? f : null,
            Released = when.ValueKind == JsonValueKind.Number ? DateTimeOffset.FromUnixTimeSeconds(when.GetInt64()).ToString("yyyy-MM-dd") : null, Community = P(x, "reviews", "summary_filtered", "percent_positive") is { ValueKind: JsonValueKind.Number } pc && P(x, "reviews", "summary_filtered", "review_count").GetInt32() >= 10 ? pc.GetInt32() : null,
            Age = P(x, "game_rating", "type") is { ValueKind: JsonValueKind.String } rt && P(x, "game_rating", "rating") is { ValueKind: JsonValueKind.String } rr ? $"{rt.GetString()!.ToUpperInvariant()} {rr.GetString()!.ToUpperInvariant()}" : null,
            Shots = P(x, "screenshots", "all_ages_screenshots") is { ValueKind: JsonValueKind.Array } ss ? [.. ss.EnumerateArray().Take(8).Select(i => "https://shared.steamstatic.com/store_item_assets/" + i.GetProperty("filename").GetString())] : null,
            Cover = Asset("library_capsule"), Hero = Asset("library_hero"), Links = [new() { Name = "Steam page", Url = "https://store.steampowered.com/app/" + appid }], From = "Steam",
        };
    }
    public static string Plain(string html) => System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<br\s*/?>|</p>|</li>", "\n"), "<[^>]+>", "")).Trim();

    /// <summary>Things only the older, slower endpoint knows.</summary>
    public static async Task<(int? Critic, string? Site)> Slow(string appid)
    {
        var j = await Net.Http.GetFromJsonAsync<JsonElement>($"https://store.steampowered.com/api/appdetails?appids={appid}&l=english");
        if (!j.TryGetProperty(appid, out var x) || !x.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) return default;
        return (d.TryGetProperty("metacritic", out var m) ? m.GetProperty("score").GetInt32() : null, d.TryGetProperty("website", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() : null);
    }
}
