using System.IO;
using Universal.Core;
using Universal.Library;

namespace Universal.Shell;

/// <summary>
/// The short video that plays before the interface opens: Universal's own, one from the player's folder, or a startup movie
/// Steam already has on this PC. Steam's are played from where Steam keeps them and never copied or changed.
/// </summary>
internal static class LaunchVideos
{
    internal sealed record Video(string Id, string Name, string Url, string From, bool Own = false);
    public static string Mine => Path.Combine(Paths.Data, "launch videos");
    static readonly string[] Kinds = [".webm", ".mp4"];
    static readonly (string File, string Name)[] Shipped = [("bigpicture_startup.webm", "Big Picture"), ("deck_startup.webm", "Steam Deck"), ("oled_startup.webm", "Steam Deck OLED"), ("startup_machine.webm", "Steam Machine"), ("steam_os_startup.webm", "SteamOS"), ("steam_os_family_startup.webm", "SteamOS, family")];
    /// <summary>Page addresses and the folders behind them.</summary>
    public static IEnumerable<(string Host, string Dir)> Hosts()
    {
        yield return ("video.universal", Mine); if (Stores.SteamDir is not { } s) yield break;
        yield return ("steam-bought.universal", Path.Combine(s, "config", "communityitemscache", "startupmovies")); yield return ("steam-shipped.universal", Path.Combine(s, "steamui", "movies")); yield return ("steam-added.universal", Path.Combine(s, "config", "uioverrides", "movies"));
    }
    static IEnumerable<string> In(string dir) { try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Where(f => Kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.OrdinalIgnoreCase).ToList() : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    public static List<Video> All()
    {
        var l = new List<Video> { new("default", "Universal", "https://app.universal/launch.webm", "Universal") };
        foreach (var (host, dir) in Hosts())
        {
            var n = 0; var kind = host.Split('.')[0];
            foreach (var f in In(dir))
            {
                var file = Path.GetFileName(f); var url = $"https://{host}/{Uri.EscapeDataString(file)}"; n++;
                if (kind == "video") l.Add(new("own:" + file, Path.GetFileNameWithoutExtension(file), url, "Yours", true));
                else if (kind == "steam-shipped") { if (Shipped.FirstOrDefault(x => x.File == file) is { Name: { } name }) l.Add(new("steam-shipped:" + file, name, url, "Steam")); }
                else l.Add(new(kind + ":" + file, $"Steam {n}", url, "Steam"));
            }
        }
        return l;
    }
    /// <summary>What to play this time. A video that's gone falls back to Universal's own rather than to nothing.</summary>
    public static Video? Next(Settings s)
    {
        if (s.LaunchVideo == "off") return null; var all = All(); if (s.LaunchVideo != "random") return all.FirstOrDefault(v => v.Id == s.LaunchVideo) ?? all[0];
        var pool = all.Where(v => !s.LaunchVideoSkip.Contains(v.Id)).ToList(); if (pool.Count == 0) return all[0]; var last = Path.Combine(Paths.Cache, "last-video.txt"); var was = File.Exists(last) ? File.ReadAllText(last) : ""; if (pool.Count > 1) pool.RemoveAll(v => v.Id == was);
        var pick = pool[Random.Shared.Next(pool.Count)]; try { File.WriteAllText(last, pick.Id); } catch (IOException) { } return pick;
    }
    public static string Add(string path)
    {
        if (!Kinds.Contains(Path.GetExtension(path).ToLowerInvariant())) throw new IOException("Launch videos are .webm or .mp4 files."); if (new FileInfo(path).Length > 300L << 20) throw new IOException("That video is too long. Launch videos are a few seconds.");
        Directory.CreateDirectory(Mine); var to = Path.Combine(Mine, Path.GetFileName(path)); if (!Util.Norm(path).Equals(Util.Norm(to), StringComparison.OrdinalIgnoreCase)) File.Copy(path, to, true); return "own:" + Path.GetFileName(to);
    }
    public static void Remove(string id) { var f = Path.Combine(Mine, Path.GetFileName(id["own:".Length..])); if (id.StartsWith("own:") && File.Exists(f)) Files.FileService.Recycle([f]); }
}
