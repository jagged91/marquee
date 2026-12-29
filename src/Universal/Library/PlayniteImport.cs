using System.IO;
using System.Text.Json;
using Universal.Core;

namespace Universal.Library;

/// <summary>Carries a Playnite library over: play time, favourites, notes, lists, descriptions and pictures. Playnite's own files are only read.</summary>
internal sealed class PlayniteImport(LibraryService lib, MetaService meta, ArtService art, Settings settings, PlayniteHost host)
{
    internal sealed class Game
    {
        public string Name { get; set; } = ""; public string? Sort { get; set; } public string? Plugin { get; set; } public string? StoreId { get; set; } public string? System { get; set; } public string? Folder { get; set; } public bool Installed { get; set; } public List<string>? Roms { get; set; }
        public long Played { get; set; } public int Count { get; set; } public DateTime? Last { get; set; } public DateTime? Added { get; set; } public bool Fav { get; set; } public bool Hidden { get; set; } public string? Status { get; set; } public string? Notes { get; set; } public int? Score { get; set; } public List<string>? Lists { get; set; } public bool Hdr { get; set; }
        public JsonElement Facts { get; set; } public List<Way>? Actions { get; set; }
    }
    internal sealed class Way { public string Name { get; set; } = ""; public string Type { get; set; } = "file"; public string Target { get; set; } = ""; public string? Args { get; set; } public string? Cwd { get; set; } public bool Play { get; set; } }
    internal const string Steam = "cb91dfc9-b977-43bf-8e70-55f46e410fab";
    public static bool Here => PlayniteHost.Works && Directory.Exists(Path.Combine(PlayniteHost.Home, "library")) || File.Exists(Path.Combine(PlayniteHost.Home, "config.json"));

    List<Game>? seen; DateTime seenAt;
    async Task<List<Game>> Read()
    {
        if (seen != null && seenAt > DateTime.Now.AddMinutes(-10)) return seen; var r = await host.Once("read", new { dir = PlayniteHost.Home }, 120);
        seen = r.GetProperty("games").Deserialize<List<Game>>(Json.Opt) ?? []; seenAt = DateTime.Now; Log.Info($"playnite library: {seen.Count} games"); return seen;
    }

    /// <summary>Playnite's name for a status in Universal's words. Null when it says nothing.</summary>
    internal static string? Status(string? s, List<string> mine) => s is null || s.Equals("Not Played", StringComparison.OrdinalIgnoreCase) || s.Equals("Played", StringComparison.OrdinalIgnoreCase) ? null
        : mine.FirstOrDefault(m => m.Equals(s, StringComparison.OrdinalIgnoreCase)) ?? (s.ToLowerInvariant() switch { "plan to play" => "Want to play", "on hold" => "On hold", "abandoned" => "Gave up", _ => null } is { } k && mine.Contains(k) ? k : s);

    /// <summary>Which game here is which game there. A store's own number settles it, then the file, then the name on the same system.</summary>
    internal static List<(Game From, Entry To)> Match(List<Game> theirs, List<Entry> ours)
    {
        var steam = new Dictionary<string, Entry>(); var files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase); var names = new Dictionary<string, Entry>(); var l = new List<(Game, Entry)>();
        foreach (var e in ours.Where(e => Kind.Playable(e.EffectiveKind)).OrderByDescending(e => e.Installed))
        {
            if (e.SteamAppId != null) steam.TryAdd(e.SteamAppId, e); if (e.Kind != Kind.Rom && e.Launch.Type == "exe") files.TryAdd(e.Launch.Target, e); foreach (var f in e.Files ?? []) files.TryAdd(f.Path, e);
            foreach (var n in new[] { e.Name, e.CustomName }) if (n != null) names.TryAdd(Where(e.Kind == Kind.Rom ? e.System : null) + Titles.Key(n), e);
        }
        foreach (var g in theirs)
        {
            var e = g.Plugin == Steam && g.StoreId != null ? steam.GetValueOrDefault(g.StoreId) : null;
            e ??= (g.Roms ?? []).Concat((g.Actions ?? []).Where(a => a.Play && a.Type == "file").Select(a => a.Target)).Select(f => files.GetValueOrDefault(f)).FirstOrDefault(x => x != null) ?? names.GetValueOrDefault(Where(g.System) + Titles.Key(g.Name)); if (e != null) l.Add((g, e));
        }
        return l;
        static string Where(string? s) => (s is null or "pc_windows" ? "pc" : s) + "|";
    }

    /// <summary>What there is to bring over, before anything changes.</summary>
    public async Task<object> Look()
    {
        var all = await Read(); var got = Match(all, lib.All); var hit = got.Select(x => x.From).ToHashSet(); var rest = all.Where(g => !hit.Contains(g)).ToList();
        return new { games = all.Count, matched = got.Count, played = got.Count(x => x.From.Played > 0), seconds = got.Sum(x => x.From.Played), favs = got.Count(x => x.From.Fav), hidden = got.Count(x => x.From.Hidden), lists = got.Count(x => x.From.Lists?.Count > 0), about = got.Count(x => x.From.Facts.ValueKind == JsonValueKind.Object && x.From.Facts.TryGetProperty("about", out _)), covers = got.Count(x => Cover(x.From) != null), missing = rest.Count, add = rest.Count(Addable) };
    }
    static string? Cover(Game g, string what = "cover") => g.Facts.ValueKind == JsonValueKind.Object && g.Facts.TryGetProperty(what, out var c) && c.GetString() is { } f && (f.StartsWith("https://") || File.Exists(f)) ? f : null;
    static bool Addable(Game g) => g.Roms is null or { Count: 0 } && g.Actions?.Any(a => a.Play && (a.Type == "url" || File.Exists(a.Target))) == true;

    public async Task<object> Go(bool pictures, bool add)
    {
        var all = await Read(); Upkeep.Backup(settings); var got = Match(all, lib.All); var hit = got.Select(x => x.From).ToHashSet(); var added = 0;
        if (add) foreach (var g in all.Where(g => !hit.Contains(g) && Addable(g)))
        {
            var a = g.Actions!.First(a => a.Play); var url = a.Type == "url";
            var e = lib.Add(new Entry { Id = Util.Hash("playnite:" + g.Name + a.Target), Name = g.Name, Kind = Kind.Game, Source = "pc", Manual = true, InstallDir = g.Folder is { Length: > 3 } d && Directory.Exists(d) ? Util.Norm(d) : null, Launch = new() { Type = url ? "uri" : "exe", Target = url ? a.Target : Util.Norm(a.Target), Args = a.Args, Cwd = a.Cwd } }); got.Add((g, e)); added++;
        }
        var statuses = got.Select(x => Status(x.From.Status, settings.Statuses)).OfType<string>().Except(settings.Statuses).Distinct().ToList(); if (statuses.Count > 0) { settings.Statuses.AddRange(statuses); settings.Save(); }
        var by = got.GroupBy(x => x.To.Id).ToDictionary(g => g.Key, g => g.Select(x => x.From).ToList());
        lib.UpdateMany(by.Keys, e => { foreach (var g in by[e.Id]) Apply(e, g, settings.Statuses); });
        meta.Fold(by.Select(x => (x.Key, x.Value.Select(g => PlayniteHost.Read(g.Facts, "Playnite")).OfType<Meta>().Aggregate((Meta?)null, (a, b) => a is null ? b : a.With(b)))).Where(x => x.Item2 != null).Select(x => (x.Key, x.Item2!)));
        if (pictures) _ = Task.Run(async () =>
        {
            foreach (var (id, l) in by) foreach (var what in new[] { "cover", "hero" }) if (l.Select(g => Cover(g, what)).FirstOrDefault(c => c != null) is { } f) try { await art.Use(id, what, f); } catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or TaskCanceledException) { Log.Warn($"playnite picture {f}: {e.Message}"); }
            Log.Info("playnite pictures are in");
        });
        else art.Want([.. by.Keys]);
        Log.Info($"playnite: brought in {by.Count} games, added {added}"); return new { games = by.Count, added };
    }
    /// <summary>Nothing the player already did here is lost: numbers take the larger one, choices only fill gaps.</summary>
    internal static void Apply(Entry e, Game g, List<string> statuses)
    {
        e.PlaySeconds = Math.Max(e.PlaySeconds, g.Played); e.PlayCount = Math.Max(e.PlayCount, g.Count); if (g.Last?.ToLocalTime() is { } last && last > (e.LastPlayed ?? default)) e.LastPlayed = last; if (g.Added?.ToLocalTime() is { } at && at < e.Added) e.Added = at;
        e.Favorite |= g.Fav; e.Hidden |= g.Hidden; e.Status ??= Status(g.Status, statuses); e.Notes ??= g.Notes; e.Score ??= g.Score; e.SortName ??= g.Sort; if (g.Hdr) e.Hdr ??= true; if (g.Lists?.Count > 0) e.Lists = [.. (e.Lists ?? []).Union(g.Lists)];
        if (e.Actions is null && g.Actions?.Where(a => !a.Play && a.Type is "file" or "url").Select(a => new PlayAction { Name = a.Name, Type = a.Type, Target = a.Target, Args = a.Args, Cwd = a.Cwd }).ToList() is { Count: > 0 } ways) e.Actions = ways;
    }
}
