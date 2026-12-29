using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Universal.Recomps;

/// <summary>
/// Reads and changes single values in a game's own settings file. TOML and INI are edited line by line, so comments,
/// order and everything this doesn't know about stay as they were. "Section/Key" names a key inside a section.
/// </summary>
internal sealed class Config
{
    readonly string path, format; readonly List<string> lines = []; JsonObject? json; readonly string eol = Environment.NewLine; bool dirty; public bool IsNew { get; }
    public Config(string p, string f)
    {
        path = p; format = f; IsNew = !File.Exists(p); var text = IsNew ? "" : File.ReadAllText(p);
        if (format == "json")
        {
            try { json = JsonNode.Parse(text.Length == 0 ? "{}" : text, null, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject; } catch (JsonException) { }
            if (json is null) throw new IOException($"{Path.GetFileName(p)} couldn't be read, so it was left alone."); return;
        }
        if (text.Contains('\n') && !text.Contains("\r\n")) eol = "\n"; lines.AddRange(text.Split('\n').Select(l => l.TrimEnd('\r'))); if (lines is [.., ""]) lines.RemoveAt(lines.Count - 1);
    }

    static (string Section, string Key) Cut(string k) { var i = k.LastIndexOf('/'); return i < 0 ? ("", k) : (k[..i], k[(i + 1)..]); }
    static string Bare(string s) => s.Trim().Trim('"', '\'').Trim();
    static readonly Regex Head = new(@"^\s*\[+\s*([^\]]+?)\s*\]+\s*(?:[#;].*)?$"), Pair = new(@"^(\s*)([^=:#;\[][^=]*?)(\s*=\s*)(.*)$");
    /// <summary>Where a value ends and a trailing comment begins.</summary>
    string Value(string raw, out string tail)
    {
        tail = ""; if (raw.Length == 0) return raw; var q = raw[0]; int at;
        if (q is '"' or '\'') { at = 1; while (at < raw.Length && (raw[at] != q || q == '"' && raw[at - 1] == '\\')) at++; at = Math.Min(raw.Length, at + 1); }
        else { at = format == "toml" ? raw.IndexOf('#') : Regex.Match(raw, @"\s[#;]") is { Success: true } m ? m.Index : -1; if (at < 0) at = raw.Length; }
        var v = raw[..at].TrimEnd(); tail = raw[v.Length..]; return v;
    }
    (int Line, int End) Find(string key)
    {
        var (section, name) = Cut(key); var at = ""; var end = section.Length == 0 ? -1 : -2;
        for (var i = 0; i < lines.Count; i++)
        {
            if (Head.Match(lines[i]) is { Success: true } h) { at = string.Join('/', h.Groups[1].Value.Split('.').Select(Bare)); if (!at.Equals(section, StringComparison.OrdinalIgnoreCase)) at = h.Groups[1].Value.Trim(); if (at.Equals(section, StringComparison.OrdinalIgnoreCase)) end = i; continue; }
            if (!at.Equals(section, StringComparison.OrdinalIgnoreCase)) continue; if (lines[i].Trim().Length > 0) end = i;
            if (Pair.Match(lines[i]) is { Success: true } p && Bare(p.Groups[2].Value).Equals(name, format == "toml" ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return (i, end);
        }
        return (-1, end);
    }
    public string? Get(string key)
    {
        if (json != null) { JsonNode? n = json; foreach (var k in key.Split('/')) n = n is JsonObject o ? o[k] : n is JsonArray a && int.TryParse(k, out var i) && i < a.Count ? a[i] : null; return n?.ToJsonString(); }
        return Find(key).Line is >= 0 and var l ? Value(Pair.Match(lines[l]).Groups[4].Value, out _) : null;
    }
    public void Set(string key, string value)
    {
        if (Get(key) is { } was && Same(was, value)) return; dirty = true;
        if (json != null)
        {
            JsonNode? v; try { v = JsonNode.Parse(value); } catch (JsonException) { v = JsonValue.Create(value); }
            var parts = key.Split('/'); var o = json; foreach (var k in parts[..^1]) { if (o[k] is not JsonObject next) o[k] = next = []; o = next; }
            o[parts[^1]] = v; return;
        }
        var (at, end) = Find(key); if (at >= 0) { var m = Pair.Match(lines[at]); Value(m.Groups[4].Value, out var tail); lines[at] = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + value + tail; return; }
        var (section, name) = Cut(key); var eq = lines.Select(l => Pair.Match(l)).FirstOrDefault(m => m.Success)?.Groups[3].Value ?? (format == "toml" ? " = " : "="); if (format == "toml" && !Regex.IsMatch(name, "^[A-Za-z0-9_-]+$") && !name.Contains('.')) name = $"\"{name}\"";
        if (end == -2) { if (lines.Count > 0) lines.Add(""); lines.Add($"[{(format == "toml" ? section.Replace('/', '.') : section)}]"); lines.Add(name + eq + value); } else lines.Insert(end + 1, name + eq + value);
    }
    /// <summary>1.0 and 1 are the same setting, and so are "x" and x.</summary>
    public static bool Same(string a, string b)
    {
        a = Bare(a); b = Bare(b); if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
        return double.TryParse(a, System.Globalization.CultureInfo.InvariantCulture, out var x) && double.TryParse(b, System.Globalization.CultureInfo.InvariantCulture, out var y) && Math.Abs(x - y) < 1e-6;
    }
    public void Save()
    {
        if (!dirty) return; Directory.CreateDirectory(Path.GetDirectoryName(path)!); var t = json?.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? string.Join(eol, lines) + eol;
        var tmp = path + ".new"; File.WriteAllText(tmp, t, new UTF8Encoding(false)); File.Move(tmp, path, true); dirty = false;
    }
}
