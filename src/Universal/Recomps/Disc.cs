using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Universal.Recomps;

/// <summary>Reads files out of a disc image without unpacking all of it: ISO 9660 (PlayStation, PS2, PSP) and XDVDFS (Xbox, Xbox 360).</summary>
internal sealed class Disc : IDisposable
{
    public sealed record Node(string Path, long Sector, long Size, bool Dir);
    readonly FileStream f; readonly int sector = 2048, offset; readonly long start; readonly bool xbox; readonly Node root;
    public bool Xbox => xbox;

    Disc(FileStream s, bool x, long at, int size, int off, Node r) { f = s; xbox = x; start = at; sector = size; offset = off; root = r; }
    public static Disc? Open(string path)
    {
        FileStream? s = null;
        try
        {
            s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            foreach (var at in new long[] { 0, 0xFD90000, 0x2080000, 0x18300000 })
            {
                var d = At(s, at + 0x10000, 28); if (d.Length < 28 || Encoding.ASCII.GetString(d, 0, 20) != "MICROSOFT*XBOX*MEDIA") continue;
                return new Disc(s, true, at, 2048, 0, new("", BitConverter.ToUInt32(d, 20), BitConverter.ToUInt32(d, 24), true));
            }
            foreach (var (size, off) in new[] { (2048, 0), (2352, 24), (2352, 16) })
            {
                var d = At(s, 16L * size + off, 2048); if (d.Length < 200 || Encoding.ASCII.GetString(d, 1, 5) != "CD001") continue;
                return new Disc(s, false, 0, size, off, new("", BitConverter.ToUInt32(d, 158), BitConverter.ToUInt32(d, 166), true));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        s?.Dispose(); return null;
    }
    static byte[] At(Stream s, long at, int n) { if (at < 0 || at >= s.Length) return []; s.Position = at; var b = new byte[Math.Min(n, s.Length - at)]; s.ReadExactly(b); return b; }

    public byte[] Read(Node n, int max = int.MaxValue) { using var m = new MemoryStream(); Copy(n, m, max); return m.ToArray(); }
    void Copy(Node n, Stream to, long max, CancellationToken ct = default)
    {
        var left = Math.Min(n.Size, max); var at = n.Sector;
        if (sector == 2048) { f.Position = start + at * 2048; var buf = new byte[1 << 20]; while (left > 0) { ct.ThrowIfCancellationRequested(); var r = f.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (r <= 0) throw new IOException("The disc image ends too early. It may be damaged."); to.Write(buf, 0, r); left -= r; } return; }
        var b = new byte[2048];
        while (left > 0) { ct.ThrowIfCancellationRequested(); f.Position = start + at++ * sector + offset; var want = (int)Math.Min(2048, left); f.ReadExactly(b, 0, want); to.Write(b, 0, want); left -= want; }
    }

    public List<Node> List(Node? dir = null)
    {
        dir ??= root; var l = new List<Node>(); if (dir.Size is <= 0 or > 64 << 20) return l; var d = Read(dir);
        if (xbox)
        {
            var seen = new HashSet<int>(); var todo = new Stack<int>(); todo.Push(0);
            while (todo.TryPop(out var i))
            {
                if (i + 14 > d.Length || !seen.Add(i)) continue; int left = BitConverter.ToUInt16(d, i), right = BitConverter.ToUInt16(d, i + 2); if (left == 0xFFFF) continue;
                var n = d[i + 13]; if (i + 14 + n > d.Length) continue; var name = Encoding.Latin1.GetString(d, i + 14, n);
                if (Safe(name)) l.Add(new(Join(dir, name), BitConverter.ToUInt32(d, i + 4), BitConverter.ToUInt32(d, i + 8), (d[i + 12] & 0x10) != 0));
                if (left != 0) todo.Push(left * 4); if (right != 0) todo.Push(right * 4);
            }
            return l;
        }
        for (var i = 0; i < d.Length;)
        {
            var len = d[i]; if (len == 0) { i = (i / 2048 + 1) * 2048; continue; }
            if (len < 34 || i + len > d.Length) break; var n = d[i + 32]; if (33 + n > len) break;
            if (n > 1 || d[i + 33] > 1) { var name = Regex.Replace(Encoding.ASCII.GetString(d, i + 33, n), @"\.?;\d+$", ""); if (Safe(name)) l.Add(new(Join(dir, name), BitConverter.ToUInt32(d, i + 2), BitConverter.ToUInt32(d, i + 10), (d[i + 25] & 2) != 0)); }
            i += len;
        }
        return l;
    }
    static string Join(Node d, string n) => d.Path.Length == 0 ? n : d.Path + "\\" + n;
    static bool Safe(string n) => n.Length > 0 && n is not ("." or "..") && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public Node? Find(string path)
    {
        Node? at = null; foreach (var part in path.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries)) { at = List(at).FirstOrDefault(n => Path.GetFileName(n.Path).Equals(part, StringComparison.OrdinalIgnoreCase)); if (at is null) return null; }
        return at;
    }
    /// <summary>Unpacks everything into a folder.</summary>
    public void Extract(string to, Action<double> progress, CancellationToken ct)
    {
        var all = new List<Node>(); var todo = new Queue<Node>([root]); var seen = new HashSet<long>();
        while (todo.TryDequeue(out var d)) { if (d.Size > 0 && !seen.Add(d.Sector)) continue; foreach (var n in List(d)) if (n.Dir) todo.Enqueue(n); else all.Add(n); if (all.Count > 500_000) throw new IOException("That disc image doesn't look right."); }
        var total = Math.Max(1, all.Sum(n => n.Size)); long done = 0;
        foreach (var n in all) { var p = Path.Combine(to, n.Path); Directory.CreateDirectory(Path.GetDirectoryName(p)!); using (var o = File.Create(p)) Copy(n, o, long.MaxValue, ct); done += n.Size; progress(done / (double)total); }
    }
    public void Dispose() => f.Dispose();

    /// <summary>A .cue, .gdi or .m3u stands for other files. This is the one with the game's data on it.</summary>
    public static string DataTrack(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant(); if (ext is not (".cue" or ".gdi" or ".m3u") || new FileInfo(path).Length > 65536) return path;
            var dir = Path.GetDirectoryName(path)!; string? file = null;
            string? Beside(string n) => Path.Combine(dir, Path.GetFileName(n.Trim().Trim('"'))) is var p && File.Exists(p) ? p : null;
            foreach (var line in File.ReadLines(path).Select(l => l.Trim()))
            {
                if (ext == ".m3u") { if (line.Length > 0 && line[0] != '#' && Beside(line) is { } first) return DataTrack(first); continue; }
                if (ext == ".gdi") { var g = Regex.Match(line, "^\\d+\\s+(\\d+)\\s+4\\s+\\d+\\s+(\"[^\"]+\"|\\S+)"); if (g.Success && long.Parse(g.Groups[1].Value) >= 45000) return Beside(g.Groups[2].Value) ?? path; continue; }
                var m = Regex.Match(line, "^FILE\\s+(\"[^\"]+\"|\\S+)", RegexOptions.IgnoreCase); if (m.Success) { file = m.Groups[1].Value; continue; }
                if (file != null && Regex.IsMatch(line, @"^TRACK\s+\d+\s+MODE", RegexOptions.IgnoreCase)) return Beside(file) ?? path;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return path;
    }
}
