using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using Universal.Core;

namespace Universal.Library;

/// <summary>
/// Achievements in Xbox games, read from what the Xbox app remembers of the pages it showed. No sign-in, and nothing is asked
/// of Microsoft, so a game is as up to date here as the last time the Xbox app looked at it.
/// </summary>
internal static class XboxTrophies
{
    static string Store => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", "Microsoft.GamingApp_8wekyb3d8bbwe", "LocalState", "AsyncCache.db");
    /// <summary>Another file to read instead, for tests.</summary>
    static string From => Environment.GetEnvironmentVariable("UNIVERSAL_TEST_XBOX") is { Length: > 0 } t && Paths.Testing ? t : Store;
    static readonly object gate = new(); static long seen; static Dictionary<string, Trophies.Set> kept = [];
    public static bool Here => File.Exists(From);
    public static long Stamp { get { try { return new[] { From, From + "-wal" }.Where(File.Exists).Sum(f => File.GetLastWriteTimeUtc(f).Ticks / 10_000); } catch (IOException) { return 0; } } }

    /// <summary>By the number Xbox gives a game.</summary>
    public static Dictionary<string, Trophies.Set> All()
    {
        lock (gate)
        {
            var now = Stamp; if (now == 0) return []; if (now == seen) return kept;
            // The app keeps its file open and in use, so this reads a copy of it.
            var dir = Path.Combine(Paths.Cache, "xbox-" + Guid.NewGuid().ToString("n")[..8]);
            try
            {
                Directory.CreateDirectory(dir); var copy = Path.Combine(dir, "a.db");
                foreach (var end in new[] { "", "-wal" }) if (File.Exists(From + end)) { using var i = new FileStream(From + end, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var o = File.Create(copy + end); i.CopyTo(o); }
                var rows = Sqlite.Query(copy, "select key, value from AsyncCache where scope='achievements' and (key like 'achievements\\_%' escape '\\' or key like 'titleInfo\\_%' escape '\\')", File.Exists(copy + "-wal"));
                kept = Read(rows.Select(r => (r.GetValueOrDefault("key") ?? "", r.GetValueOrDefault("value") ?? ""))); seen = now;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("xbox achievements: " + e.Message); }
            finally { try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
            return kept;
        }
    }

    internal static Dictionary<string, Trophies.Set> Read(IEnumerable<(string Key, string Value)> rows)
    {
        var pages = new Dictionary<string, (string? Name, string? Pic)>(); var sets = new List<(string Title, string? Name, List<Trophies.One> L)>();
        foreach (var (key, value) in rows)
        {
            var title = key.Split('_')[^1]; if (title.Length == 0 || !title.All(char.IsAsciiDigit)) continue;
            try
            {
                using var d = JsonDocument.Parse(value); var r = d.RootElement;
                if (key.StartsWith("titleInfo_") && r.ValueKind == JsonValueKind.Object) pages[title] = (S(r, "name"), Safe(S(r, "displayImage")));
                else if (key.StartsWith("achievements_") && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0) sets.Add((title, r[0].TryGetProperty("title", out var t) ? S(t, "name") : null, [.. r.EnumerateArray().Select(One).OfType<Trophies.One>()]));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        }
        return sets.Where(s => s.L.Count > 0).GroupBy(s => s.Title).ToDictionary(g => g.Key, g => { var s = g.MaxBy(x => x.L.Count(o => o.Got)); var p = pages.GetValueOrDefault(g.Key); return Trophies.Set.Of("xbox", g.Key, s.L, (p.Name ?? s.Name)?.Replace("\u00AE", "").Replace("\u2122", ""), p.Pic); });
    }
    static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
    static bool B(JsonElement e, string k) => e.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.String && v.GetString()!.Equals("true", StringComparison.OrdinalIgnoreCase));
    static double N(JsonElement e, string k) => !e.TryGetProperty(k, out var v) ? 0 : v.ValueKind == JsonValueKind.Number ? v.GetDouble() : v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), CultureInfo.InvariantCulture, out var n) ? n : 0;
    static string? Safe(string? u) => u is null ? null : u.StartsWith("http://") ? "https://" + u[7..] : u.StartsWith("https://") ? u : null;
    static Trophies.One? One(JsonElement a)
    {
        if (S(a, "name") is not { } name || S(a, "id") is not { } id) return null; var got = B(a, "isUnlocked"); var d = a.TryGetProperty("description", out var x) ? x : default;
        var at = got && DateTime.TryParse(S(a, "timeUnlocked"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) && t.Year > 2000 ? t.ToLocalTime() : (DateTime?)null;
        var (done, goal) = !got && a.TryGetProperty("requirements", out var q) && q.ValueKind == JsonValueKind.Array && q.GetArrayLength() == 1 ? (N(q[0], "current"), N(q[0], "target")) : (0, 0); if (goal <= 1) (done, goal) = (0, 0);
        return new(name, S(d, got ? "unlocked" : "locked") ?? S(d, "locked") ?? S(d, "unlocked"), got, at, a.TryGetProperty("rarity", out var r) ? N(r, "currentPercentage") : 0, Safe(S(a, "imageUrl")), Math.Min(done, goal), goal, id, (int)N(a, "gamerscore"), !got && B(a, "isSecret"));
    }

    /// <summary>The number of a game that's installed, from the file next to it.</summary>
    public static string? TitleOf(string? dir)
    {
        try { return dir != null && Path.Combine(dir, "MicrosoftGame.config") is var f && File.Exists(f) && XDocument.Load(f).Root?.Element("TitleId")?.Value is { } hex && uint.TryParse(hex.Trim(), NumberStyles.HexNumber, null, out var n) && n > 0 ? $"{n}" : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return null; }
    }
}
