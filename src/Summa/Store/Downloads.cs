using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Summa.Core;
using Summa.Library;

namespace Summa.Store;

/// <summary>
/// What the store apps are downloading, read from the files they keep for themselves. Those files are only read, and the apps
/// aren't asked anything, so this can't start, stop or slow a download.
/// </summary>
internal sealed class Downloads : IDisposable
{
    /// <summary>One game on its way. Fresh means it wasn't playable before, so it's an install and not an update.</summary>
    internal readonly record struct Load(string Key, string Name, string Stage, long Done, long Total, bool Fresh);

    /// <summary>A game started, moved on, finished or was called off.</summary>
    public event Action<Job>? Changed;
    /// <summary>A game that wasn't here before is ready.</summary>
    public event Action<Job>? Finished;
    /// <summary>A game is running, so this looks less often.</summary>
    public Func<bool> Playing = () => false;

    readonly Dictionary<string, (Load L, long Moved, long Shown)> now = []; readonly Dictionary<string, (DateTime At, string Text)> read = new(StringComparer.OrdinalIgnoreCase); Timer? timer; volatile bool gone;
    public List<Job> Now { get { lock (now) return [.. now.Values.Select(x => ToJob(x.L, x.Moved))]; } }
    public void Start() => timer ??= new(_ => Tick(), null, 0, Timeout.Infinite);
    /// <summary>Something has just been started or stopped, so this looks right away.</summary>
    public void Soon() { if (!gone) try { timer?.Change(0, Timeout.Infinite); } catch (ObjectDisposedException) { } }
    public void Dispose() { gone = true; timer?.Dispose(); }
    void Tick()
    {
        try { Look(); } catch (Exception e) { Log.Error("store downloads", e); }
        bool moving; lock (now) moving = now.Values.Any(x => x.L.Stage != "paused" || x.L.Key.StartsWith("steam:"));
        if (!gone) try { timer?.Change(Playing() ? 30_000 : moving ? 3000 : 10_000, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    /// <summary>A store may only write its count down now and then. One that has stood still for a while is left out: no number is better than a wrong one.</summary>
    const long Stale = 60_000;
    static Job ToJob(Load l, long moved)
    {
        var sure = l.Done > 0 && (l.Stage == "paused" || Environment.TickCount64 - moved < Stale); return new() { Repo = l.Key, Name = l.Name, Stage = l.Stage, Done = sure ? l.Done : 0, Total = sure ? l.Total : 0 };
    }
    void Look()
    {
        var found = Steam().Concat(Gog()).Concat(Epic()).GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.First()); var say = new List<Job>(); var ready = new List<Job>(); var t = Environment.TickCount64;
        lock (now)
        {
            foreach (var (k, l) in found)
            {
                var had = now.TryGetValue(k, out var was); var moved = had && was.L.Done == l.Done && was.L.Stage == l.Stage ? was.Moved : t;
                var j = ToJob(l, moved); now[k] = (l, moved, j.Total); if (!had || was.L != l || was.Shown != j.Total) say.Add(j);
            }
            foreach (var k in now.Keys.Where(k => !found.ContainsKey(k)).ToList())
            {
                var l = now[k].L; now.Remove(k); var j = new Job { Repo = k, Name = l.Name, Stage = "done", EntryId = Util.Hash(k) };
                if (l.Fresh && Here(k)) ready.Add(j); else j.Error = "Cancelled"; // an update, or called off: it only leaves the list
                say.Add(j);
            }
        }
        foreach (var j in say) Changed?.Invoke(j); foreach (var j in ready) { Log.Info("installed by its store: " + j.Repo); Finished?.Invoke(j); }
    }
    static bool Running(params string[] names) => names.Any(n => { var l = Process.GetProcessesByName(n); foreach (var p in l) p.Dispose(); return l.Length > 0; });
    bool Here(string key)
    {
        var id = key[(key.IndexOf(':') + 1)..];
        if (key.StartsWith("steam:")) return SteamApps().Any(d => Text(Path.Combine(d, $"appmanifest_{id}.acf")) is { } t && (SteamFlags(t) & 4) != 0);
        if (key.StartsWith("gog:")) { using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32); using var k = b.OpenSubKey(@"SOFTWARE\GOG.com\Games\" + id); return k != null; }
        return EpicFiles(EpicDir).Any(f => Text(f) is { } t && EpicLoad(t, true) is null && t.Contains($"\"{id}\""));
    }

    // ---------- Steam ----------
    static readonly string? Pretend = Paths.Testing ? Environment.GetEnvironmentVariable("SUMMA_TEST_STEAM") : null;
    static IEnumerable<string> SteamApps() => Pretend is { } p ? [p] : Stores.SteamLibraries().Select(l => Path.Combine(l, "steamapps"));
    static string? Manifest(string app) { foreach (var d in SteamApps()) try { if (Path.Combine(d, $"appmanifest_{app}.acf") is var f && File.Exists(f)) { using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); return s.ReadToEnd(); } } catch (IOException) { } return null; }
    /// <summary>Steam has begun on this game, or already finished it.</summary>
    internal static bool Started(string app) => Manifest(app) is { } t && SteamFlags(t) is var f && (f & 4 | f & 2 | f & 1024) != 0;
    /// <summary>It wasn't playable before this download.</summary>
    internal static bool Fresh(string app) => Manifest(app) is { } t && (SteamFlags(t) & 4) == 0;
    /// <summary>A file's text, read again only when it has changed. The store may be writing it, so this never holds it.</summary>
    string? Text(string f)
    {
        try
        {
            var at = File.GetLastWriteTimeUtc(f); if (!File.Exists(f)) { read.Remove(f); return null; } if (read.TryGetValue(f, out var r) && r.At == at) return r.Text;
            using var s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); var t = s.ReadToEnd(); read[f] = (at, t); return t;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return read.TryGetValue(f, out var r) ? r.Text : null; }
    }
    List<Load> Steam()
    {
        var l = new List<Load>(); bool? up = Pretend != null ? true : null; SteamLog();
        foreach (var dir in SteamApps().Where(Directory.Exists)) foreach (var f in Directory.EnumerateFiles(dir, "appmanifest_*.acf")) if (Text(f) is { } t && SteamLoad(t, true, steam) is { } x) l.Add((up ??= Running("steam")) ? x : x with { Stage = "paused" });
        return l;
    }
    /// <summary>What Steam last said about a game: it's working on it, it was paused, or it waits its turn.</summary>
    internal enum Pace { Going, Paused, Waiting }
    readonly Dictionary<string, Pace> steam = []; long steamRead; string steamRest = "";
    /// <summary>
    /// Steam's own diary. The files next to its games only change now and then: paused, they go on saying that a download has started, and
    /// resumed, that it hasn't. This is read on from where it was left.
    /// </summary>
    void SteamLog()
    {
        var f = Pretend is { } p ? Path.Combine(p, "content_log.txt") : Stores.SteamDir is { } d ? Path.Combine(d, "logs", "content_log.txt") : null; if (f is null || !File.Exists(f)) return;
        try
        {
            using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (s.Length < steamRead) { steamRead = 0; steamRest = ""; } if (s.Length == steamRead) return;
            if (steamRead == 0) steamRead = Math.Max(0, s.Length - 2_000_000); s.Position = steamRead; using var r = new StreamReader(s); var t = steamRest + r.ReadToEnd(); steamRead = s.Position;
            var end = t.LastIndexOf('\n') + 1; steamRest = t[end..]; ReadLog(t[..end], steam);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    static readonly Regex Diary = new(@"AppID (\d+) (?:(?:App|Workshop) update changed : (.*)|state changed : (.*)|scheduler finished : .*(result Suspended))", RegexOptions.Compiled);
    internal static void ReadLog(string text, Dictionary<string, Pace> into)
    {
        foreach (Match m in Diary.Matches(text))
        {
            var id = m.Groups[1].Value; bool Has(int g, string w) => m.Groups[g].Success && m.Groups[g].Value.Contains(w);
            into[id] = m.Groups[4].Success || Has(3, "(Suspended)") ? Pace.Paused : Has(2, "Running Update") && !Has(2, "Stopping") || Has(3, "Update Running") ? Pace.Going : m.Groups[2].Success && into.GetValueOrDefault(id, Pace.Waiting) == Pace.Paused ? Pace.Paused : Pace.Waiting;
        }
    }
    static string? Value(string t, string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;
    static long Number(string t, string k) => long.TryParse(Value(t, k), out var n) ? n : 0;
    static long SteamFlags(string t) => Number(t, "StateFlags");
    /// <summary>
    /// Steam's own state bits: 4 installed, 256 running, 512 paused, 1024 started, and one each from 2^20 for downloading, staging and committing.
    /// An installed game that only has an update planned for later isn't a download yet.
    /// </summary>
    internal static Load? SteamLoad(string t, bool up, Dictionary<string, Pace>? log = null)
    {
        if (Value(t, "appid") is not { Length: > 0 } id || Value(t, "name") is not { Length: > 0 } name || Stores.NotAGame(name)) return null;
        var f = SteamFlags(t); bool here = (f & 4) != 0, going = (f & (256 | 1024 | 1 << 20 | 1 << 21 | 1 << 22)) != 0; if (here && !going) return null; if (!here && (f & ~1L) == 0 && Number(t, "BytesToDownload") == 0) return null;
        long total = Number(t, "BytesToDownload"), done = Math.Min(Number(t, "BytesDownloaded"), total);
        Pace? pace = log != null && log.TryGetValue(id, out var said) ? said : null; if (pace is Pace.Going) going = true;
        var stage = !up || pace is Pace.Paused || pace is null && (f & 512) != 0 ? "paused" : !going || pace is Pace.Waiting ? "queued" : total > 0 && done >= total ? "installing" : "downloading";
        return new("steam:" + id, name, stage, done, total, !here);
    }

    // ---------- GOG ----------
    static readonly string GogJobs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"GOG.com\Galaxy\storage\jobs.db");
    static List<Load> Gog()
    {
        var l = new List<Load>(); if (!File.Exists(GogJobs)) return l;
        try
        {
            var up = new Lazy<bool>(() => Running("GalaxyClient"));
            foreach (var (table, fresh) in new[] { ("InstallProductJobs", true), ("UpdateProductJobs", false) })
                foreach (var r in Sqlite.Query(GogJobs, $"SELECT gameName, productId, downloadSize, downloadProgress FROM {table}")) if (GogLoad(r, fresh) is { } x) l.Add(up.Value ? x : x with { Stage = "paused" });
        }
        catch (IOException) { } // a version of Galaxy that keeps them differently
        return l;
    }
    /// <summary>GOG doesn't say whether its progress is bytes or a percentage. Up to 100 on a big download can only be the second.</summary>
    internal static Load? GogLoad(Dictionary<string, string> r, bool fresh)
    {
        if (r.GetValueOrDefault("productId") is not { Length: > 0 } id || r.GetValueOrDefault("gameName") is not { Length: > 0 } name) return null;
        long.TryParse(r.GetValueOrDefault("downloadSize"), out var total); long.TryParse(r.GetValueOrDefault("downloadProgress"), out var done); if (total > 1_000_000 && done is > 0 and <= 100) done = total * done / 100;
        return new("gog:" + id, name, "downloading", Math.Clamp(done, 0, Math.Max(0, total)), Math.Max(0, total), fresh);
    }

    // ---------- Epic ----------
    static readonly string EpicDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
    static IEnumerable<string> EpicFiles(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.item") : [];
    List<Load> Epic()
    {
        var l = new List<Load>(); bool? up = null;
        foreach (var f in EpicFiles(EpicDir).Concat(EpicFiles(Path.Combine(EpicDir, "Pending")))) if (Text(f) is { } t && EpicLoad(t, true) is { } x) l.Add((up ??= Running("EpicGamesLauncher")) ? x : x with { Stage = "paused" });
        return l;
    }
    /// <summary>Epic marks a game that isn't complete yet, but doesn't write down how far it is.</summary>
    internal static Load? EpicLoad(string text, bool up)
    {
        try
        {
            using var d = JsonDocument.Parse(text); var j = d.RootElement; string S(string k) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            if (!j.TryGetProperty("bIsIncompleteInstall", out var b) || b.ValueKind != JsonValueKind.True || S("AppName").Length == 0 || S("DisplayName").Length == 0 || S("MainGameAppName") is { Length: > 0 } main && main != S("AppName")) return null;
            return new("epic:" + S("AppName"), S("DisplayName"), up ? "downloading" : "paused", 0, 0, true);
        }
        catch (JsonException) { return null; }
    }
}
