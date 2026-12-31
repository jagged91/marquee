using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Shell;

namespace Universal.Library;

/// <summary>Something was unlocked just now.</summary>
internal sealed record Unlock(string? Entry, string Game, string Source, Trophies.One One);

/// <summary>
/// Notices achievements while a game runs. Steam's come from its own records, the ones in emulators from the emulator's log,
/// and Xbox's from the Xbox app. All of it is only read, so a game is never slowed down or interfered with.
/// </summary>
internal sealed class Unlocks(WindowManager wm, RetroAchievements retro) : IDisposable
{
    /// <summary>One at a time, as it happens.</summary>
    public event Action<Unlock>? Unlocked;
    /// <summary>A game ended, with everything unlocked in it.</summary>
    public event Action<Session, List<Unlock>>? Over;
    /// <summary>Unlocked a while ago, and only heard about now.</summary>
    public event Action<List<Unlock>>? Late;
    /// <summary>The library's entry for a game on Xbox.</summary>
    public Func<Trophies.Set, Entry?> XboxGame = _ => null;

    sealed class Eye(Session s) { public Session S = s; public string? App, LogFile, Game; public Dictionary<string, DateTime?>? Had; public long Stamp; public Tail? Log; public HashSet<string> Seen = []; public List<Unlock> Won = []; public int Left = 3; }
    readonly Dictionary<string, Eye> eyes = []; Timer? timer; volatile bool gone; long xbox; Dictionary<string, HashSet<string>>? xboxHad; int round;
    public void Start() => timer ??= new(_ => Tick(), null, 4000, Timeout.Infinite);
    public void Dispose() { gone = true; timer?.Dispose(); }
    void Tick()
    {
        try { Look(); } catch (Exception e) { Log.Error("achievements", e); }
        if (!gone) try { timer?.Change(eyes.Count > 0 ? 1000 : 3000, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }
    void Look()
    {
        var on = wm.Sessions.Where(s => s.IsGame).ToList();
        foreach (var s in on) if (!eyes.ContainsKey(s.Id) && Begin(s) is { } e) eyes[s.Id] = e;
        foreach (var e in eyes.Values.ToList())
        {
            if (e.App != null) Steam(e); if (e.LogFile != null) Emulator(e);
            // Steam writes the last ones down when the game has already gone.
            if (on.Contains(e.S)) continue; if (e.Left-- > 0) continue; eyes.Remove(e.S.Id); Over?.Invoke(e.S, e.Won);
        }
        if (round++ % 5 == 0) Xbox();
    }
    static Eye? Begin(Session s)
    {
        var e = s.Entry;
        if (s.Backend is { } b) return s.LogDir is { } d ? new(s) { LogFile = Path.Combine(d, b == "pcsx2" ? "emulog.txt" : "retroarch.log") } : null;
        return e.Source == "steam" && e.SteamAppId is { Length: > 0 } app ? new(s) { App = app, Stamp = Trophies.Stamp(app), Had = Trophies.Now(app) } : new(s);
    }
    void Won(Eye e, string game, string source, Trophies.One o) { if (!e.Seen.Add(source + o.Id)) return; var u = new Unlock(e.S.Entry.Id, game, source, o with { Got = true, At = o.At ?? DateTime.Now }); e.Won.Add(u); Log.Info($"unlocked in {game}: {o.Name}"); Unlocked?.Invoke(u); }

    // ---------- Steam ----------
    void Steam(Eye e)
    {
        var now = Trophies.Stamp(e.App!); if (now == e.Stamp) return; var got = Trophies.Now(e.App!); if (got.Count == 0 || got.Count < e.Had!.Count) return; e.Stamp = now; // half written: once more in a moment
        var fresh = Fresh(e.Had!, got, e.S.Started); e.Had = got; if (fresh.Count == 0) return; var all = Trophies.For(e.App!)?.List.GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First()) ?? [];
        foreach (var id in fresh) Won(e, e.S.Entry.CustomName ?? e.S.Entry.Name, "steam", all.GetValueOrDefault(id) ?? new(id, null, true, got[id], 0, null, 0, 0, id));
    }
    /// <summary>What's there now and wasn't before. Ones from other days arrive when Steam catches up with another PC, and are no news.</summary>
    internal static List<string> Fresh(Dictionary<string, DateTime?> had, Dictionary<string, DateTime?> got, DateTime since) => [.. got.Where(g => !had.ContainsKey(g.Key) && (g.Value is null ? had.Count > 0 : g.Value >= since.AddMinutes(-1))).OrderBy(g => g.Value).Select(g => g.Key)];

    // ---------- emulators ----------
    void Emulator(Eye e)
    {
        e.Log ??= new(e.LogFile!, e.S.Started.AddSeconds(-20));
        foreach (var line in e.Log.More())
        {
            var (what, id, name) = Heard(line);
            if (what == "game") { e.Game = id; retro.Learn(e.S.Entry.Id, id); _ = retro.For(id); }
            else if (what == "won" && !e.Seen.Contains("ra" + id)) { var one = Task.Run(() => retro.Won(e.Game, id)).Wait2(4000); Won(e, e.S.Entry.CustomName ?? e.S.Entry.Name, "ra", one ?? new(name, null, true, DateTime.Now, 0, null, 0, 0, id)); }
            else if (what == "out") retro.Lapse();
        }
    }
    /// <summary>What a line in RetroArch's or PCSX2's log says. Both use the same library for this, and with it the same words.</summary>
    internal static (string What, string Id, string Name) Heard(string line)
    {
        if (Regex.Match(line, @"Identified game: (\d+)\b") is { Success: true } g && g.Groups[1].Value != "0") return ("game", g.Groups[1].Value, "");
        if (Regex.Match(line, @"Awarding achievement (\d+): (.+?)\s*(?:\x1b\[[\d;]*m)?\s*$") is { Success: true } a) return ("won", a.Groups[1].Value, a.Groups[2].Value);
        return Regex.IsMatch(line, @"token (?:has |is )?expired|expired.{0,20}token|invalid user.{0,3}token", RegexOptions.IgnoreCase) ? ("out", "", "") : ("", "", "");
    }
    /// <summary>Follows a file that another program is still writing.</summary>
    internal sealed class Tail(string file, DateTime since)
    {
        long at; string rest = "";
        public List<string> More()
        {
            try
            {
                if (!File.Exists(file) || File.GetLastWriteTime(file) < since) return []; // from another time
                using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (s.Length < at) (at, rest) = (0, ""); if (s.Length == at) return [];
                s.Position = at; var b = new byte[Math.Min(s.Length - at, 4 << 20)]; var n = s.ReadAtLeast(b, b.Length, false); var end = Array.LastIndexOf(b, (byte)'\n', Math.Max(0, n - 1)) + 1; if (end == 0) return []; at += end; // whole lines only
                return [.. Encoding.UTF8.GetString(b, 0, end).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
    }

    // ---------- Xbox ----------
    void Xbox()
    {
        var now = XboxTrophies.Stamp; if (now == 0 || now == xbox) return; var first = xboxHad is null; xbox = now; var all = XboxTrophies.All(); var had = xboxHad ?? [];
        var late = new List<Unlock>();
        if (!first) foreach (var (title, s) in all) if (had.TryGetValue(title, out var before)) foreach (var o in s.List.Where(o => o.Got && !before.Contains(o.Id)))
        {
            var e = XboxGame(s); var u = new Unlock(e?.Id, e?.CustomName ?? e?.Name ?? s.Name ?? "Xbox", "xbox", o);
            if (e != null && eyes.Values.FirstOrDefault(x => x.S.Entry.Id == e.Id) is { } eye && o.At > DateTime.Now.AddMinutes(-3)) Won(eye, u.Game, "xbox", o); else if (o.At > DateTime.Now.AddDays(-3)) late.Add(u);
        }
        xboxHad = all.ToDictionary(x => x.Key, x => x.Value.List.Where(o => o.Got).Select(o => o.Id).ToHashSet()); if (late.Count > 0) Late?.Invoke(late);
    }
}

file static class Waiting { public static T? Wait2<T>(this Task<T?> t, int ms) where T : class { try { return t.Wait(ms) ? t.Result : null; } catch (AggregateException) { return null; } } }
