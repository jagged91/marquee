using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.RegularExpressions;
using Universal.Core;
using Universal.Native;

namespace Universal.Shell;

/// <summary>Screenshots and clips, in the same folder Windows' own recorder uses, so both turn up in one place.</summary>
internal static class Captures
{
    internal sealed record Item(string File, string Game, DateTime At, bool Video, long Size);
    public static string Folder => Paths.Testing ? Path.Combine(Paths.Data, "captures") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");

    /// <summary>"Game 2026-12-28 21-04-05.png", which is close to how Game Bar names its own: "Game 12_28_2026 9_04_05 PM.mp4".</summary>
    internal static string GameOf(string file) => Regex.Replace(Path.GetFileNameWithoutExtension(file), @"\s+\d{1,4}[-_./]\d{1,2}[-_./]\d{1,4}\s+\d{1,2}[-_.]\d{2}([-_.]\d{2})?.*$", "").Trim();
    public static List<Item> All()
    {
        if (!Directory.Exists(Folder)) return [];
        return [.. new DirectoryInfo(Folder).EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".mp4" && f.Length > 0).OrderByDescending(f => f.LastWriteTime).Take(400).Select(f => new Item(f.Name, GameOf(f.Name), f.LastWriteTime, f.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase), f.Length))];
    }
    /// <summary>Only ever a file right inside the folder.</summary>
    public static string Find(string name) => Path.GetFileName(name) == name && Path.Combine(Folder, name) is var f && File.Exists(f) ? f : throw new IOException("That capture is gone.");

    /// <summary>What the player sees, at full size.</summary>
    public static string Take(string game, nint window)
    {
        var m = Win32.MonitorRect(window); using var b = new Bitmap(m.W, m.H, PixelFormat.Format24bppRgb); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(m.L, m.T, 0, 0, b.Size);
        Directory.CreateDirectory(Folder); var safe = string.Concat(game.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim(); if (safe.Length > 80) safe = safe[..80]; if (safe.Length == 0) safe = "Screenshot";
        var f = Path.Combine(Folder, $"{safe} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png"); b.Save(f, ImageFormat.Png); return f;
    }
    /// <summary>A small copy for the wall of captures.</summary>
    public static string? Small(string name)
    {
        var f = Find(name); var rel = $"captures/{Util.Hash(f + new FileInfo(f).LastWriteTimeUtc.Ticks)}.jpg"; var to = Path.Combine(Paths.Art, rel.Replace('/', '\\')); if (File.Exists(to)) return rel;
        try { using var i = Image.FromFile(f); using var s = new Bitmap(i, new Size(640, Math.Max(1, 640 * i.Height / i.Width))); Directory.CreateDirectory(Path.GetDirectoryName(to)!); s.Save(to, ImageFormat.Jpeg); return rel; } catch (Exception e) when (e is OutOfMemoryException or IOException or System.Runtime.InteropServices.ExternalException) { return null; }
    }
}
