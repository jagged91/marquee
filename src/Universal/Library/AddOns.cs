using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Shell;

namespace Universal.Library;

internal sealed class AddOn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    /// <summary>A style sheet that restyles the whole interface.</summary>
    public string? Theme { get; set; }
    /// <summary>Command that prints a JSON list of games.</summary>
    public string? Library { get; set; }
    /// <summary>Command that reads a game as JSON and prints details about it as JSON.</summary>
    public string? Details { get; set; }
    /// <summary>Commands by event: gameStarting, gameStarted, gameStopped, appStarted, appStopped, libraryUpdated.</summary>
    public Dictionary<string, string> Events { get; set; } = [];
    public List<AddOnAction> Actions { get; set; } = [];
    public string? Repo { get; set; }
    /// <summary>The release it was installed from.</summary>
    public string? Tag { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Dir { get; set; } = "";
    /// <summary>What kind of Playnite extension this is, or null for one of Universal's own.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Extension { get; set; }
    /// <summary>For Playnite extensions: installed through Universal, so Universal may remove it.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Mine { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasSettings { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? Trouble { get; set; }
    /// <summary>Reads a store that Universal reads by itself.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Known { get; set; }
}
internal sealed class AddOnAction { public string Title { get; set; } = ""; public string Command { get; set; } = ""; /// <summary>game | app</summary>
    public string For { get; set; } = "game"; }

/// <summary>
/// Add-ons are folders with an addon.json. They can be written in anything that runs from a command line, because Universal
/// talks to them through environment variables, standard input and standard output. See docs/ADDONS.md.
/// </summary>
internal sealed class AddOns(Settings settings)
{
    public static string Root => Path.Combine(Paths.Data, "addons");
    public static bool Safe;
    public PlayniteHost Playnite { get; } = new(settings); public Func<Entry, object> Describe = e => new { id = e.Id, name = e.Name };
    public List<AddOn> All
    {
        get
        {
            var l = new List<AddOn>();
            if (Directory.Exists(Root)) foreach (var d in Directory.GetDirectories(Root))
                if (Json.Load<AddOn>(Path.Combine(d, "addon.json")) is { } a) { a.Id = Path.GetFileName(d); a.Dir = d; if (a.Name.Length == 0) a.Name = a.Id; if (a.Theme != null && !Inside(d, a.Theme)) a.Theme = null; l.Add(a); }
            return l;
        }
    }
    public IEnumerable<AddOn> Everything => [.. All, .. Playnite.All()];
    static bool Inside(string dir, string rel) { var p = Path.GetFullPath(Path.Combine(dir, rel)); return Util.Under(p, dir) && File.Exists(p); }
    public IEnumerable<AddOn> On => Safe ? [] : All.Where(a => settings.AddOns.Contains(a.Id));

    static Process? Start(AddOn a, string command, Dictionary<string, string> facts, bool talk)
    {
        command = command.Replace("{dir}", a.Dir); var (file, args) = Around.Split(command);
        if (file is null) { var m = Regex.Match(command, "^\"?([^\" ]+)\"?\\s*(.*)$", RegexOptions.Singleline); if (Inside(a.Dir, m.Groups[1].Value)) { file = Path.Combine(a.Dir, m.Groups[1].Value); args = m.Groups[2].Value; } }
        var s = file is null ? new ProcessStartInfo("cmd.exe", $"/d /s /c \"{command}\"") : Path.GetExtension(file).ToLowerInvariant() switch { ".ps1" => new("powershell.exe", "-NoProfile -NonInteractive -OutputFormat Text -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes($"$OutputEncoding=[Console]::OutputEncoding=[Console]::InputEncoding=New-Object Text.UTF8Encoding $false; try {{ {Around.Load(file)} {args} }} catch {{ [Console]::Error.WriteLine($_); exit 1 }}"))), ".bat" or ".cmd" => new("cmd.exe", $"/d /c \"\"{file}\" {args}\""), _ => new(file, args) };
        s.WorkingDirectory = a.Dir; s.UseShellExecute = false; s.CreateNoWindow = true; foreach (var (k, v) in facts.Append(new("DATA", Paths.Data))) s.Environment["UNIVERSAL_" + k] = s.Environment["MARQUEE_" + k] = v; // the second for add-ons from before the new name
        if (talk) { s.RedirectStandardOutput = s.RedirectStandardInput = s.RedirectStandardError = true; s.StandardOutputEncoding = s.StandardInputEncoding = new UTF8Encoding(false); }
        return Process.Start(s);
    }
    static async Task<string?> Ask(AddOn a, string command, string input, int seconds)
    {
        using var p = Start(a, command, [], true); if (p is null) return null; using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var text = p.StandardOutput.ReadToEndAsync(limit.Token); var err = p.StandardError.ReadToEndAsync(limit.Token);
        try { await p.StandardInput.WriteAsync(input); p.StandardInput.Close(); } catch (IOException) { }
        try { await p.WaitForExitAsync(limit.Token); if (p.ExitCode != 0) { Log.Warn($"add-on {a.Id}: exit {p.ExitCode} {(await err).Trim()}"); return null; } return await text; }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } Log.Warn($"add-on {a.Id} took too long and was stopped"); return null; }
    }

    sealed class Game { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Target { get; set; } = ""; public string? Args { get; set; } public string? Folder { get; set; } public bool Installed { get; set; } = true; public string? Install { get; set; } public string? Uninstall { get; set; } public long Played { get; set; } public Meta? Details { get; set; } }
    public List<Entry> Games()
    {
        var all = new List<Entry>();
        foreach (var a in On.Where(a => a.Library != null))
            try
            {
                if (Ask(a, a.Library!, "", 90).GetAwaiter().GetResult() is not { } t) continue;
                foreach (var g in Json.Read<List<Game>>(t) ?? [])
                {
                    if (g.Name.Length == 0 || g.Id.Length == 0) continue; var id = Util.Hash($"addon:{a.Id}:{g.Id}"); if (g.Details != null) Owned.Seeds[id] = g.Details.With(new Meta { From = a.Name });
                    var file = Path.IsPathRooted(g.Target); all.Add(new Entry { Id = id, Name = g.Name, Kind = Kind.Game, Source = a.Name, Installed = g.Installed, InstallDir = g.Folder, InstallUri = g.Install, UninstallUri = g.Uninstall, StorePlay = g.Played, Launch = new() { Type = file ? "exe" : "uri", Target = file ? Util.Norm(g.Target) : g.Target, Args = g.Args, Cwd = g.Folder } });
                }
            }
            catch (Exception e) when (e is JsonException or IOException or System.ComponentModel.Win32Exception) { Log.Warn($"add-on {a.Id}: {e.Message}"); }
        all.AddRange(Playnite.Library().GetAwaiter().GetResult()); return all;
    }
    /// <summary>The first of Universal's own add-ons that knows the game, with gaps filled by Playnite extensions.</summary>
    public async Task<Meta?> Details(Entry e) { var m = await Mine(e); return await Playnite.Details(e, Describe(e)) is { } p ? m is null ? p : m.With(p) : m; }
    async Task<Meta?> Mine(Entry e)
    {
        foreach (var a in On.Where(a => a.Details != null))
            if (await Ask(a, a.Details!, Json.Write(new { id = e.Id, name = e.CustomName ?? e.Name, system = e.System, source = e.Source }), 30) is { Length: > 2 } t && Json.Read<Meta>(t) is { } m) { m.From ??= a.Name; return m; }
        return null;
    }
    public void Tell(string ev, Dictionary<string, string> facts) { foreach (var a in On) if (a.Events.TryGetValue(ev, out var c)) try { using var _ = Start(a, c, facts, false); } catch (Exception e) { Log.Warn($"add-on {a.Id} {ev}: {e.Message}"); } }
    /// <summary>For moments in a game. Returns false when an extension says it shouldn't start.</summary>
    public bool Tell(string ev, Dictionary<string, string> facts, Session s, long seconds = 0)
    {
        Tell(ev, facts); if (Playnite.Pid is null) return true; var ask = Playnite.Tell(ev, Describe(s.Entry), new { rom = facts.GetValueOrDefault("GAME_ROM"), pid = (int)s.RootPid, seconds }, ev == "gameStarting" ? 45 : 20);
        if (ev != "gameStarting") { _ = ask.ContinueWith(t => Log.Warn("playnite: " + t.Exception!.GetBaseException().Message), TaskContinuationOptions.OnlyOnFaulted); return true; }
        try { return !(ask.GetAwaiter().GetResult() is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("cancel", out var c) && c.GetBoolean()); } catch (IOException e) { Log.Warn("playnite: " + e.Message); return true; }
    }
    public void Do(string id, int action, Entry? e) { var a = On.FirstOrDefault(x => x.Id == id) ?? throw new IOException("That add-on is switched off."); using var _ = Start(a, a.Actions[action].Command, e is null ? new() { ["EVENT"] = "action" } : Around.Facts(e, "action"), false); }

    /// <summary>Unpacks a downloaded archive into place. The folder name comes from the project, never from the archive.</summary>
    public AddOn Put(string repo, string unpacked, string? tag = null)
    {
        var at = Directory.EnumerateFiles(unpacked, "addon.json", SearchOption.AllDirectories).MinBy(f => f.Length) ?? throw new IOException("There's no addon.json in that project, so it isn't a Universal add-on.");
        var a = Json.Load<AddOn>(at) ?? throw new IOException("Its addon.json can't be read."); var id = repo.Replace('/', '.').ToLowerInvariant(); var to = Path.Combine(Root, id); Directory.CreateDirectory(Root);
        a.Repo = repo; a.Tag = tag; Json.Save(at, a, true); var from = Path.GetDirectoryName(at)!; Store.Fit.Replace(from, to, "addon." + id, f => f.Equals("addon.json", StringComparison.OrdinalIgnoreCase) ? false : null); a.Id = id; a.Dir = to; return a;
    }
    internal static void CopyAll(string from, string to) { foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) { var t = Path.Combine(to, Path.GetRelativePath(from, f)); Directory.CreateDirectory(Path.GetDirectoryName(t)!); File.Copy(f, t, true); } }
}
