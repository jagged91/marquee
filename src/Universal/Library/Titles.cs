using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Universal.Library;

/// <summary>Turns file names from every naming convention into a clean title, a region and a match key.</summary>
internal static partial class Titles
{
    [GeneratedRegex(@"[\(\[\{][^\)\]\}]*[\)\]\}]")] private static partial Regex Tags();
    [GeneratedRegex(@"^\d{3,4}\s*-\s+")] private static partial Regex ReleaseNumber();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(.*?), (The|A|An|Le|La|Les|Der|Die|Das|El|Los)\b(.*)$", RegexOptions.IgnoreCase)] private static partial Regex Article();
    [GeneratedRegex(@"[\(\[ _-](?:Disc|Disk|CD|Side)[ _]?([0-9]{1,2}|[A-D])(?:[ _]of[ _]\d+)?[\)\]]?", RegexOptions.IgnoreCase)] private static partial Regex Disc();
    [GeneratedRegex(@"\[(?:DLC|UPD|UPDATE)\b|\((?:DLC|Update)\b|\bDLC Pack\b|\bUpdate v?\d", RegexOptions.IgnoreCase)] private static partial Regex AddOn();
    [GeneratedRegex(@"[\[\(]?(0100[0-9A-F]{12}|01[0-9A-F]{14})[\]\)]?", RegexOptions.IgnoreCase)] private static partial Regex SwitchId();
    [GeneratedRegex(@"\((?:Beta|Proto|Prototype|Sample|Demo|Pirate|Program|Test Program|BIOS)[^)]*\)|\[(?:BIOS|b\d*|h\d*[^\]]*)\]", RegexOptions.IgnoreCase)] private static partial Regex Lesser();
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=[0-9]{1,2}$)")] private static partial Regex Camel();

    public static string Clean(string stem)
    {
        var s = stem.Replace('_', ' ');
        s = Tags().Replace(s, " ");
        s = Regex.Replace(s, @"\.(nkit|3ds|iso|n64|z64|sfc|smc|nes|gba|gbc|gb|nds|md|gen)$", "", RegexOptions.IgnoreCase);
        s = ReleaseNumber().Replace(s, "");
        s = Regex.Replace(s, @"\s+(?:Disc|Disk|CD)\s*\d+$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"-(USA|EUR|JPN|UE)-.*$|\s+v\d+(\.\d+)+$|[\s-]+decrypted$", "", RegexOptions.IgnoreCase);
        s = Spaces().Replace(s, " ").Trim(' ', '-', '.', ',');
        if (Article().Match(s) is { Success: true } m)
        {
            var rest = m.Groups[3].Value; var head = m.Groups[1].Value;
            if (rest.Length == 0 || rest.StartsWith(" -") || rest.StartsWith(':')) s = $"{Cap(m.Groups[2].Value)} {head}{rest}";
        }
        return s.Length > 0 ? s : stem;
        static string Cap(string w) => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant();
    }

    /// <summary>Comparison key: ignores case, accents, punctuation, leading articles and "&amp;" vs "and".</summary>
    public static string Key(string title)
    {
        var sb = new StringBuilder();
        foreach (var c in Clean(title).Replace("&", " and ").Replace("+", " plus ").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '™' or '®' or '©') continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("the" or "a" or "an")).Select(Roman);
        return string.Concat(words);
    }
    static string Roman(string w) => w switch { "ii" => "2", "iii" => "3", "iv" => "4", "vi" => "6", "vii" => "7", "viii" => "8", "ix" => "9", _ => w };

    public static int? DiscNumber(string stem)
    {
        var m = Disc().Match(stem); if (!m.Success) return null;
        var g = m.Groups[1].Value; return int.TryParse(g, out var n) ? n : char.ToUpperInvariant(g[0]) - 'A' + 1;
    }
    public static string WithoutDisc(string stem) => Disc().Replace(stem, "").Trim();

    /// <summary>Updates and DLC sit beside games in most Switch collections but can't be launched on their own.</summary>
    public static bool IsAddOn(string stem)
    {
        if (AddOn().IsMatch(stem)) return true;
        // Base titles end in 000; updates in 800; add-on content in anything else.
        return SwitchId().Match(stem) is { Success: true } m && !m.Groups[1].Value.EndsWith("000", StringComparison.Ordinal);
    }

    /// <summary>Higher is a better default when several versions of a game are present.</summary>
    public static int Preference(string stem)
    {
        var tags = string.Concat(Tags().Matches(stem).Select(m => m.Value)).ToLowerInvariant();
        var s = 50;
        if (tags.Contains("usa") || tags.Contains("(u)") || tags.Contains("(us)") || tags.Contains("(ju)") || tags.Contains("(ue)")) s += 30;
        else if (tags.Contains("world") || tags.Contains("(w)")) s += 28;
        else if (tags.Contains("europe") || tags.Contains("(e)") || tags.Contains("(eu)") || tags.Contains("(uk)")) s += 20;
        else if (tags.Contains("australia")) s += 15;
        else if (tags.Contains("japan") || tags.Contains("(j)")) s += 5;
        if (tags.Contains("[!]")) s += 3;
        if (Regex.Match(tags, @"\(rev ([0-9a-z])") is { Success: true } r) s += char.IsDigit(r.Groups[1].Value[0]) ? r.Groups[1].Value[0] - '0' : 1;
        if (Lesser().IsMatch(stem)) s -= 40;
        if (tags.Contains("unl") || tags.Contains("virtual console") || tags.Contains("hack")) s -= 10;
        return s;
    }
    public static string VersionLabel(string stem)
    {
        var t = Tags().Matches(stem).Select(m => m.Value.Trim('(', ')', '[', ']', ' ')).Where(x => x.Length is > 0 and < 40 && !SwitchId().IsMatch(x)).Take(4);
        var s = string.Join(", ", t); return s.Length > 0 ? s : stem;
    }

    static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    { "game", "rom", "disc", "disk", "image", "track", "default", "main", "launcher", "app", "client", "start", "play", "run", "eboot", "application", "win64", "x64", "shipping", "boot" };
    public static bool IsGeneric(string s) => s.Length < 2 || Generic.Contains(s);

    /// <summary>"BlackMyth-Wukong_v1.0" or "HalfLife2" to something you'd print on a box.</summary>
    public static string FromFolder(string folder)
    {
        var s = Regex.Replace(folder.Replace('_', ' '), @"[\(\[][^\)\]]*[\)\]]", " ");
        s = Regex.Replace(s, @"\b(?:win(?:dows)?[-_ ]?(?:x?64|32|x86)?|x86[-_ ]64|amd64|x64|x86|portable|release|msvc|setup)\b", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"[\s.-]+v?\d+(?:\.\d+){1,3}[\w-]*\b", " ", RegexOptions.IgnoreCase);
        if (!s.Trim().Contains(' ')) { s = s.Replace('-', ' ').Replace('.', ' '); s = Camel().Replace(s, " "); }
        s = Spaces().Replace(s, " ").Trim(' ', '-', '.');
        if (s.Length == 0) return folder;
        return s == s.ToLowerInvariant() ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s) : s;
    }
}
