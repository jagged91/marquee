using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Universal.Library;

/// <summary>Achievements, read from what Steam keeps on this PC. No account, and nothing is asked of Steam.</summary>
internal static class Trophies
{
    internal sealed record One(string Name, string? About, bool Got, DateTime? At, double Share, string? Pic, double Done, double Goal);
    internal sealed record Set(string App, int Total, int Got, List<One> List);

    static IEnumerable<string> Folders() => Stores.SteamDir is { } d && Directory.Exists(Path.Combine(d, "userdata")) ? Directory.GetDirectories(Path.Combine(d, "userdata")).Select(u => Path.Combine(u, "config", "librarycache")).Where(Directory.Exists) : [];
    /// <summary>One set per game. With several accounts on the PC, the one that got furthest.</summary>
    public static Dictionary<string, Set> All() => Folders().SelectMany(f => Directory.EnumerateFiles(f, "*.json")).Where(f => Path.GetFileNameWithoutExtension(f).All(char.IsAsciiDigit)).Select(Load).OfType<Set>().GroupBy(s => s.App).ToDictionary(g => g.Key, g => g.MaxBy(s => s.Got)!);
    public static Set? For(string app) => app.All(char.IsAsciiDigit) ? Folders().Select(f => Path.Combine(f, app + ".json")).Where(File.Exists).Select(Load).OfType<Set>().MaxBy(s => s.Got) : null;
    static Set? Load(string f) { try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var d = JsonDocument.Parse(s); return Read(Path.GetFileNameWithoutExtension(f), d.RootElement); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { return null; } }

    internal static Set? Read(string app, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array) return null;
        foreach (var part in root.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Array || part.GetArrayLength() < 2 || part[0].ValueKind != JsonValueKind.String || part[0].GetString() != "achievements" || !part[1].TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) continue;
            int N(string k) => d.TryGetProperty(k, out var v) && v.TryGetInt32(out var n) ? n : 0; if (N("nTotal") == 0) return null; var l = new Dictionary<string, One>();
            foreach (var k in new[] { "vecHighlight", "vecAchievedHidden", "vecUnachieved" }) if (d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array) foreach (var a in v.EnumerateArray()) if (Item(app, a) is { } i) l.TryAdd(i.Id, i.One);
            return new(app, N("nTotal"), N("nAchieved"), [.. l.Values.OrderByDescending(o => o.Got).ThenByDescending(o => o.At).ThenByDescending(o => o.Share)]);
        }
        return null;
    }
    static (string Id, One One)? Item(string app, JsonElement a)
    {
        string? S(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null; double D(string k) => a.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        if (S("strID") is not { } id || S("strName") is not { } name) return null; var at = D("rtUnlocked");
        // Steam's own window can read its files directly. Everyone else gets the same picture from its server.
        var pic = S("strImage") is { } u && Regex.Match(u, @"([0-9a-f]{40}\.jpg)$") is { Success: true } m ? $"https://shared.steamstatic.com/community_assets/images/apps/{app}/{m.Value}" : null;
        return (id, new(name, S("strDescription"), a.TryGetProperty("bAchieved", out var g) && g.ValueKind == JsonValueKind.True, at > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)at).LocalDateTime : null, D("flAchieved"), pic, D("flCurrentProgress"), D("flMaxProgress")));
    }
}
