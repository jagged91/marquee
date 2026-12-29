using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Library;

/// <summary>
/// Runs Playnite's extensions. They need a 32-bit .NET Framework program around them, so that's what Universal.Playnite.exe is: one of it
/// runs while any extension is switched on, and they talk in lines of JSON. If an extension takes it down, Universal carries on.
/// </summary>
internal sealed class PlayniteHost(Settings settings) : IDisposable
{
    public const string Prefix = "pn:";
    /// <summary>Playnite's own folder. Only ever read.</summary>
    public static string Home { get; } = Environment.GetEnvironmentVariable("UNIVERSAL_PLAYNITE_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite");
    static string Root => Path.Combine(Paths.Data, "playnite");
    public static string Own => Path.Combine(Root, "Extensions");
    static string Exe => Path.Combine(Paths.App, "playnite", "Universal.Playnite.exe");
    /// <summary>Stores Universal reads by itself.</summary>
    static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) { "SteamLibrary_Builtin", "EpicGamesLibrary_Builtin", "GogLibrary_Builtin", "XboxLibrary_Builtin", "UplayLibrary_Builtin", "OriginLibrary_Builtin", "BattlenetLibrary_Builtin", "AmazonGamesLibrary_Builtin", "ItchioLibrary_Builtin", "HumbleLibrary_Builtin", "RockstarGamesLibrary_Builtin" };

    public Func<IEnumerable<object>> Games = () => [];
    /// <summary>Something an extension wants: changed, import, note, play, show, scan, window, ready.</summary>
    public Action<string, JsonElement>? News;

    public static Dictionary<string, string> Yaml(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string? key = null;
        foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.TrimEnd(); if (line.TrimStart().StartsWith('#')) continue; var m = Regex.Match(line, @"^([A-Za-z]\w*):\s*(.*)$");
            if (m.Success) { key = m.Groups[1].Value; var v = m.Groups[2].Value; d[key] = v is "|" or ">" or "|-" or ">-" ? "" : v.Length > 1 && v[0] is '"' or '\'' && v[^1] == v[0] ? v[1..^1] : v; }
            else if (key != null && line.Length > 0 && char.IsWhiteSpace(line[0]) && !line.TrimStart().StartsWith("- ") && !Regex.IsMatch(line, @"^\s+\w+:\s")) d[key] = (d[key] + " " + line.Trim()).Trim();
        }
        return d;
    }

    readonly ConcurrentDictionary<string, About> about = new(); sealed class About { public string Id { get; set; } = ""; public string? Name { get; set; } public string? Trouble { get; set; } public bool Waiting { get; set; } public bool Settings { get; set; } public bool Details { get; set; } public bool Library { get; set; } public List<string> Menu { get; set; } = []; }
    public static bool Works => File.Exists(Exe);
    public List<AddOn> All()
    {
        var l = new Dictionary<string, AddOn>(StringComparer.OrdinalIgnoreCase); if (!Works) return [];
        foreach (var root in new[] { Own, Path.Combine(Home, "Extensions") }.Where(Directory.Exists)) foreach (var d in Directory.GetDirectories(root))
            try
            {
                var f = Path.Combine(d, "extension.yaml"); if (!File.Exists(f)) continue; var y = Yaml(File.ReadAllText(f)); var type = y.GetValueOrDefault("Type") ?? ""; if (type.Contains("Theme")) continue; var folder = Path.GetFileName(d); var id = Prefix + folder; if (l.ContainsKey(id)) continue;
                var a = about.GetValueOrDefault(folder); var what = type switch { "GameLibrary" => "Adds games to your library", "MetadataProvider" => "Looks up game details", _ => "Adds features" };
                l[id] = new AddOn { Id = id, Dir = d, Name = y.GetValueOrDefault("Name") ?? folder, Author = y.GetValueOrDefault("Author"), Version = y.GetValueOrDefault("Version"), About = what, Extension = type.Length > 0 ? type : "GenericPlugin", Mine = Util.Under(d, Own), HasSettings = a?.Settings == true, Trouble = a?.Trouble, Known = Known.Contains(folder), Actions = [.. (a?.Menu ?? []).Select(t => new AddOnAction { Title = t, Command = t, For = "app" })] };
            }
            catch (IOException) { }
        return [.. l.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
    public List<AddOn> On => AddOns.Safe ? [] : [.. All().Where(a => settings.AddOns.Contains(a.Id))];

    // ---------- the helper ----------
    sealed class Talk { public required Process P; public required string For; public readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> Waiting = new(); public int Next; }
    Talk? talk; readonly SemaphoreSlim gate = new(1); int crashes; DateTime crashed; bool done;
    Talk Begin(string what)
    {
        var s = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), WorkingDirectory = Path.GetDirectoryName(Exe)! };
        var t = new Talk { P = Process.Start(s) ?? throw new IOException("The part of Universal that runs Playnite extensions didn't start."), For = what }; _ = Task.Run(() => Listen(t)); return t;
    }
    async Task Listen(Talk t)
    {
        while (await t.P.StandardOutput.ReadLineAsync() is { } line)
            try
            {
                var j = JsonDocument.Parse(line).RootElement;
                if (j.TryGetProperty("ev", out var ev)) { Hear(ev.GetString()!, j.TryGetProperty("p", out var p) ? p : default); continue; }
                if (!t.Waiting.TryRemove(j.GetProperty("id").GetInt32(), out var w)) continue;
                if (j.TryGetProperty("e", out var e) && e.ValueKind == JsonValueKind.String) w.TrySetException(new IOException(e.GetString())); else w.TrySetResult(j.TryGetProperty("r", out var r) ? r : default);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { Log.Warn("playnite: " + e.Message); }
        foreach (var w in t.Waiting.Values) w.TrySetException(new IOException("The extension stopped."));
        if (ReferenceEquals(t, talk)) { talk = null; if (!done && t.For.Length > 0) { Log.Warn("playnite: the helper went away"); crashes = crashed > DateTime.Now.AddMinutes(-10) ? crashes + 1 : 1; crashed = DateTime.Now; } }
    }
    void Hear(string ev, JsonElement p)
    {
        if (ev is "log" or "error") { var s = p.ValueKind == JsonValueKind.String ? p.GetString()! : p.ToString(); Log.Warn("playnite: " + (s.Length > 600 ? s[..600] : s)); return; }
        if (ev == "ready" && p.Deserialize<About>(Json.Opt) is { } a) about[a.Id] = a;
        try { News?.Invoke(ev, p); } catch (Exception e) { Log.Error("playnite " + ev, e); }
    }
    static async Task<JsonElement> Send(Talk t, string m, object p, int seconds)
    {
        var w = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously); var id = Interlocked.Increment(ref t.Next); t.Waiting[id] = w; var line = Json.Write(new { id, m, p });
        try { lock (t) { t.P.StandardInput.WriteLine(line); t.P.StandardInput.Flush(); } } catch (Exception e) when (e is IOException or ObjectDisposedException) { t.Waiting.TryRemove(id, out _); throw new IOException("The extension stopped."); }
        try { return await w.Task.WaitAsync(TimeSpan.FromSeconds(seconds)); } catch (TimeoutException) { t.Waiting.TryRemove(id, out _); throw new IOException("The extension took too long to answer."); }
    }
    static void End(Talk t) { try { t.P.StandardInput.Close(); if (!t.P.WaitForExit(5000)) t.P.Kill(true); } catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { } }

    /// <summary>The helper with everything that's switched on, started or restarted if that changed. Null when nothing is.</summary>
    async Task<Talk?> Ready()
    {
        var on = On; var want = string.Join("|", on.Select(a => a.Dir + a.Version)); if (talk is { } now && now.For == want && want.Length > 0) return now; if (!Works || done) return null;
        await gate.WaitAsync();
        try
        {
            if (talk is { } t) { if (t.For == want && want.Length > 0) return t; talk = null; await Task.Run(() => End(t)); about.Clear(); }
            if (want.Length == 0) return null; if (crashes >= 3 && crashed > DateTime.Now.AddMinutes(-10)) throw new IOException("A Playnite extension keeps crashing. Turn off the one you added last.");
            var n = Begin(want); var r = await Send(n, "start", new { data = Root, dirs = on.Select(a => a.Dir), language = Language(settings.Language), statuses = settings.Statuses, games = Games() }, 40 + 15 * on.Count);
            foreach (var a in r.Deserialize<List<About>>(Json.Opt) ?? []) { about[a.Id] = a; if (a.Trouble != null) Log.Warn($"playnite {a.Id}: {a.Trouble}"); }
            talk = n; Log.Info($"playnite: {on.Count} extensions running"); return n;
        }
        finally { gate.Release(); }
    }
    static string Language(string l) => (l == "auto" ? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : l) switch { "es" => "es_ES", "de" => "de_DE", "fr" => "fr_FR", "pt" => "pt_BR", "it" => "it_IT", "pl" => "pl_PL", "nl" => "nl_NL", "ru" => "ru_RU", "ja" => "ja_JP", "zh" => "zh_CN", _ => "en_US" };
    /// <summary>Starts, restarts or stops the helper so it matches the switches.</summary>
    public async Task Settle() { try { await Ready(); } catch (Exception e) when (e is IOException or JsonException or System.ComponentModel.Win32Exception) { Log.Warn("playnite: " + e.Message); News?.Invoke("note", JsonSerializer.SerializeToElement(new { title = e.Message, bad = true })); } }
    public async Task<JsonElement> Ask(string id, string m, object? game = null, object? more = null, int seconds = 60)
    {
        var t = await Ready() ?? throw new IOException("That add-on is switched off."); var p = new Dictionary<string, object?> { ["ext"] = id[Prefix.Length..], ["game"] = game }; if (more != null) foreach (var x in more.GetType().GetProperties()) p[x.Name] = x.GetValue(more);
        return await Send(t, m, p, seconds);
    }
    /// <summary>A controller button for whichever extension window is in front.</summary>
    public void Pad(string button, string? text = null)
    {
        if (talk is null) return; // one after another, so quick presses and letters arrive in order
        lock (about) presses = presses.ContinueWith(async _ => { try { await Ask(Prefix, "pad", null, new { button, text }, 5); } catch (Exception e) { Log.Warn("playnite: " + e.Message); } }, TaskScheduler.Default).Unwrap();
    }
    Task presses = Task.CompletedTask;
    /// <summary>Tells every running extension about something. Doesn't start any.</summary>
    public async Task<JsonElement> Tell(string what, object? game, object? more = null, int seconds = 60) { if (talk is null || On.Count == 0) return default; return await Ask(Prefix, "event", game, Join(new { what }, more), seconds); }
    static object Join(object a, object? b) => b is null ? a : new { what = a.GetType().GetProperty("what")!.GetValue(a), rom = V(b, "rom"), pid = V(b, "pid"), seconds = V(b, "seconds"), games = V(b, "games") };
    static object? V(object o, string n) => o.GetType().GetProperty(n)?.GetValue(o);
    /// <summary>One question that needs no extensions, asked of a helper of its own.</summary>
    public async Task<JsonElement> Once(string m, object p, int seconds) { if (!Works) throw new IOException("This copy of Universal is missing the part that reads Playnite's files."); var t = Begin(""); try { return await Send(t, m, p, seconds); } finally { _ = Task.Run(() => End(t)); } }
    public int? Pid => talk?.P.Id;
    public void Dispose() { done = true; if (talk is { } t) { talk = null; End(t); } }

    // ---------- what they know about a game ----------
    /// <summary>Descriptions arrive as web pages. Universal shows plain text.</summary>
    public static string? Plain(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null; var s = html;
        if (Regex.IsMatch(s, "<[a-zA-Z/]")) { s = Regex.Replace(s, @"<(script|style)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s*\n\s*", " "); s = Regex.Replace(s, @"<li\b[^>]*>", "\n• ", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"</?(p|h\d|div|ul|ol|table|tr)\b[^>]*>", "\n\n", RegexOptions.IgnoreCase); s = Regex.Replace(s, "<[^>]+>", ""); }
        s = WebUtility.HtmlDecode(s).Replace("\r", "").Replace('\u00a0', ' '); s = Regex.Replace(s, @"[ \t]*\n[ \t]*", "\n"); s = Regex.Replace(s, @"\n{3,}", "\n\n").Trim(); return s.Length == 0 ? null : s;
    }
    public static Meta? Read(JsonElement j, string from)
    {
        if (j.ValueKind != JsonValueKind.Object || j.Deserialize<Meta>(Json.Opt) is not { } m) return null; m.About = Plain(m.About); if (m.About != null) m.From = from; m.Critic = m.Critic is > 0 and <= 100 ? m.Critic : null; m.Community = m.Community is > 0 and <= 100 ? m.Community : null;
        m.Genres = m.Genres?.SelectMany(MetaService.Genre).Distinct().Take(6).ToList(); m.Features = m.Features?.Select(Feature).Distinct().ToList(); m.Links = m.Links?.Where(l => Uri.TryCreate(l.Url, UriKind.Absolute, out _)).DistinctBy(l => l.Url).Take(12).ToList(); return m;
    }
    /// <summary>Playnite and Steam have different words for the same thing, and filters should only list one.</summary>
    static string Feature(string f) => f.ToLowerInvariant() switch { "single player" or "singleplayer" => "Single-player", "multi-player" or "multiplayer" => "Multiplayer", "co-operative" or "co-op" or "coop" or "cooperative" => "Co-op", "split screen" or "splitscreen" or "shared/split screen" => "Same screen", _ => f };
    public object Describe(Entry e, Meta m, SystemDef? sys) => new
    {
        id = e.Id, name = e.CustomName ?? e.Name, source = e.Source, ext = e.Ext?[Prefix.Length..], storeId = e.ExtId ?? e.SteamAppId, system = e.System, systemName = sys?.Name, installed = e.Installed, fav = e.Favorite, hidden = e.Hidden, played = e.PlaySeconds, count = e.PlayCount, last = e.LastPlayed, added = e.Added, notes = e.Notes, score = e.Score, dir = e.InstallDir, size = e.Size, status = e.Status, lists = e.Lists,
        roms = e.Files?.Select(f => f.Path), facts = new { about = m.About, genres = m.Genres, tags = m.Tags, features = m.Features, developers = m.Developers, publishers = m.Publishers, series = m.Series, regions = m.Regions, age = m.Age, released = m.Released, critic = m.Critic, community = m.Community, links = m.Links },
    };

    // ---------- games from library extensions ----------
    sealed class Found { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public bool Installed { get; set; } public string? Folder { get; set; } public long Played { get; set; } public DateTime? Last { get; set; } public string? Target { get; set; } public string? Args { get; set; } public JsonElement Details { get; set; } }
    public static Entry? Entry(string ext, string name, JsonElement j, bool manual = false)
    {
        if (j.Deserialize<Found>(Json.Opt) is not { Name.Length: > 0, Id.Length: > 0 } g) return null; var id = Util.Hash($"addon:{ext}:{g.Id}"); if (Read(g.Details, name) is { } m) Owned.Seeds[id] = m;
        var file = g.Target != null && Path.IsPathRooted(g.Target); return new Entry { Id = id, Name = g.Name, Kind = Kind.Game, Source = name, Ext = ext, ExtId = g.Id, Installed = g.Installed, InstallDir = string.IsNullOrEmpty(g.Folder) ? null : g.Folder, StorePlay = g.Played, StoreLast = g.Last, Manual = manual, Launch = g.Target is null ? new() { Type = "extension", Target = ext } : new() { Type = file ? "exe" : "uri", Target = file ? Util.Norm(g.Target) : g.Target, Args = g.Args, Cwd = file ? Path.GetDirectoryName(g.Target) : null } };
    }
    public async Task<List<Entry>> Library()
    {
        var all = new List<Entry>();
        foreach (var a in On.Where(a => a.Extension == "GameLibrary"))
            try { foreach (var g in (await Ask(a.Id, "library", seconds: 260)).EnumerateArray()) if (Entry(a.Id, a.Name, g) is { } e) all.Add(e); }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { Log.Warn($"playnite {a.Id}: {e.Message}"); if (lastGames.TryGetValue(a.Id, out var had)) all.AddRange(had); continue; }
            finally { lastGames[a.Id] = [.. all.Where(e => e.Ext == a.Id)]; }
        return all;
    }
    readonly Dictionary<string, List<Entry>> lastGames = [];
    public async Task<Meta?> Details(Entry e, object game)
    {
        Meta? m = null;
        foreach (var a in On.Where(a => a.Extension == "MetadataProvider" || a.Id == e.Ext || about.GetValueOrDefault(a.Id[Prefix.Length..])?.Details == true))
            try { if (Read(await Ask(a.Id, "details", game, seconds: 75), a.Name) is { } x) m = m is null ? x : m.With(x); } catch (Exception x) when (x is IOException or JsonException) { Log.Warn($"playnite {a.Id}: {x.Message}"); }
        return m;
    }
}
