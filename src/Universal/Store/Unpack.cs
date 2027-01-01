using System.IO;
using System.Text.RegularExpressions;
using SharpCompress.Archives;
using SharpCompress.Readers;
using Universal.Core;

namespace Universal.Store;

/// <summary>The archive is locked. The player has to give its password.</summary>
internal sealed class LockedException(string message) : IOException(message);

/// <summary>Unpacks archives a player downloaded: ZIP, 7z and RAR, in one part or several, with or without a password.</summary>
internal static class Unpack
{
    static readonly Regex Part = new(@"\.part0*(\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.Compiled), Numbered = new(@"\.(7z|zip|rar)\.(\d{3})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>An archive, or the first part of one. The other parts come along with the first.</summary>
    public static bool First(string path) => Part.Match(path) is { Success: true } p ? p.Groups[1].Value == "1" : Numbered.Match(path) is { Success: true } n ? int.Parse(n.Groups[2].Value) == 1 : Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar";
    /// <summary>Any part of an archive.</summary>
    public static bool Is(string path) => First(path) || Part.IsMatch(path) || Numbered.IsMatch(path) || Regex.IsMatch(path, @"\.[rsz]\d\d$", RegexOptions.IgnoreCase);
    public static string Stem(string path) { var n = Path.GetFileName(path); n = Part.Replace(Numbered.Replace(n, ""), ""); return First(path) && n == Path.GetFileName(path) ? Path.GetFileNameWithoutExtension(n) : n; }
    /// <summary>A name Windows can use.</summary>
    internal static string Safe(string n) { n = string.Concat(n.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).TrimEnd('.', ' '); return n.Length == 0 || Regex.IsMatch(n, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase) ? "_" + n : n; }
    /// <summary>Every file that belongs to this archive.</summary>
    public static List<string> Parts(string first)
    {
        var dir = Path.GetDirectoryName(first)!; var stem = Regex.Escape(Stem(first)); var name = Path.GetFileName(first);
        var like = Part.IsMatch(name) ? $@"^{stem}\.part\d+\.rar$" : Numbered.Match(name) is { Success: true } n ? $@"^{stem}\.{n.Groups[1].Value}\.\d{{3}}$" : name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) ? $@"^{stem}\.(rar|[rs]\d\d)$" : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? $@"^{stem}\.(zip|z\d\d)$" : $"^{Regex.Escape(name)}$";
        return [.. Directory.GetFiles(dir).Where(f => Regex.IsMatch(Path.GetFileName(f), like, RegexOptions.IgnoreCase)).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Unpacks next to the archive, in a folder of its own unless there's only one thing in it. Nothing that's already there is written over.</summary>
    /// <returns>What came out, as one file or folder.</returns>
    public static string Run(string first, string? password, CancellationToken ct, Action<long, long>? told = null, int depth = 0)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(first))!; var tmp = Free(Path.Combine(dir, "." + Stem(first) + ".unpacking"));
        try
        {
            Directory.CreateDirectory(tmp); Into(first, tmp, password, ct, told);
            // An archive that only holds another one is unpacked as well. Archives among other files are left, games have those too.
            var all = Directory.GetFiles(tmp, "*", SearchOption.AllDirectories); if (all.Length == 0) throw new IOException("There's nothing in that archive.");
            if (depth < 3 && all.Any(First) && all.All(f => Is(f) || Path.GetExtension(f).ToLowerInvariant() is ".txt" or ".nfo" or ".sfv" or ".md5" or ".sha1" or ".diz" or ".url"))
                foreach (var a in all.Where(First)) { var parts = Parts(a); Run(a, password, ct, told, depth + 1); foreach (var p in parts) File.Delete(p); }
            var top = Directory.GetFileSystemEntries(tmp); var from = top.Length == 1 ? top[0] : tmp; var to = Free(Path.Combine(dir, top.Length == 1 ? Path.GetFileName(top[0]) : Stem(first)));
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to); foreach (var f in File.Exists(to) ? [to] : Directory.GetFiles(to, "*", SearchOption.AllDirectories)) Mark(f); return to;
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("unpacking: " + e.Message); } }
    }
    internal static string Free(string p) { if (!File.Exists(p) && !Directory.Exists(p)) return p; var ext = Directory.Exists(p) ? "" : Path.GetExtension(p); var stem = p[..^ext.Length]; for (var i = 2; ; i++) if ($"{stem} ({i}){ext}" is var x && !File.Exists(x) && !Directory.Exists(x)) return x; }

    static void Into(string first, string dest, string? password, CancellationToken ct, Action<long, long>? told)
    {
        try
        {
            using var a = ArchiveFactory.Open(first, new ReaderOptions { Password = password }); var files = a.Entries.Where(e => !e.IsDirectory && e.Key != null).ToList(); var total = files.Sum(e => Math.Max(0, e.Size));
            if (password is null && files.Any(e => e.IsEncrypted)) throw new LockedException("This archive needs a password.");
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dest))!) is var d && d.AvailableFreeSpace < total + (200 << 20)) throw new IOException($"Not enough free space on {d.Name} to unpack this.");
            if (password is null && first.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) && StoreService.WindowsTar(first, dest, ct)) return;
            var root = Path.GetFullPath(dest) + "\\"; var zip = a.Type == SharpCompress.Common.ArchiveType.Zip; var buf = new byte[1 << 17]; long done = 0, last = 0;
            void Write(SharpCompress.Common.IEntry e, Func<Stream> open)
            {
                if (e.IsDirectory || e.Key is null) return; var p = Path.GetFullPath(Path.Combine(dest, string.Join('\\', e.Key.Split('/', '\\').Where(x => x.Length > 0).Select(x => x is "." or ".." ? throw new IOException("The archive tries to write outside its folder, so it was rejected.") : Safe(x)))));
                if (!p.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("The archive tries to write outside its folder, so it was rejected."); Directory.CreateDirectory(Path.GetDirectoryName(p)!); long size = 0; var crc = 0xFFFFFFFFu;
                using (var o = File.Create(p)) using (var i = open()) for (int n; (n = i.Read(buf)) > 0;) { ct.ThrowIfCancellationRequested(); o.Write(buf, 0, n); size += n; done += n; if (zip) crc = Util.CrcMore(crc, buf.AsSpan(0, n)); if (Environment.TickCount64 - last > 200) { last = Environment.TickCount64; told?.Invoke(done, total); } }
                // The newer way of locking a ZIP leaves the checksum out, because it has one of its own.
                if (e.Size > 0 && size != e.Size || zip && e.Crc != 0 && ~crc != (uint)e.Crc) throw new InvalidDataException($"The archive is damaged: {Path.GetFileName(p)} doesn't match its checksum.");
            }
            if (a.Type == SharpCompress.Common.ArchiveType.SevenZip || a.IsSolid) { using var rd = a.ExtractAllEntries(); while (rd.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); Write(rd.Entry, rd.OpenEntryStream); } }
            else foreach (var e in files) { ct.ThrowIfCancellationRequested(); Write(e, e.OpenEntryStream); }
        }
        catch (Exception e) when (e is not (OperationCanceledException or LockedException or UnauthorizedAccessException) && (e is not IOException || e is InvalidDataException or EndOfStreamException))
        {
            Log.Warn($"unpacking {Path.GetExtension(first)}: {e.GetType().Name} {e.Message}"); var locked = e is SharpCompress.Common.CryptographicException || e.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase);
            if (password != null) throw new LockedException("That password doesn't open this archive."); if (locked) throw new LockedException("This archive needs a password.");
            throw new IOException(e is InvalidDataException && e.Message.StartsWith("The archive is damaged") ? e.Message : "That archive couldn't be unpacked. It may be damaged, or a part of it may be missing.", e);
        }
    }

    /// <summary>Notes that a program came from the internet, as a browser does, so Windows checks it when it's opened.</summary>
    public static void Mark(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".exe" or ".msi" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js" or ".lnk" or ".scr" or ".com" or ".reg" or ".msix" or ".appx")) return;
        try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { } // drives without that
    }

    internal sealed record Setup(string Path, string Name, long Size);
    /// <summary>Programs in a download that could be its setup, likeliest first. Ones that come along for Windows itself are left out.</summary>
    public static List<Setup> Setups(string at)
    {
        if (File.Exists(at)) return Path.GetExtension(at).ToLowerInvariant() is ".exe" or ".msi" ? [new(at, Path.GetFileName(at), new FileInfo(at).Length)] : []; if (!Directory.Exists(at)) return [];
        static int Rank(string n) => Regex.IsMatch(n, @"^(setup|install)", RegexOptions.IgnoreCase) ? 0 : Regex.IsMatch(n, "setup|install", RegexOptions.IgnoreCase) ? 1 : n.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
        return [.. Directory.EnumerateFiles(at, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".msi" && !Regex.IsMatch(f[at.Length..], @"redist|directx|dotnet|\bunins|crash", RegexOptions.IgnoreCase))
            .Select(f => new Setup(f, Path.GetRelativePath(at, f), new FileInfo(f).Length)).OrderBy(s => Rank(Path.GetFileName(s.Path))).ThenBy(s => s.Name.Count(c => c == '\\')).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).Take(40)];
    }
}
