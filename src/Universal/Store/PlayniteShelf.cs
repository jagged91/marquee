using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Library;

namespace Universal.Store;

/// <summary>Playnite's public list of add-ons, so its extensions can be found and installed from the couch.</summary>
internal static class PlayniteShelf
{
    internal sealed class Item { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? About { get; set; } public string? Author { get; set; } /// <summary>library | metadata | generic</summary>
        public string Type { get; set; } = ""; public string Installer { get; set; } = ""; }
    const int Api = 6, Minor = 20; static string Saved => Path.Combine(Paths.Cache, "playnite-addons.json"); static readonly SemaphoreSlim gate = new(1);

    public static async Task<List<Item>> All()
    {
        await gate.WaitAsync();
        try
        {
            if (File.Exists(Saved) && File.GetLastWriteTime(Saved) > DateTime.Now.AddDays(-1) && Json.Load<List<Item>>(Saved) is { Count: > 0 } had) return had;
            try
            {
                using var zip = new ZipArchive(new MemoryStream(await Net.Http.GetByteArrayAsync("https://codeload.github.com/JosefNemec/PlayniteAddonDatabase/zip/refs/heads/master"))); var l = new List<Item>();
                foreach (var e in zip.Entries)
                {
                    var m = Regex.Match(e.FullName, @"/addons/(library|metadata|generic)/[^/]*/?.*\.ya?ml$", RegexOptions.IgnoreCase); if (!m.Success || e.Length > 200_000) continue; using var r = new StreamReader(e.Open()); var y = PlayniteHost.Yaml(r.ReadToEnd()); string? V(string k) => y.GetValueOrDefault(k) is { Length: > 0 } v ? v : null;
                    if (V("AddonId") is { } id && V("Name") is { } name && V("InstallerManifestUrl") is { } u && Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == "https") l.Add(new() { Id = id, Name = name, About = V("ShortDescription") ?? V("Description"), Author = V("Author"), Type = m.Groups[1].Value.ToLowerInvariant(), Installer = u });
                }
                l = [.. l.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)]; Directory.CreateDirectory(Paths.Cache); Json.Save(Saved, l); return l;
            }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidDataException) { Log.Warn("playnite list: " + e.Message); return Json.Load<List<Item>>(Saved) ?? throw new IOException("Playnite's add-on list can't be reached right now."); }
        }
        finally { gate.Release(); }
    }

    internal sealed record Package(Version Version, string Url);
    /// <summary>The newest version made for the Playnite this copy of Universal stands in for.</summary>
    internal static Package? Newest(string manifest)
    {
        var l = new List<Package>(); Dictionary<string, string>? now = null; var indent = -1; var inside = false;
        void Done() { if (now != null && Version.TryParse(Dots(now.GetValueOrDefault("Version")), out var v) && now.GetValueOrDefault("PackageUrl") is { } u && Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == "https" && (!Version.TryParse(Dots(now.GetValueOrDefault("RequiredApiVersion")), out var a) || a.Major == Api && a.Minor <= Minor)) l.Add(new(v, u)); now = null; }
        foreach (var raw in manifest.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.TrimEnd(); if (line.Length == 0 || line.TrimStart().StartsWith('#')) continue; if (line.StartsWith("Packages:")) { inside = true; continue; } if (!inside) continue; var pad = line.Length - line.TrimStart().Length; var t = line.TrimStart();
            if (pad == 0 && !t.StartsWith('-')) break; if (t.StartsWith("- ") && (indent < 0 || pad == indent)) { Done(); indent = pad; now = new(StringComparer.OrdinalIgnoreCase); t = t[2..].TrimStart(); } else if (pad > indent + 3 || t.StartsWith('-')) continue;
            if (now != null && Regex.Match(t, @"^(\w+):\s*(.*)$") is { Success: true } m) now.TryAdd(m.Groups[1].Value, m.Groups[2].Value.Trim().Trim('"', '\''));
        }
        Done(); return l.MaxBy(p => p.Version);
        static string? Dots(string? v) => v is null ? null : v.Contains('.') ? v : v + ".0";
    }

    /// <summary>The newest version of an extension that's installed, by the name of its folder.</summary>
    public static async Task<(string Id, Package P)?> For(string folder) => (await All()).FirstOrDefault(x => Folder(x.Id).Equals(folder, StringComparison.OrdinalIgnoreCase)) is { } i && Newest(await Net.Http.GetStringAsync(i.Installer)) is { } p ? (i.Id, p) : null;
    static string Folder(string id) => Regex.Replace(id, @"[^\w.-]", "_");
    public static async Task<string> Install(string id)
    {
        var i = (await All()).FirstOrDefault(x => x.Id == id) ?? throw new IOException("That extension isn't on Playnite's list."); var p = Newest(await Net.Http.GetStringAsync(i.Installer)) ?? throw new IOException("There's no version of it that Universal can run.");
        var tmp = Path.Combine(Paths.Cache, "install", Guid.NewGuid().ToString("n")[..10]); var to = Path.Combine(tmp, "files"); Directory.CreateDirectory(to);
        try
        {
            var f = Path.Combine(tmp, "extension.zip"); await using (var w = File.Create(f)) await (await Net.Http.GetStreamAsync(p.Url)).CopyToAsync(w); await Task.Run(() => StoreService.Extract(f, to, default));
            var at = Directory.EnumerateFiles(to, "extension.yaml", SearchOption.AllDirectories).MinBy(x => x.Length) ?? throw new IOException("The download has no extension inside."); var name = Folder(id); var dest = Path.Combine(PlayniteHost.Own, name); Directory.CreateDirectory(PlayniteHost.Own);
            Fit.Replace(Path.GetDirectoryName(at)!, dest, "playnite." + name); Log.Info($"installed extension {id} {p.Version}"); return PlayniteHost.Prefix + name;
        }
        finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
    }
}
