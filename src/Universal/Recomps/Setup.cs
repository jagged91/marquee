using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Recomps;

internal sealed record InputFormat(bool Folder, List<string> Ext, List<string> Requires);
internal sealed record InputCheck(string? File, string? Xdvdfs, string? Iso, List<string> Ids, string? N64);
internal sealed record Dump(string Name, long Size, string Crc);
/// <summary>One thing the player has to bring: the game, a disc, an update.</summary>
internal sealed record SetupInput(string Id, string Label, string? Help, string Role, bool Optional, List<InputFormat> Formats, InputCheck Check, List<Dump> Dumps, string? Into, string? Name, string? Sha256, string? Destination, string? Extract, List<string> Contains)
{
    public InputFormat? Format(string path, bool dir) => Formats.FirstOrDefault(f => f.Folder == dir && (dir || f.Ext.Count == 0 || f.Ext.Contains(Path.GetExtension(path).TrimStart('.').ToLowerInvariant())));
    public bool Takes(string path, bool dir) => Format(path, dir) != null;
    public int DiscNo => Role == "disc" && Regex.Match(Id, @"^disc(\d+)$") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
    public bool Copy => Role is "game" or "disc";
}
internal sealed record Where(string Path, string? If);
internal sealed record ConfigFile(string Id, string Format, List<Where> File, string? GamePath, Dictionary<string, string> Ensure, Dictionary<string, string> Always, Dictionary<string, string> New);
internal sealed record Choice(string Label, Dictionary<string, string> Set, List<string> Args);
internal sealed record Slide(string Key, double Min, double Max, double Step, string Format);
internal sealed record Setting(string Id, string Label, string? Help, string? Group, bool Advanced, string In, List<Choice> Choices, Slide? Slider, List<string> Args, Dictionary<string, string> Defaults, Dictionary<string, List<string>> When);
internal sealed record Pack(string Id, string Name, List<string> Args, List<string> Inputs, List<string>? Saves, string? Console, string? EditionOf);
internal sealed record PrepOption(string Id, string Label, string? Note, List<string> Args, bool Default);
internal sealed record Prepare(List<string> Program, List<string> Args, Dictionary<string, string> Env, string Label, List<string> Done, bool KeepsCopy, List<PrepOption> Options);
internal sealed record SetupAction(string Id, string Label, string? Help, string? Open, string? Clear);

/// <summary>
/// A project's recomplauncher.json: what it needs from the player, how it's prepared, started and configured.
/// The format is open to any launcher. Fields this doesn't know are ignored, so newer files still work.
/// </summary>
internal sealed class Setup
{
    public string? Name; public string? Repo;
    public List<SetupInput> Inputs = []; public List<string> Program = [], Args = []; public Dictionary<string, string> Env = [];
    public Prepare? Prepare; public List<ConfigFile> Config = []; public List<Setting> Settings = []; public HashSet<string> AdvancedGroups = [];
    public List<Pack> Games = []; public List<string>? Saves; public Dictionary<string, List<Where>> Folders = []; public List<SetupAction> Actions = []; public Dictionary<string, string> ExitCodes = [];
    public bool OwnDiscord; public string? Minimum, Notes;
    /// <summary>Set when it can't be set up without console keys, which Universal doesn't handle.</summary>
    public bool NeedsKeys;

    // ---------- reading ----------
    static string? S(JsonElement j, string k) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(k, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), JsonValueKind.True => "true", JsonValueKind.False => "false", _ => null } : null;
    static bool B(JsonElement j, string k) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
    static double N(JsonElement j, string k, double or) => j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : or;
    static IEnumerable<JsonElement> A(JsonElement j, string k) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(k, out var v) ? v.ValueKind switch { JsonValueKind.Array => v.EnumerateArray(), JsonValueKind.String or JsonValueKind.Object => [v], _ => [] } : [];
    static List<string> L(JsonElement j, string k) => [.. A(j, k).Where(v => v.ValueKind is JsonValueKind.String or JsonValueKind.Number).Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText())];
    static Dictionary<string, string> D(JsonElement j, string k) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Object ? v.EnumerateObject().Where(x => x.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null)).ToDictionary(x => x.Name, x => x.Value.ValueKind == JsonValueKind.String ? x.Value.GetString()! : x.Value.GetRawText()) : [];
    static List<Where> W(JsonElement j, string k) => [.. A(j, k).Select(v => v.ValueKind == JsonValueKind.String ? new Where(v.GetString()!, null) : S(v, "path") is { } p ? new Where(p, S(v, "if")) : null).OfType<Where>()];

    public static Setup? Parse(string text) { try { using var d = JsonDocument.Parse(text, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); return Read(d.RootElement); } catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException) { Log.Warn("setup file: " + e.Message); return null; } }
    public static Setup? Read(JsonElement j)
    {
        if (j.ValueKind != JsonValueKind.Object || !j.TryGetProperty("start", out var st) || L(st, "program") is not { Count: > 0 } prog) return null;
        var s = new Setup { Name = S(j, "name"), Repo = S(j, "repo"), Program = prog, Args = L(st, "args"), Env = D(st, "env"), OwnDiscord = B(j, "handles_discord_presence"), ExitCodes = D(j, "exit_codes") };
        var raw = A(j, "inputs").ToList(); if (j.TryGetProperty("game", out var old) && old.ValueKind == JsonValueKind.Object && raw.All(i => S(i, "id") != "game")) { raw.Insert(0, old); if (old.TryGetProperty("update", out var up) && up.ValueKind == JsonValueKind.Object) raw.Add(up); }
        var keys = new HashSet<string>(); var hard = false; var named = raw.SelectMany(i => A(i, "formats")).SelectMany(f => L(f, "requires")).ToHashSet();
        foreach (var i in raw)
        {
            var legacy = i.Equals(old); var id = S(i, "id") ?? (legacy ? "game" : "update"); var role = S(i, "role") ?? (id == "update" ? "update" : "game"); var shared = S(i, "shared");
            if (role == "key" || shared != null && !shared.StartsWith("nvidia.")) { keys.Add(id); hard |= !B(i, "optional") && !named.Contains(id); continue; }
            if (shared != null) continue; // a vendor's file the game can do without
            var formats = A(i, "formats").Select(f => new InputFormat(S(f, "type") is "folder" or "directory", [.. L(f, "extensions").Select(x => x.TrimStart('.').ToLowerInvariant())], L(f, "requires"))).ToList();
            if (formats.Count == 0) formats = (S(i, "kind") ?? "either") switch { "file" => [new(false, [], [])], "folder" => [new(true, [], [])], _ => [new(false, [], []), new(true, [], [])] };
            var c = i.TryGetProperty("check", out var ch) ? ch : default;
            s.Inputs.Add(new(id, S(i, "label") ?? "Your copy of the game", S(i, "help"), role, B(i, "optional"), formats, new(S(c, "file"), S(c, "xdvdfs"), S(c, "iso9660"), L(c, "ids"), S(c, "n64_id")),
                [.. A(i, "dumps").Where(x => S(x, "crc32") != null).Select(x => new Dump(S(x, "name") ?? "", (long)N(x, "size", 0), S(x, "crc32")!.TrimStart('0').ToLowerInvariant()))], S(i, "into"), S(i, "name"), S(i, "sha256"), S(i, "destination"), S(i, "extract"), L(i, "contains")));
        }
        // Formats that only work with console keys are left out; if that was the only way in, say so instead of asking.
        foreach (var i in s.Inputs) { var had = i.Formats.Count; i.Formats.RemoveAll(f => f.Requires.Any(keys.Contains)); if (had > 0 && i.Formats.Count == 0) hard |= !i.Optional; }
        s.Inputs.RemoveAll(i => i.Formats.Count == 0); s.NeedsKeys = hard;
        if (j.TryGetProperty("prepare", out var p) && L(p, "program") is { Count: > 0 } pp)
            s.Prepare = new(pp, L(p, "args"), D(p, "env"), S(p, "label") ?? "Preparing the game", L(p, "done"), B(p, "keeps_copy"), [.. A(p, "options").Where(o => S(o, "id") != null && L(o, "args").Count > 0 && (L(o, "os") is not { Count: > 0 } os || os.Contains("windows"))).Select(o => new PrepOption(S(o, "id")!, S(o, "label") ?? S(o, "id")!, S(o, "note") ?? S(o, "help"), L(o, "args"), B(o, "default")))]);
        foreach (var c in A(j, "config")) if (W(c, "file") is { Count: > 0 } f) s.Config.Add(new(S(c, "id") ?? "main", (S(c, "format") ?? Path.GetExtension(f[0].Path).TrimStart('.')).ToLowerInvariant(), f, S(c, "game_path"), D(c, "ensure"), D(c, "always"), D(c, "new")));
        s.AdvancedGroups = [.. A(j, "groups").Where(g => B(g, "advanced")).Select(g => S(g, "id") ?? S(g, "label") ?? "")];
        foreach (var x in A(j, "settings"))
        {
            if (S(x, "id") is not { } id || S(x, "label") is not { } label) continue; Slide? sl = x.TryGetProperty("slider", out var q) && q.ValueKind == JsonValueKind.Object ? new(S(q, "key") ?? id, N(q, "min", 0), N(q, "max", 100), Math.Max(N(q, "step", 1), 1e-6), S(q, "format") ?? "%g") : null;
            var choices = A(x, "choices").Where(c => S(c, "label") != null).Select(c => new Choice(S(c, "label")!, D(c, "set"), L(c, "args"))).ToList(); if (sl is null && choices.Count == 0) continue; // key bindings are for a keyboard
            var when = new Dictionary<string, List<string>>(); if (x.TryGetProperty("when", out var w) && w.ValueKind == JsonValueKind.Object) foreach (var o in w.EnumerateObject()) when[o.Name] = L(w, o.Name) is { Count: > 0 } l ? l : [S(w, o.Name) ?? ""];
            s.Settings.Add(new(id, label, S(x, "help"), S(x, "group"), B(x, "advanced"), S(x, "in") ?? "main", choices, sl, L(x, "args"), D(x, "defaults"), when));
        }
        foreach (var g in A(j, "games")) if (S(g, "id") is { } id && S(g, "name") is { } n) s.Games.Add(new(id, n, L(g, "args"), L(g, "inputs"), g.TryGetProperty("saves", out _) ? L(g, "saves") : null, S(g, "console"), S(g, "edition_of")));
        if (s.Games.Count < 2) { if (s.Games is [var only]) { s.Args.AddRange(only.Args); s.Saves = only.Saves; } s.Games = []; }
        if (j.TryGetProperty("saves", out _)) s.Saves = L(j, "saves");
        if (j.TryGetProperty("folders", out var fo) && fo.ValueKind == JsonValueKind.Object) foreach (var f in fo.EnumerateObject()) s.Folders[f.Name] = W(fo, f.Name);
        foreach (var a in A(j, "actions")) if (S(a, "id") is { } id && S(a, "label") is { } l) s.Actions.Add(new(id, l, S(a, "help"), S(a, "open"), S(a, "clear")));
        if (j.TryGetProperty("system", out var sy) && sy.ValueKind == JsonValueKind.Object) { s.Minimum = Say(sy, "minimum"); s.Notes = Say(sy, "windows"); }
        return s;
    }
    static string? Say(JsonElement j, string k) => !j.TryGetProperty(k, out var v) ? null : v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Array => string.Join(", ", v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString())), JsonValueKind.Object => string.Join(", ", v.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.String).Select(x => x.Value.GetString())), _ => null } is { Length: > 0 } s ? s : null;

    // ---------- what the player has to bring ----------
    /// <summary>Inputs that matter for this game of the pack, and for the kinds of file already picked.</summary>
    public List<SetupInput> Asked(string? game, IReadOnlyDictionary<string, string> have)
    {
        var claimed = Games.SelectMany(g => g.Inputs).ToHashSet(); var mine = Games.FirstOrDefault(g => g.Id == game)?.Inputs;
        var l = Inputs.Where(i => !claimed.Contains(i.Id) || game is null || mine?.Contains(i.Id) == true).ToList(); var named = l.SelectMany(i => i.Formats).SelectMany(f => f.Requires).ToHashSet();
        HashSet<string> shown = [.. l.Where(i => !named.Contains(i.Id)).Select(i => i.Id)];
        for (var more = true; more;) { more = false; foreach (var i in l.Where(i => shown.Contains(i.Id)).ToList()) if (have.TryGetValue(i.Id, out var p)) foreach (var r in i.Format(p, Directory.Exists(p))?.Requires ?? []) more |= shown.Add(r); }
        return [.. l.Where(i => shown.Contains(i.Id)).OrderBy(i => i.Role switch { "game" => 0, "disc" => 1, "update" => 3, "dlc" => 4, _ => 2 })];
    }
}

/// <summary>Fills in the places a setup file can mention.</summary>
internal sealed class Places(string install, IReadOnlyDictionary<string, string> inputs, string pad, HashSet<string>? sheets = null)
{
    public string Install => install; public string Data => Path.Combine(install, "recompdata");
    static string Known(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    /// <summary>Null when it mentions something the player hasn't picked: the whole value is left out then.</summary>
    public string? Fill(string s)
    {
        var missing = false;
        var r = Regex.Replace(s, @"\{(install|data|documents|local|config|appdata|home|pad|game|input:([\w-]+))\}", m =>
        {
            if (m.Groups[2].Success || m.Value == "{game}") { var id = m.Groups[2].Success ? m.Groups[2].Value : "game"; if (!inputs.TryGetValue(id, out var p)) { missing = true; return ""; } return sheets?.Contains(id) == true ? p : Disc.DataTrack(p); }
            return m.Groups[1].Value switch { "install" => install, "data" => Data, "documents" => Known(Environment.SpecialFolder.MyDocuments), "local" => Known(Environment.SpecialFolder.LocalApplicationData), "config" or "appdata" => Known(Environment.SpecialFolder.ApplicationData), "home" => Known(Environment.SpecialFolder.UserProfile), _ => pad };
        });
        return missing ? null : r;
    }
    public List<string> Fill(IEnumerable<string> l) => [.. l.Select(Fill).OfType<string>()];
    /// <summary>As a path on disk, or null if it tries to climb out of the places above.</summary>
    public string? At(string s) { if (s.Split('/', '\\').Contains("..") || Fill(s) is not { } f) return null; var p = Path.IsPathRooted(f) ? f : Path.Combine(install, f); p = Path.GetFullPath(p); return Util.Under(p, install) || Util.Under(p, Known(Environment.SpecialFolder.UserProfile)) || Util.Under(p, Known(Environment.SpecialFolder.MyDocuments)) ? p : null; }
    public string? Pick(List<Where> l) => l.Where(w => w.If is null || At(w.If) is { } c && (File.Exists(c) || Directory.Exists(c))).Select(w => At(w.Path)).FirstOrDefault(p => p != null);
    public string? Program(IEnumerable<string> names) => names.Where(n => Path.GetExtension(n).ToLowerInvariant() is ".exe" or ".cmd" or ".bat").Select(n => Path.GetFullPath(Path.Combine(install, n.Replace("{install}/", "").Replace('/', '\\')))).FirstOrDefault(p => Util.Under(p, install) && File.Exists(p));
}

/// <summary>printf-style numbers, as setup files write them.</summary>
internal static class Printf
{
    public static string Num(string format, double v)
    {
        var c = CultureInfo.InvariantCulture; var m = Regex.Match(format, @"%[+ 0-]*\d*(?:\.(\d+))?(?:l|ll|h)?([dieEfgGu])"); if (!m.Success) return v.ToString("0.######", c);
        var n = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 6; var t = m.Groups[2].Value switch { "d" or "i" or "u" => Math.Round(v).ToString("0", c), "f" => v.ToString("F" + n, c), _ => v.ToString("0." + new string('#', Math.Max(1, n)), c) };
        return format[..m.Index].Replace("%%", "%") + t + format[(m.Index + m.Length)..].Replace("%%", "%");
    }
}
