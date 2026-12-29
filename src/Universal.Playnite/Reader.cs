using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB;
using Newtonsoft.Json.Linq;

namespace Universal.Playnite
{
    /// <summary>Reads somebody's Playnite library, from copies of its files. Nothing in Playnite's folder is opened for writing.</summary>
    static class Reader
    {
        public static object Read(string dir)
        {
            dir = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite"); var lib = Path.Combine(dir, "library");
            try { var c = Path.Combine(dir, "config.json"); if (File.Exists(c) && (string)JObject.Parse(File.ReadAllText(c))["DatabasePath"] is string p && p.Length > 0) { p = Environment.ExpandEnvironmentVariables(p.Replace("{PlayniteDir}", File.Exists(Path.Combine(dir, "Playnite.DesktopApp.exe")) ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite"))); if (Directory.Exists(p)) lib = p; } } catch (Newtonsoft.Json.JsonException) { }
            if (!File.Exists(Path.Combine(lib, "games.db"))) throw new FileNotFoundException("There's no Playnite library on this PC.");
            var temp = Path.Combine(Path.GetTempPath(), "universal-playnite-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
            try
            {
                List<BsonDocument> All(string n)
                {
                    var f = Path.Combine(lib, n + ".db"); if (!File.Exists(f)) return new List<BsonDocument>(); var t = Path.Combine(temp, n + ".db");
                    try { using (var a = new FileStream(f, System.IO.FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var b = File.Create(t)) a.CopyTo(b); } catch (IOException) { throw new IOException("Playnite is using its library. Close Playnite and try again."); }
                    using (var db = new LiteDatabase("Filename=" + t + ";Upgrade=true")) { var c = db.GetCollectionNames().FirstOrDefault(x => !x.EndsWith("Settings")); return c == null ? new List<BsonDocument>() : db.GetCollection(c).FindAll().ToList(); }
                }
                Dictionary<Guid, string> Names(string n) => All(n).ToDictionary(x => x["_id"].AsGuid, x => x["Name"].AsString);
                var genres = Names("genres"); var tags = Names("tags"); var features = Names("features"); var companies = Names("companies"); var series = Names("series"); var ages = Names("ageratings"); var regions = Names("regions"); var categories = Names("categories"); var sources = Names("sources"); var statuses = Names("completionstatuses"); var platforms = All("platforms").ToDictionary(x => x["_id"].AsGuid, x => S(x, "SpecificationId"));
                var plain = All("games"); var blank = plain.Count == 0 ? null : plain[0];
                return new { games = plain.Select(g =>
                {
                    List<string> L(string k, Dictionary<Guid, string> d) => g[k].IsArray ? g[k].AsArray.Where(x => x.IsGuid && d.ContainsKey(x.AsGuid)).Select(x => d[x.AsGuid]).ToList() is var r && r.Count > 0 ? r : null : null; int? N(string k) => g[k].IsNumber ? g[k].AsInt32 : (int?)null; long N64(string k) => g[k].IsNumber ? g[k].AsInt64 : 0; string File_(string k) => S(g, k) is string f ? f.StartsWith("http") ? f : Path.Combine(lib, "files", f) : null; DateTime? D(string k) => g[k].IsDateTime ? g[k].AsDateTime : (DateTime?)null; string One(string k, Dictionary<Guid, string> d) => g[k].IsGuid && d.TryGetValue(g[k].AsGuid, out var v) ? v : null;
                    var home = S(g, "InstallDirectory"); string X(string s) => s?.Replace("{InstallDir}", home?.TrimEnd('\\')).Replace("\\\\", "\\");
                    return (object)new
                    {
                        name = S(g, "Name"), sort = S(g, "SortingName"), plugin = g["PluginId"].IsGuid && g["PluginId"].AsGuid != Guid.Empty ? g["PluginId"].AsGuid.ToString() : null, storeId = S(g, "GameId"), source = One("SourceId", sources), system = L("PlatformIds", platforms)?.FirstOrDefault(), folder = home, installed = g["IsInstalled"].AsBoolean, roms = g["Roms"].IsArray ? g["Roms"].AsArray.Select(r => X(S(r.AsDocument, "Path"))).ToList() : null,
                        played = N64("Playtime"), count = N64("PlayCount"), last = D("LastActivity"), added = D("Added"), fav = g["Favorite"].AsBoolean, hidden = g["Hidden"].AsBoolean, status = One("CompletionStatusId", statuses), notes = S(g, "Notes"), score = N("UserScore"), lists = L("CategoryIds", categories), hdr = g["EnableSystemHdr"].AsBoolean,
                        facts = new { about = S(g, "Description"), genres = L("GenreIds", genres), tags = L("TagIds", tags), features = L("FeatureIds", features), developers = L("DeveloperIds", companies), publishers = L("PublisherIds", companies), series = L("SeriesIds", series), regions = L("RegionIds", regions), age = L("AgeRatingIds", ages)?[0], released = Released(S(g, "ReleaseDate")), critic = N("CriticScore"), community = N("CommunityScore"), links = g["Links"].IsArray ? g["Links"].AsArray.Select(x => new { name = S(x.AsDocument, "Name") ?? "Link", url = S(x.AsDocument, "Url") }).Where(x => x.url?.StartsWith("http") == true).ToList() : null, cover = File_("CoverImage"), hero = File_("BackgroundImage") },
                        actions = g["GameActions"].IsArray ? g["GameActions"].AsArray.Select(a => a.AsDocument).Where(a => S(a, "Type") is string t && t != "Emulator").Select(a => new { name = S(a, "Name") ?? "Play", type = S(a, "Type") == "URL" ? "url" : S(a, "Type") == "Script" ? "script" : "file", target = S(a, "Type") == "Script" ? S(a, "Script") : X(S(a, "Path")), args = X(S(a, "Arguments")), cwd = X(S(a, "WorkingDir")), play = a["IsPlayAction"].AsBoolean }).Where(a => a.target != null).ToList() : null,
                        before = S(g, "PreScript"), started = S(g, "GameStartedScript"), after = S(g, "PostScript"),
                    };
                }).ToList() };
            }
            finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
        }
        static string S(BsonDocument d, string k) => d[k].IsString && d[k].AsString.Trim().Length > 0 ? d[k].AsString : null;
        static string Released(string s) => s == null ? null : string.Join("-", s.Split('-').Select((x, i) => i == 0 ? x : x.PadLeft(2, '0')));
    }
}
