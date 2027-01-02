using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Summa.Core;

namespace Summa.Library;

/// <summary>
/// Which entries are the same game: bought in two stores, on several consoles, or rebuilt for PC. Each stays an entry of its own
/// with its own settings and play time; the library shows them as one.
/// </summary>
internal static partial class Editions
{
    /// <summary>What a game is really called (a PC version can have any name), the console a PC version came from, and its year.</summary>
    public sealed record Fact(string Title, string? Console = null, int? Year = null);
    /// <summary>Set by the player: this entry stands alone.</summary>
    const string Alone = "own:";
    /// <summary>The same name this many years apart is another game: DOOM and DOOM, Mad Max and Mad Max.</summary>
    const int Apart = 8;
    /// <summary>Made from a game on a console Summa knows nothing about. That's no reason to put it with another one.</summary>
    const int Unknown = 9999;

    [GeneratedRegex(@"[\s:,–—-]+(?:(?:the )?(?:definitive|complete|ultimate|special|gold|platinum|deluxe|digital deluxe|enhanced|extended|anniversary|premium|standard|collector'?s|limited|farewell|landmark|java|bedrock|windows(?: 10)?|(?:game of the year|goty)(?: deluxe)?) edition|game of the year|goty|director'?s cut)$|(?<=^grand theft auto v)\s+(?:enhanced|legacy)$", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();
    [GeneratedRegex(@"[\(\[]((?:19|20)\d\d)[\)\]]\s*$")] private static partial Regex Tagged();
    static readonly ConcurrentDictionary<string, string> keys = new();
    internal static string Key(string title) => keys.GetOrAdd(title, t => { var s = Titles.Clean(t); var k = Titles.Key(Extra().Replace(s, "")); return k.Length > 0 ? k : Titles.Key(s); });
    internal static int? YearIn(string title) => Tagged().Match(title) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
    public static int? YearOf(string? released) => released is { Length: >= 4 } r && int.TryParse(r[..4], out var y) && y > 1970 ? y : null;

    /// <summary>A PC version's game by the name the library has it under. Series names are often left off: "Breath of the Wild" is The Legend of Zelda: Breath of the Wild. Three words or more, since a short one could be anything.</summary>
    public static string Known(string title, HashSet<string> have)
    {
        if (have.Contains(Key(title)) || title.IndexOf(": ", StringComparison.Ordinal) is not (> 0 and var at)) return title; var rest = title[(at + 2)..]; return rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 3 && have.Contains(Key(rest)) ? rest : title;
    }

    public static string Join() => "with:" + Guid.NewGuid().ToString("n")[..12];
    public static string Separate(Entry e) => Alone + e.Id;

    /// <summary>Entry id to game id, for games with more than one edition.</summary>
    public static Dictionary<string, string> Group(IEnumerable<Entry> all, Func<Entry, Fact> fact, Func<string, int?> launched)
    {
        var l = all.Where(e => Kind.Playable(e.EffectiveKind) && e.Game?.StartsWith(Alone) != true).ToList(); var up = l.ToDictionary(e => e.Id, e => e.Id);
        string Root(string x) { while (up[x] != x) x = up[x] = up[up[x]]; return x; }
        void Tie(IEnumerable<Entry> s) { string? first = null; foreach (var e in s) { if (first is null) { first = Root(e.Id); continue; } var r = Root(e.Id); if (string.CompareOrdinal(r, first) < 0) (r, first) = (first, r); up[r] = first; } }
        foreach (var b in l.Select(e => (E: e, F: fact(e))).GroupBy(x => Key(x.F.Title)).Where(g => g.Key.Length > 0 && g.Skip(1).Any())) foreach (var g in Split([.. b], launched)) Tie(g);
        foreach (var g in l.Where(e => e.Game != null).GroupBy(e => e.Game)) Tie(g);
        return l.GroupBy(e => Root(e.Id)).Where(g => g.Skip(1).Any()).SelectMany(g => g.Select(e => (e.Id, g.Key))).ToDictionary(x => x.Id, x => x.Key);
    }

    /// <summary>One name can be several games, made years apart. Store copies count as one, since stores put their own dates on old games.</summary>
    static List<List<Entry>> Split(List<(Entry E, Fact F)> l, Func<string, int?> launched)
    {
        // A console game nobody knows the date of came out in the years after its console did.
        int? About(string? system) => system is null ? null : launched(system) + 3;
        var units = new List<(int? Year, bool Sure, List<Entry> Of)>(); var ports = new List<(Entry E, Fact F)>(); var store = new List<(Entry E, Fact F)>();
        foreach (var x in l)
        {
            if (x.E.EffectiveKind == Kind.Port) ports.Add(x);
            else if (x.E.EffectiveKind == Kind.Rom) units.Add((x.F.Year ?? About(x.E.System), x.F.Year != null, [x.E]));
            else if (YearIn(x.F.Title) is { } y) units.Add((y, true, [x.E]));
            else store.Add(x);
        }
        if (store.Count > 0) units.Add((store.Min(x => x.F.Year), true, [.. store.Select(x => x.E)]));
        // A PC version belongs to the console game it was made from, whenever it was made.
        foreach (var p in ports)
            if (p.F.Console != null && units.FirstOrDefault(u => u.Of.Any(e => e.EffectiveKind == Kind.Rom && e.System == p.F.Console)) is { Of: { } home }) home.Add(p.E);
            else units.Add((p.F.Console is null ? null : About(p.F.Console) ?? Unknown, false, [p.E]));
        var made = new List<(int Year, List<Entry> Of)>();
        foreach (var (year, sure, of) in units.Where(u => u.Year != null).OrderBy(u => u.Year))
            if (made.Count > 0 && year - made[^1].Year <= (sure ? Apart : Apart + 2)) made[^1].Of.AddRange(of); else made.Add((year!.Value, [.. of]));
        // Nothing known: a PC version is of the first game with that name, anything else goes with the latest.
        foreach (var (_, _, of) in units.Where(u => u.Year is null)) if (made.Count == 0) made.Add((0, [.. of])); else (of[0].EffectiveKind == Kind.Port ? made[0] : made.LastOrDefault(m => m.Year < Unknown) is { Of: not null } last ? last : made[^1]).Of.AddRange(of);
        return [.. made.Select(m => m.Of)];
    }

    /// <summary>What belongs to the game and not to one edition of it.</summary>
    public static bool Shared(string field, bool only) => field is "fav" or "status" or "score" or "lists" or "addList" or "dropList" or "name" or "sort" or "notes" || field == "hidden" && !only;
}
