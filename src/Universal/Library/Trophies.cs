using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Universal.Library;

/// <summary>
/// Achievements in Steam games, read from what Steam keeps on this PC. No account, and nothing is asked of Steam.
/// It keeps two things: a summary for its library pages, which knows how rare each one is but leaves most of them out, and
/// its own records, which have all of them. Both are used, each for what it's good at.
/// </summary>
internal static class Trophies
{
    /// <summary>Secret means the game doesn't want it known what this one is for yet.</summary>
    internal sealed record One(string Name, string? About, bool Got, DateTime? At, double Share, string? Pic, double Done, double Goal, string Id = "", int Worth = 0, bool Secret = false);
    /// <summary>Everything there is to get in one game. App is the source's own number for it.</summary>
    internal sealed record Set(string App, int Total, int Got, List<One> List, string Source = "steam", string? Name = null, string? Pic = null)
    {
        public string Key => Source + ":" + App;
        public static Set Of(string source, string app, IEnumerable<One> l, string? name = null, string? pic = null) { var all = Sort(l); return new(app, all.Count, all.Count(o => o.Got), all, source, name, pic); }
    }
    /// <summary>Newest first, then what's still to get with the easiest on top.</summary>
    internal static List<One> Sort(IEnumerable<One> l) => [.. l.OrderByDescending(o => o.Got).ThenByDescending(o => o.At).ThenByDescending(o => o.Share)];

    /// <summary>The language names are wanted in, as two letters.</summary>
    public static Func<string> Tongue = () => "en";
    static string Speech => Tongue() switch { "es" => "spanish", "de" => "german", "fr" => "french", "pt" => "brazilian", "it" => "italian", "pl" => "polish", "ru" => "russian", "zh" => "schinese", _ => "english" };

    static string? Stats => Stores.SteamDir is { } d && Path.Combine(d, "appcache", "stats") is var s && Directory.Exists(s) ? s : null;
    static Dictionary<string, string> Folders() => Stores.SteamDir is { } d && Directory.Exists(Path.Combine(d, "userdata")) ? Directory.GetDirectories(Path.Combine(d, "userdata")).Select(u => (User: Path.GetFileName(u), Dir: Path.Combine(u, "config", "librarycache"))).Where(x => Directory.Exists(x.Dir)).ToDictionary(x => x.User, x => x.Dir) : [];
    /// <summary>One set per game. With several accounts on the PC, the one that got furthest.</summary>
    public static Dictionary<string, Set> All()
    {
        var all = Folders().Values.SelectMany(f => Directory.EnumerateFiles(f, "*.json")).Where(f => Path.GetFileNameWithoutExtension(f).All(char.IsAsciiDigit)).Select(Load).OfType<Set>().GroupBy(s => s.App).ToDictionary(g => g.Key, g => g.MaxBy(s => s.Got)!);
        // The summary is only as new as the last look at the game's page in Steam. The records are from the last time it was played.
        if (Stats is { } dir) foreach (var app in Directory.EnumerateFiles(dir, "UserGameStats_*.bin").Select(f => (f, App: Path.GetFileNameWithoutExtension(f).Split('_')[^1])).GroupBy(x => x.App).Where(g => (Times(g.Select(x => x.f)) is var n and > 0) && n != all.GetValueOrDefault(g.Key)?.Got).Select(g => g.Key).ToList()) if (For(app) is { } s) all[app] = s;
        return all;
    }
    static int Times(IEnumerable<string> files) => files.Max(f => (File(f) is { } b ? Cache(b) : []).Values.OfType<Dictionary<string, object>>().Sum(s => Part(s, "AchievementTimes")?.Count ?? 0));
    public static Set? For(string app)
    {
        if (!app.All(char.IsAsciiDigit)) return null; var folders = Folders(); var schema = Stats is { } d ? File(Path.Combine(d, $"UserGameStatsSchema_{app}.bin")) : null;
        var users = folders.Keys.Concat(Stats is { } s ? Directory.EnumerateFiles(s, $"UserGameStats_*_{app}.bin").Select(f => Path.GetFileName(f).Split('_')[1]) : []).Distinct();
        return users.Select(u => { var sum = folders.TryGetValue(u, out var f) && Path.Combine(f, app + ".json") is var j && System.IO.File.Exists(j) ? Load(j) : null; return Join(app, schema, schema is null ? null : File(Path.Combine(Stats!, $"UserGameStats_{u}_{app}.bin")), sum, Speech); }).OfType<Set>().MaxBy(x => x.Got);
    }
    /// <summary>What has been unlocked so far, by Steam's own names. Used to notice a new one while a game runs.</summary>
    public static Dictionary<string, DateTime?> Now(string app) => For(app)?.List.Where(o => o.Got).GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First().At) ?? [];
    /// <summary>Changes whenever Steam writes something down about this game.</summary>
    public static long Stamp(string app) { try { return (Stats is { } d ? Directory.EnumerateFiles(d, $"UserGameStats_*_{app}.bin") : []).Concat(Folders().Values.Select(f => Path.Combine(f, app + ".json")).Where(System.IO.File.Exists)).Sum(f => System.IO.File.GetLastWriteTimeUtc(f).Ticks / 10_000); } catch (IOException) { return 0; } }

    static byte[]? Bytes(string f) { try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var b = new byte[s.Length]; s.ReadExactly(b); return b; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    static Dictionary<string, object>? File(string f) => Bytes(f) is { } b ? Values(b) : null;
    static Set? Load(string f) { try { if (Bytes(f) is not { } b) return null; using var d = JsonDocument.Parse(b); return Read(Path.GetFileNameWithoutExtension(f), d.RootElement); } catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; } }

    // ---------- Steam's records ----------
    /// <summary>Steam's binary lists of names and values. Null for a file that isn't one, or is only half written.</summary>
    internal static Dictionary<string, object>? Values(byte[] b)
    {
        var i = 0;
        string Text() { var z = Array.IndexOf(b, (byte)0, i); if (z < 0) throw new InvalidDataException(); var s = Encoding.UTF8.GetString(b, i, z - i); i = z + 1; return s; }
        Dictionary<string, object> List(int deep)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); if (deep > 32) throw new InvalidDataException();
            while (i < b.Length)
            {
                var t = b[i++]; if (t == 8) return d; var k = Text();
                switch (t)
                {
                    case 0: d[k] = List(deep + 1); break;
                    case 1: d[k] = Text(); break;
                    case 2 or 4 or 6: d[k] = BitConverter.ToInt32(b, i); i += 4; break;
                    case 3: d[k] = BitConverter.ToSingle(b, i); i += 4; break;
                    case 7 or 10: d[k] = BitConverter.ToInt64(b, i); i += 8; break;
                    default: throw new InvalidDataException();
                }
            }
            return deep == 0 ? d : throw new InvalidDataException();
        }
        try { var all = List(0); return all.Count > 0 ? all : null; } catch (Exception e) when (e is InvalidDataException or ArgumentException) { return null; }
    }
    static Dictionary<string, object>? Part(Dictionary<string, object>? d, string k) => d?.GetValueOrDefault(k) as Dictionary<string, object>;
    static Dictionary<string, object> Cache(Dictionary<string, object> b) => Part(b, "cache") ?? b;
    /// <summary>Each achievement is one bit of one of the game's statistics.</summary>
    static IEnumerable<(string Stat, string Bit, string Id, Dictionary<string, object>? Shown)> Every(Dictionary<string, object> schema)
    {
        var game = Part(schema, "stats") != null ? schema : schema.Values.OfType<Dictionary<string, object>>().FirstOrDefault(v => Part(v, "stats") != null);
        foreach (var (stat, v) in Part(game, "stats") ?? []) foreach (var (bit, a) in Part(v as Dictionary<string, object>, "bits") ?? []) if (a is Dictionary<string, object> x && x.GetValueOrDefault("name") is string { Length: > 0 } id) yield return (stat, bit, id, Part(x, "display"));
    }
    internal static Dictionary<string, DateTime?> Got(Dictionary<string, object> schema, Dictionary<string, object> mine)
    {
        var got = new Dictionary<string, DateTime?>(); var cache = Cache(mine);
        foreach (var (stat, bit, id, _) in Every(schema))
        {
            if (Part(cache, stat) is not { } s || !int.TryParse(bit, out var n)) continue; var at = Part(s, "AchievementTimes")?.GetValueOrDefault(bit) is int t and > 0 ? t : 0;
            if (at > 0 || s.GetValueOrDefault("data") is int bits && (bits >> n & 1) == 1) got[id] = at > 0 ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null;
        }
        return got;
    }
    internal static Set? Join(string app, Dictionary<string, object>? schema, Dictionary<string, object>? mine, Set? sum, string speech)
    {
        var l = new List<One>(); var got = schema != null && mine != null ? Got(schema, mine) : []; var known = sum?.List.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First()) ?? [];
        foreach (var (_, _, id, shown) in schema is null ? [] : Every(schema))
        {
            string? T(string k) => shown?.GetValueOrDefault(k) switch { string s => s, Dictionary<string, object> d => d.GetValueOrDefault(speech) as string is { Length: > 0 } x ? x : d.GetValueOrDefault("english") as string, _ => null } is { Length: > 0 } t ? t : null;
            var k = known.GetValueOrDefault(id); var has = k?.Got == true || got.ContainsKey(id); var hidden = $"{shown?.GetValueOrDefault("hidden")}" == "1";
            l.Add(new(T("name") ?? k?.Name ?? id, T("desc") ?? k?.About, has, got.GetValueOrDefault(id) ?? k?.At, k?.Share ?? 0, Picture(app, T(has ? "icon" : "icon_gray")) ?? k?.Pic, k?.Done ?? 0, k?.Goal ?? 0, id, 0, hidden && !has));
        }
        return l.Count == 0 ? sum : Set.Of("steam", app, l);
    }
    // Steam's own window can read its files directly. Everyone else gets the same picture from its server.
    static string? Picture(string app, string? file) => file != null && Regex.Match(file, @"([0-9a-f]{40}\.jpg)$") is { Success: true } m ? $"https://shared.steamstatic.com/community_assets/images/apps/{app}/{m.Value}" : null;

    // ---------- Steam's summary ----------
    internal static Set? Read(string app, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;
        foreach (var part in root.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Array || part.GetArrayLength() < 2 || part[0].ValueKind != JsonValueKind.String || part[0].GetString() != "achievements" || !part[1].TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) continue;
            int N(string k) => d.TryGetProperty(k, out var v) && v.TryGetInt32(out var n) ? n : 0; if (N("nTotal") == 0) return null; var l = new Dictionary<string, One>();
            foreach (var k in new[] { "vecHighlight", "vecAchievedHidden", "vecUnachieved" }) if (d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array) foreach (var a in v.EnumerateArray()) if (Item(app, a) is { } i) l.TryAdd(i.Id, i);
            return new(app, N("nTotal"), N("nAchieved"), Sort(l.Values));
        }
        return null;
    }
    static One? Item(string app, JsonElement a)
    {
        string? S(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null; double D(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        if (S("strID") is not { } id || S("strName") is not { } name) return null; var at = D("rtUnlocked");
        return new(name, S("strDescription"), a.TryGetProperty("bAchieved", out var g) && g.ValueKind == JsonValueKind.True, at > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)at).LocalDateTime : null, D("flAchieved"), Picture(app, S("strImage")), D("flCurrentProgress"), D("flMaxProgress"), id);
    }
}
