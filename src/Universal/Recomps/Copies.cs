using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Universal.Core;

namespace Universal.Recomps;

/// <summary>Tells which game a copy is from the copy itself. Only headers are read, nothing is decrypted.</summary>
internal static class Copies
{
    public sealed record Id(string Text, int Disc = 0);
    static byte[] Head(string path, long at, int n) { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096); if (at >= f.Length) return []; f.Position = at; var b = new byte[Math.Min(n, f.Length - at)]; f.ReadExactly(b); return b; }
    static uint BE(byte[] b, int at) => b.Length < at + 4 ? 0 : (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    static string Txt(byte[] b, int at, int n) => b.Length < at + n ? "" : Encoding.ASCII.GetString(b, at, n).TrimEnd('\0', ' ');
    static bool Word(string s) => s.Length >= 4 && s.All(char.IsAsciiLetterOrDigit);
    internal static string Clean(string id) => Regex.Replace(id, "[^A-Za-z0-9]", "").ToUpperInvariant();

    public static Id? Read(string path)
    {
        try { return Directory.Exists(path) ? Folder(path) : File.Exists(path) ? Image(Disc.DataTrack(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or OverflowException) { return null; }
    }
    static Id? Folder(string d)
    {
        string? F(params string[] p) => p.Select(x => Path.Combine(d, x)).FirstOrDefault(File.Exists);
        if (F("default.xex") is { } xex) return Xex(Head(xex, 0, 1 << 20));
        if (F(@"PS3_GAME\PARAM.SFO", "PARAM.SFO", @"sce_sys\param.sfo") is { } sfo) return Sfo(File.ReadAllBytes(sfo), "TITLE_ID") is { } t ? new(t) : null;
        if (F(@"sce_sys\param.json") is { } js) return Regex.Match(File.ReadAllText(js), "\"titleId\"\\s*:\\s*\"(\\w+)\"") is { Success: true } m ? new(m.Groups[1].Value) : null;
        return null;
    }
    static Id? Image(string p)
    {
        var h = Head(p, 0, 0x400); if (h.Length < 0x40) return null;
        if (Cartridge(h) is { } n64) return new(Txt(n64, 0x3B, 4));
        if (BE(h, 0x1C) == 0xC2339F3D || BE(h, 0x18) == 0x5D1C9EA3) return GameCube(h, 0);
        if (Txt(h, 0, 3) is "RVZ" or "WIA") return GameCube(h, 0x58);
        if (Txt(h, 0, 4) == "WBFS") return GameCube(Head(p, 1L << h[8], 0x20), 0);
        if (Txt(h, 0, 4) == "CISO") return GameCube(Head(p, 0x8000, 0x20), 0);
        if (Txt(h, 0, 4) is "CON" or "CON " or "LIVE" or "PIRS") { var s = Head(p, 0x360, 4); return s.Length == 4 ? new(Convert.ToHexString(s)) : null; }
        if (Txt(h, 0x100, 4) is "NCSD" or "NCCH") return new(BitConverter.ToUInt64(h, Txt(h, 0x100, 4) == "NCSD" ? 0x108 : 0x118).ToString("X16"));
        var ext = Path.GetExtension(p).ToLowerInvariant();
        if (ext == ".cia") return Cia(p, h);
        if (ext == ".gba") return Word(Txt(h, 0xAC, 4)) ? new(Txt(h, 0xAC, 4)) : null;
        if (ext == ".nds") return Word(Txt(h, 0x0C, 4)) ? new(Txt(h, 0x0C, 4)) : null;
        using var disc = Disc.Open(p); if (disc is null) return null;
        if (disc.Xbox) return disc.Find("default.xex") is { } x ? Xex(disc.Read(x, 1 << 20)) : null;
        if (disc.Find("SYSTEM.CNF") is { } cnf && Regex.Match(Encoding.ASCII.GetString(disc.Read(cnf, 4096)), @"BOOT2?\s*=\s*cdrom0?:\\*(?:[^\\;\r\n]*\\)*([^\\;\r\n]+)", RegexOptions.IgnoreCase) is { Success: true } boot) return new(Clean(boot.Groups[1].Value));
        if (disc.Find(@"PS3_GAME\PARAM.SFO") is { } ps3 && Sfo(disc.Read(ps3, 1 << 20), "TITLE_ID") is { } t) return new(t);
        if (disc.Find(@"PSP_GAME\PARAM.SFO") is { } psp && Sfo(disc.Read(psp, 1 << 20), "DISC_ID") is { } u) return new(u);
        return null;
    }
    static Id? GameCube(byte[] h, int at) => Word(Txt(h, at, 6)) ? new(Txt(h, at, 6), h[at + 6] + 1) : null;
    /// <summary>An N64 header in its natural order, whichever way the dump was byte-swapped.</summary>
    internal static byte[]? Cartridge(byte[] h)
    {
        var b = h.Take(0x40).ToArray(); if (b.Length < 0x40) return null;
        switch (BE(b, 0)) { case 0x80371240: return b; case 0x37804012: for (var i = 0; i < 0x40; i += 2) (b[i], b[i + 1]) = (b[i + 1], b[i]); return b; case 0x40123780: for (var i = 0; i < 0x40; i += 4) Array.Reverse(b, i, 4); return b; default: return null; }
    }
    static Id? Xex(byte[] b)
    {
        if (Txt(b, 0, 4) != "XEX2") return null; var n = Math.Min(BE(b, 0x14), 256);
        for (var i = 0; i < n; i++) if (BE(b, 0x18 + i * 8) == 0x00040006 && (int)BE(b, 0x1C + i * 8) is var at && at > 0 && at + 0x14 <= b.Length) return new(BE(b, at + 0x0C).ToString("X8"), b[at + 0x13] > 1 ? b[at + 0x12] : 0);
        return null;
    }
    static Id? Cia(string p, byte[] h)
    {
        long Up(long v) => (v + 63) & ~63L; var at = Up(BitConverter.ToUInt32(h, 0)) + Up(BitConverter.ToUInt32(h, 8)) + Up(BitConverter.ToUInt32(h, 12)); var t = Head(p, at, 0x400);
        var sig = BE(t, 0) switch { 0x10000 or 0x10003 => 0x240, 0x10001 or 0x10004 => 0x140, 0x10002 or 0x10005 => 0x80, _ => 0 }; return sig > 0 && t.Length >= sig + 0x54 ? new(Convert.ToHexString(t, sig + 0x4C, 8)) : null;
    }
    static string? Sfo(byte[] b, string key)
    {
        if (b.Length < 20 || b[1] != 'P') return null; int keys = BitConverter.ToInt32(b, 8), data = BitConverter.ToInt32(b, 12), n = Math.Min(BitConverter.ToInt32(b, 16), 512);
        for (var i = 0; i < n; i++)
        {
            var e = 20 + i * 16; if (e + 16 > b.Length) return null; var k = keys + BitConverter.ToUInt16(b, e); if (k < 0 || k + key.Length >= b.Length || Txt(b, k, key.Length) != key || b[k + key.Length] != 0) continue;
            int len = BitConverter.ToInt32(b, e + 4), at = data + BitConverter.ToInt32(b, e + 12); return at >= 0 && len > 0 && at + len <= b.Length ? Txt(b, at, len) : null;
        }
        return null;
    }
    /// <summary>A shorter listed id stands for everything that starts with it: "GZL" is every region of GZLE01.</summary>
    public static bool Fits(string id, IEnumerable<string> listed) { var a = Clean(id); return listed.Select(Clean).Any(l => l.Length > 0 && a.StartsWith(l)); }

    /// <summary>CRC32 of a whole file, for comparing with known good dumps.</summary>
    public static uint Crc(string path, Action<double>? progress, CancellationToken ct)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan); var buf = new byte[1 << 20]; var crc = 0xFFFFFFFFu; long done = 0;
        for (int n; (n = f.Read(buf)) > 0;) { ct.ThrowIfCancellationRequested(); crc = Util.CrcMore(crc, buf.AsSpan(0, n)); done += n; progress?.Invoke(done / (double)f.Length); }
        return ~crc;
    }

    /// <summary>Is this the file or folder an input asks for? Returns why not, in words a player can use, or null when it fits.</summary>
    /// <summary>The revision and region in a file's name, when it says. No-Intro, Redump, GoodTools and scene names all differ.</summary>
    internal static (int? Rev, string? Region) Tags(string name)
    {
        int? rev = System.Text.RegularExpressions.Regex.Match(name, @"\((?:Rev ?(?<n>\d+|[A-H])|v?1\.0?(?<v>\d))\)|\(V1\.(?<v>\d)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? m.Groups["v"].Success ? int.Parse(m.Groups["v"].Value) : int.TryParse(m.Groups["n"].Value, out var n) ? n : char.ToUpperInvariant(m.Groups["n"].Value[0]) - 'A' + 1 : null;
        bool R(string p) => System.Text.RegularExpressions.Regex.IsMatch(name, @"\((?:[^)]*, ?)?(?:" + p + @")(?:,[^)]*)?\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var regions = new[] { ("us", "USA|U|US|NTSC-U|North America"), ("eu", "Europe|E|EU|PAL"), ("jp", "Japan|J|JP|NTSC-J") }.Where(x => R(x.Item2)).Select(x => x.Item1).ToList();
        return (rev, regions.Count == 1 && !R("World") ? regions[0] : null);
    }
    /// <summary>Some projects name a copy by its region alone, as in "USA" or "Japan/USA v1.0". Those say nothing about the revision unless they spell it out.</summary>
    static readonly System.Text.RegularExpressions.Regex Bare = new(@"^(?:(?:USA|US|Europe|Japan|World|North America)\b[,/ ]*)+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    /// <summary>The file's own name says it's another version or region than the ones the project knows. A name that says nothing passes.</summary>
    internal static bool Other(SetupInput input, string path)
    {
        if (input.Dumps.Count == 0) return false; var (rev, region) = Tags(Path.GetFileName(path));
        return !input.Dumps.Any(d => { var bare = Bare.Match(d.Name); var (r, g) = Tags(bare.Success ? "(" + bare.Value.Trim(' ', ',', '/').Replace("/", ", ") + ")" + d.Name[bare.Length..] : d.Name); return (rev is null || rev == (r ?? (bare.Success ? rev : 0))) && (region is null || g is null || region == g); });
    }
    /// <summary>The titles an input is after. A pack can ask for several games, and then the known copies say which one this is.</summary>
    internal static List<string> Titled(SetupInput input, string game)
    {
        static HashSet<string> Words(string s) => [.. System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), @"\w{3,}").Select(m => m.Value).Where(w => w is not ("the" or "and" or "usa" or "rom"))];
        var mine = Words(game); var named = input.Dumps.Select(d => Library.Titles.Clean(d.Name.IndexOf(" (") is > 0 and var cut ? d.Name[..cut] : d.Name)).Where(n => Words(n).Overlaps(mine)).Distinct().ToList();
        return named.Count > 0 ? named : [game];
    }
    static string Plain(string title) => Library.Titles.Key(System.Text.RegularExpressions.Regex.Replace(title, @"\bVersion\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    /// <summary>The same game, not just one that starts with the same words.</summary>
    internal static bool Same(SetupInput input, string game, string have) => Titled(input, game).Any(t => Plain(t) == Plain(have));
    public static string? Problem(SetupInput input, string path)
    {
        var dir = Directory.Exists(path); if (!dir && !File.Exists(path)) return "That isn't there any more.";
        if (!input.Takes(path, dir)) { var ext = input.Formats.SelectMany(f => f.Ext).Distinct().Select(x => "." + x).ToList(); return dir ? "This needs a file, not a folder." : ext.Count > 0 ? $"This needs a {string.Join(", ", ext)} file." : "This needs a folder."; }
        var c = input.Check; var data = dir ? path : Disc.DataTrack(path);
        if (c.File is { } want && dir && !File.Exists(Path.Combine(path, want))) return $"There's no {want} in that folder.";
        if (!dir && (c.Xdvdfs ?? c.Iso) is { } inside && Path.GetExtension(data).ToLowerInvariant() is ".iso" or ".bin" or ".img")
        { var look = c.Xdvdfs ?? c.Iso!; using var d = Disc.Open(data); if (d is null || d.Xbox != (c.Xdvdfs != null)) return "That isn't a disc image this game can read."; if (d.Find(look) is null) return "That's a disc image, but not of this game."; }
        var id = c.Ids.Count > 0 || c.N64 != null || input.DiscNo > 0 ? Read(path) : null;
        if (id != null && c.Ids.Count > 0 && !Fits(id.Text, c.Ids)) return $"That's a different game or region. It says {id.Text}, and this needs {string.Join(" or ", c.Ids.Take(3))}.";
        if (id is { Disc: > 0 } && input.DiscNo > 0 && id.Disc != input.DiscNo) return $"That's disc {id.Disc}. This needs disc {input.DiscNo}.";
        if (!dir && c.N64 is { } n && Cartridge(Head(path, 0, 0x40)) is { } cart && Txt(cart, 0x3C, 2) != n) return "That's a different game.";
        if (dir && input.Contains.FirstOrDefault(x => !File.Exists(Path.Combine(path, x)) && !Directory.Exists(Path.Combine(path, x))) is { } missing) return $"There's no {missing} in that folder.";
        if (!dir && input.Role == "update" && input.Name is { } name && input.Sha256 is null && !Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase)) return $"This needs the file called {name}.";
        if (!dir && input.Role == "update" && input.Sha256 is { } sha) { using var f = File.OpenRead(path); if (!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f)).Equals(sha, StringComparison.OrdinalIgnoreCase)) return "That isn't the version of the update this needs."; }
        return null;
    }
}
