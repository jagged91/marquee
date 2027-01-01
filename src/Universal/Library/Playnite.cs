using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiteDB;
using Universal.Core;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Universal.Library;

/// <summary>Reads somebody's Playnite library, from copies of its files. Nothing in Playnite's folder is opened for writing.</summary>
internal static class Playnite
{
    public static string Home { get; } = Environment.GetEnvironmentVariable("UNIVERSAL_PLAYNITE_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite");
    public static List<PlayniteImport.Game> Games(string dir)
    {
        var lib = Path.Combine(dir, "library");
        try { if (Json.Load<Place>(Path.Combine(dir, "config.json"))?.DatabasePath is { Length: > 0 } p) { p = Environment.ExpandEnvironmentVariables(p.Replace("{PlayniteDir}", File.Exists(Path.Combine(dir, "Playnite.DesktopApp.exe")) ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite"))); if (Directory.Exists(p)) lib = p; } } catch (System.Text.Json.JsonException) { }
        if (!File.Exists(Path.Combine(lib, "games.db"))) throw new IOException("There's no Playnite library on this PC.");
        var temp = Path.Combine(Path.GetTempPath(), "universal-playnite-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            List<BsonDocument> All(string n)
            {
                var f = Path.Combine(lib, n + ".db"); if (!File.Exists(f)) return new List<BsonDocument>(); var t = Path.Combine(temp, n + ".db");
                try { using (var a = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var b = File.Create(t)) a.CopyTo(b); } catch (IOException) { throw new IOException("Playnite is using its library. Close Playnite and try again."); }
                using (var db = new LiteDatabase("Filename=" + t + ";Upgrade=true")) { var c = db.GetCollectionNames().FirstOrDefault(x => !x.EndsWith("Settings")); return c == null ? new List<BsonDocument>() : db.GetCollection(c).FindAll().ToList(); }
            }
            Dictionary<Guid, string> Names(string n) => All(n).ToDictionary(x => x["_id"].AsGuid, x => x["Name"].AsString);
            var genres = Names("genres"); var tags = Names("tags"); var features = Names("features"); var companies = Names("companies"); var series = Names("series"); var ages = Names("ageratings"); var regions = Names("regions"); var categories = Names("categories"); var statuses = Names("completionstatuses"); var platforms = All("platforms").ToDictionary(x => x["_id"].AsGuid, x => S(x, "SpecificationId") ?? "");
            var plain = All("games");
            return JsonSerializer.SerializeToElement(plain.Select(g =>
            {
                List<string>? L(string k, Dictionary<Guid, string> d) => g[k].IsArray ? g[k].AsArray.Where(x => x.IsGuid && d.ContainsKey(x.AsGuid)).Select(x => d[x.AsGuid]).ToList() is var r && r.Count > 0 ? r : null : null; int? N(string k) => g[k].IsNumber ? g[k].AsInt32 : (int?)null; long N64(string k) => g[k].IsNumber ? g[k].AsInt64 : 0; string? File_(string k) => S(g, k) is string f ? f.StartsWith("http") ? f : Path.Combine(lib, "files", f) : null; DateTime? D(string k) => g[k].IsDateTime ? g[k].AsDateTime : (DateTime?)null; string? One(string k, Dictionary<Guid, string> d) => g[k].IsGuid && d.TryGetValue(g[k].AsGuid, out var v) ? v : null;
                var home = S(g, "InstallDirectory"); string? X(string? s) => s?.Replace("{InstallDir}", home?.TrimEnd('\\')).Replace("\\\\", "\\");
                return (object)new
                {
                    name = S(g, "Name"), sort = S(g, "SortingName"), plugin = g["PluginId"].IsGuid && g["PluginId"].AsGuid != Guid.Empty ? g["PluginId"].AsGuid.ToString() : null, storeId = S(g, "GameId"), system = L("PlatformIds", platforms)?.FirstOrDefault(), folder = home, installed = B(g, "IsInstalled"), roms = g["Roms"].IsArray ? g["Roms"].AsArray.Select(r => X(S(r.AsDocument, "Path"))).ToList() : null,
                    played = N64("Playtime"), count = N64("PlayCount"), last = D("LastActivity"), added = D("Added"), fav = B(g, "Favorite"), hidden = B(g, "Hidden"), status = One("CompletionStatusId", statuses), notes = S(g, "Notes"), score = N("UserScore"), lists = L("CategoryIds", categories), hdr = B(g, "EnableSystemHdr"),
                    facts = new { about = S(g, "Description"), genres = L("GenreIds", genres), tags = L("TagIds", tags), features = L("FeatureIds", features), developers = L("DeveloperIds", companies), publishers = L("PublisherIds", companies), series = L("SeriesIds", series), regions = L("RegionIds", regions), age = L("AgeRatingIds", ages)?[0], released = Released(S(g, "ReleaseDate")), critic = N("CriticScore"), community = N("CommunityScore"), links = g["Links"].IsArray ? g["Links"].AsArray.Select(x => new { name = S(x.AsDocument, "Name") ?? "Link", url = S(x.AsDocument, "Url") }).Where(x => x.url?.StartsWith("http") == true).ToList() : null, cover = File_("CoverImage"), hero = File_("BackgroundImage") },
                    actions = g["GameActions"].IsArray ? g["GameActions"].AsArray.Select(a => a.AsDocument).Where(a => S(a, "Type") is string t && t != "Emulator").Select(a => new { name = S(a, "Name") ?? "Play", type = S(a, "Type") == "URL" ? "url" : S(a, "Type") == "Script" ? "script" : "file", target = S(a, "Type") == "Script" ? S(a, "Script") : X(S(a, "Path")), args = X(S(a, "Arguments")), cwd = X(S(a, "WorkingDir")), play = B(a, "IsPlayAction") }).Where(a => a.target != null).ToList() : null,
                };
            }).ToList(), Json.Opt).Deserialize<List<PlayniteImport.Game>>(Json.Opt) ?? [];
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }
    sealed class Place { public string? DatabasePath { get; set; } }
    static bool B(BsonDocument d, string k) => d[k].IsBoolean && d[k].AsBoolean;
    static string? S(BsonDocument d, string k) => d[k].IsString && d[k].AsString.Trim().Length > 0 ? d[k].AsString : null;
    static string? Released(string? s) => s is null ? null : string.Join("-", s.Split('-').Select((x, i) => i == 0 ? x : x.PadLeft(2, '0')));

    /// <summary>Descriptions arrive as web pages. Universal shows plain text.</summary>
    public static string? Plain(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null; var s = html;
        if (Regex.IsMatch(s, "<[a-zA-Z/]")) { s = Regex.Replace(s, @"<(script|style)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s*\n\s*", " "); s = Regex.Replace(s, @"<li\b[^>]*>", "\n• ", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"</?(p|h\d|div|ul|ol|table|tr)\b[^>]*>", "\n\n", RegexOptions.IgnoreCase); s = Regex.Replace(s, "<[^>]+>", ""); }
        s = WebUtility.HtmlDecode(s).Replace("\r", "").Replace('\u00a0', ' '); s = Regex.Replace(s, @"[ \t]*\n[ \t]*", "\n"); s = Regex.Replace(s, @"\n{3,}", "\n\n").Trim(); return s.Length == 0 ? null : s;
    }
    public static Meta? Read(JsonElement j, string from)
    {
        if (j.ValueKind != JsonValueKind.Object || j.Deserialize<Meta>(Json.Opt) is not { } m) return null; m.About = Plain(m.About); if (m.About != null) m.From = from; m.Critic = m.Critic is > 0 and <= 100 ? m.Critic : null; m.Community = m.Community is > 0 and <= 100 ? m.Community : null;
        m.Genres = m.Genres?.SelectMany(MetaService.Genre).Distinct().Take(6).ToList(); m.Features = m.Features?.Select(Feature).Distinct().ToList(); m.Links = m.Links?.Where(l => Uri.TryCreate(l.Url, UriKind.Absolute, out _)).DistinctBy(l => l.Url).Take(12).ToList(); return m;
    }
    /// <summary>Playnite and Steam have different words for the same thing, and filters should only list one.</summary>
    static string Feature(string f) => f.ToLowerInvariant() switch { "single player" or "singleplayer" => "Single-player", "multi-player" or "multiplayer" => "Multiplayer", "co-operative" or "co-op" or "coop" or "cooperative" => "Co-op", "split screen" or "splitscreen" or "shared/split screen" => "Same screen", _ => f };
}
