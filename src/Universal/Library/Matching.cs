using System.IO;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Library;

/// <summary>Which game in a store's list is the one on this PC, and which programs look like games nobody recognized.</summary>
internal static partial class Matching
{
    /// <summary>Entry.Match when the player picked a game that isn't on Steam, so nobody goes looking there again.</summary>
    public const string None = "none";
    [GeneratedRegex(@"^(the|a|an|and|of|edition|editions|version|definitive|complete|ultimate|special|gold|platinum|deluxe|digital|enhanced|extended|anniversary|premium|standard|collectors?|limited|goty|game|year|directors?|cut|remaster(ed)?|reforged|remake|redux|reloaded|classics?|legacy|original|hd|4k|vr|pc|windows|steam|collection|trilogy|\d+th)$")]
    private static partial Regex Extra();
    static List<string> Words(string s) => [.. Regex.Matches(Titles.Clean(s).ToLowerInvariant().Replace("'", "").Replace("’", ""), @"[\p{L}\p{N}]+").Select(m => Titles.Key(m.Value)).Where(w => w.Length > 0)];
    /// <summary>"Arkham City GOTY" without the last word.</summary>
    static List<string> Core(List<string> w) { var n = w.Count; while (n > 1 && Extra().IsMatch(w[n - 1])) n--; return w[..n]; }
    static bool Number(string w) => char.IsDigit(w[0]) && !w.EndsWith("th");

    /// <summary>Close enough to show in a list.</summary>
    public static bool Alike(string a, string b) { var x = Core(Words(a)); var y = Words(b); return x.Count(y.Contains) * 2 >= x.Count; }
    /// <summary>The same game, or nothing: wrong artwork is worse than none. "Guild Wars" is "Guild Wars Reforged" but never "Guild Wars 2".</summary>
    public static string? Best(string name, IEnumerable<(string Id, string Name)> found)
    {
        var l = found.ToList(); var key = Titles.Key(name); if (l.FirstOrDefault(i => Titles.Key(i.Name) == key).Id is { } same) return same;
        var want = Words(name); if (key.Length < 5) return null; string? near = null; var also = 0;
        foreach (var (id, n) in l)
        {
            var has = Words(n); if (!want.Where(Number).Order().SequenceEqual(has.Where(Number).Order())) continue;
            if (Core(want).SequenceEqual(Core(has))) return id;
            var (few, many) = want.Count <= has.Count ? (want, has) : (has, want); if (!many.Take(few.Count).SequenceEqual(few)) continue;
            var rest = many.Skip(few.Count).ToList(); if (rest.All(w => Extra().IsMatch(w))) return id;
            // "The Witcher 3" and "The Witcher 3: Wild Hunt". Without a number, a subtitle usually means another game in the series.
            if (few.Any(Number) && rest.Count <= 4) { near ??= id; also++; }
        }
        return also == 1 ? near : null;
    }

    // ---------- programs that might be games ----------
    static readonly HashSet<string> Pads = new(StringComparer.OrdinalIgnoreCase) { "dinput.dll", "dinput8.dll", "xinput1_1.dll", "xinput1_2.dll", "xinput1_3.dll", "xinput1_4.dll", "xinput9_1_0.dll", "sdl.dll", "sdl2.dll", "sdl3.dll" };
    static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { "ddraw.dll", "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "opengl32.dll", "vulkan-1.dll", "glide2x.dll", "glide3x.dll" };
    static readonly HashSet<string> Engines = new(StringComparer.OrdinalIgnoreCase) { "binkw32.dll", "binkw64.dll", "bink2w64.dll", "mss32.dll", "fmod.dll", "fmodex.dll", "unityplayer.dll", "steam_api.dll", "steam_api64.dll", "smackw32.dll", "physxloader.dll" };
    /// <summary>The libraries a program can't start without.</summary>
    internal static HashSet<string> Imports(string exe)
    {
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var pe = new PEReader(f); if (pe.PEHeaders.PEHeader is not { } h) return s;
            foreach (var (dir, size, at) in new[] { (h.ImportTableDirectory, 20, 12), (h.DelayImportTableDirectory, 32, 4) })
            {
                if (dir.RelativeVirtualAddress == 0) continue; var r = pe.GetSectionData(dir.RelativeVirtualAddress).GetReader();
                for (var i = 0; i < 300 && r.RemainingBytes >= size; i++) { r.Offset = i * size + at; var rva = r.ReadInt32(); if (rva <= 0) break; r.Offset = i * size; var n = pe.GetSectionData(rva).GetReader(); var b = new StringBuilder(); while (n.RemainingBytes > 0 && b.Length < 80 && n.ReadByte() is var c && c != 0) b.Append((char)c); s.Add(b.ToString()); if (r.RemainingBytes < size * 2) break; }
            }
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or OverflowException) { }
        return s;
    }
    [GeneratedRegex(@"\\(windows|microsoft( visual studio| office| onedrive)?|windows [^\\]+|common files|google|git|msys64|python\d*|java|jdk[^\\]*|drivers?|xboxservice|windowsapps)\\", RegexOptions.IgnoreCase)] private static partial Regex Plumbing();
    [GeneratedRegex(@"\b(updater?|service|driver|installer?|setup|tool|toolkit|manager|monitor|viewer|editor|builder|browser|control center|overlay|assistant|statistics|server|platform|sdk|kit|host|bash|cmd|gui|python|openjdk|application)\b", RegexOptions.IgnoreCase)] private static partial Regex Utility();
    [GeneratedRegex(@"macromedia|\bdirector\b|flash player|shockwave|multimedia fusion|clickteam|rpg ?maker|rpg_rt|adventure game studio|ren'?py|game ?maker|klik", RegexOptions.IgnoreCase)] public static partial Regex Maker();
    /// <summary>Its label names the kit it was made with, and people make games with those.</summary>
    static bool Made(string exe) { try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe); return Maker().IsMatch($"{v.ProductName} {v.FileDescription}"); } catch (IOException) { return false; } }
    /// <summary>Above zero for something worth asking about.</summary>
    public static int Likely(string name, string exe)
    {
        var i = Imports(exe); var n = 0; if (i.Any(Pictures.Contains)) n += 1; if (i.Any(Pads.Contains)) n += 2; if (i.Any(Engines.Contains)) n += 2;
        if (Made(exe)) n += 3; if (Plumbing().IsMatch(exe)) n -= 4; if (Utility().IsMatch(name)) n -= 2; if (exe.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase)) n -= 1; return n;
    }
}
