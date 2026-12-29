using System.IO;
using System.Text;

namespace Universal.Library;

/// <summary>Cheap looks inside files: just enough bytes to tell what something is.</summary>
internal static class Probe
{
    static byte[] Read(Stream s, long at, int n)
    {
        if (at < 0 || at >= s.Length) return [];
        s.Position = at; var b = new byte[Math.Min(n, s.Length - at)];
        s.ReadExactly(b); return b;
    }
    static bool Has(byte[] b, string ascii) => b.AsSpan().IndexOf(Encoding.ASCII.GetBytes(ascii)) >= 0;
    static uint BE(byte[] b, int at) => b.Length < at + 4 ? 0 : (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);

    /// <summary>Works out which console a disc image belongs to from its header. Null if it isn't a console disc.</summary>
    public static string? DiscSystem(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            var head = Read(f, 0, 0x200);
            if (BE(head, 0x1C) == 0xC2339F3D) return "nintendo_gamecube";
            if (BE(head, 0x18) == 0x5D1C9EA3) return "nintendo_wii";
            if (Has(head, "WBFS")) return "nintendo_wii";
            if (Has(head, "RVZ\u0001") || Has(head, "WIA\u0001"))
            {
                var h2 = Read(f, 0x48, 0x10); return BE(h2, 0) == 1 ? "nintendo_gamecube" : "nintendo_wii";
            }
            if (Has(head, "SEGA SEGASATURN")) return "sega_saturn";
            if (Has(head, "SEGADISCSYSTEM") || Has(head, "SEGA MEGA DRIVE")) return "sega_cd";
            if (Has(head, "SEGA SEGAKATANA")) return "sega_dreamcast";
            if (head.Length > 0x30 && head[0] == 1 && head[1] == 0x5A && head[5] == 0x5A) return "3do";
            foreach (var at in new long[] { 0x10000, 0xFD90000 + 0x10000, 0x2080000 + 0x10000, 0x18300000 + 0x10000 })
                if (Has(Read(f, at, 20), "MICROSOFT*XBOX*MEDIA")) return at is 0x10000 or 0x18310000 ? "xbox" : "xbox360";
            // ISO9660, either as plain 2048-byte sectors or raw 2352-byte ones.
            foreach (var (size, off) in new[] { (2048, 0), (2352, 24), (2352, 16) })
            {
                var pvd = Read(f, 16L * size + off, 2048);
                if (pvd.Length < 200 || !Has(pvd[..8], "CD001")) continue;
                var sysId = Encoding.ASCII.GetString(pvd, 8, 32).Trim();
                if (sysId.StartsWith("PSP GAME")) return "sony_psp";
                var rootSector = BitConverter.ToUInt32(pvd, 156 + 2);
                var root = Read(f, rootSector * (long)size + off, 2048 * 2);
                if (Has(root, "PS3_GAME") || Has(root, "PS3_DISC")) return "sony_playstation3";
                if (Has(root, "SYSTEM.CNF"))
                {
                    var i = root.AsSpan().IndexOf("SYSTEM.CNF"u8);
                    var sector = i >= 33 ? BitConverter.ToUInt32(root, i - 31) : 0;
                    var cnf = Read(f, sector * (long)size + off, 256);
                    return Has(cnf, "BOOT2") ? "sony_playstation2" : "sony_playstation";
                }
                if (sysId.StartsWith("PLAYSTATION")) return "sony_playstation";
                return null;
            }
        }
        catch { }
        return null;
    }

    /// <summary>Sanity check for extensions that are also used by ordinary files.</summary>
    public static bool LooksLikeRom(string path, string ext, long size)
    {
        try
        {
            switch (ext)
            {
                case "nes": return Magic(path, 0, "NES\u001a");
                case "n64" or "z64" or "v64": return size >= 0x100000 && Bytes(path, 0, 4) is [0x80, 0x37, ..] or [0x37, 0x80, ..] or [0x40, 0x12, ..];
                case "gba": return Bytes(path, 0xB2, 1) is [0x96];
                case "gb" or "gbc": return Bytes(path, 0x104, 4) is [0xCE, 0xED, 0x66, 0x66];
                case "nds": return Bytes(path, 0xC0, 4) is [0x24, 0xFF, 0xAE, 0x51] || size > 0x100000;
                case "3ds" or "cci": return Magic(path, 0x100, "NCSD");
                case "cxi": return Magic(path, 0x100, "NCCH");
                case "cia": return Bytes(path, 0, 4) is [0x20, 0x20, 0, 0];
                case "3dsx": return Magic(path, 0, "3DSX");
                case "wud": return Magic(path, 0, "WUP-");
                case "wux": return Magic(path, 0, "WUX0");
                case "nsp" or "nsz": return Magic(path, 0, "PFS0");
                case "xci" or "xcz": return Magic(path, 0x100, "HEAD");
                case "wbfs": return Magic(path, 0, "WBFS");
                case "rvz": return Magic(path, 0, "RVZ");
                case "md" or "bin" or "gen" or "68k" or "smd": return size >= 0x8000 && (Magic(path, 0x100, "SEGA") || Magic(path, 0x101, "SEGA") || ext == "smd");
                case "sfc" or "smc": return size is >= 0x8000 and <= 0x1000000 && size % 0x400 is 0 or 0x200;
                default: return true;
            }
        }
        catch { return false; }
    }
    static bool Magic(string p, long at, string m) => Has(Bytes(p, at, m.Length), m);
    static byte[] Bytes(string p, long at, int n) { using var f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 512); return Read(f, at, n); }

    /// <summary>Reads TITLE / TITLE_ID / CATEGORY from a PlayStation PARAM.SFO.</summary>
    public static Dictionary<string, string> Sfo(string path)
    {
        var d = new Dictionary<string, string>();
        try
        {
            var b = File.ReadAllBytes(path);
            if (b.Length < 20 || b[1] != 'P' || b[2] != 'S' || b[3] != 'F') return d;
            int keys = BitConverter.ToInt32(b, 8), data = BitConverter.ToInt32(b, 12), n = Math.Min(BitConverter.ToInt32(b, 16), 256);
            for (var i = 0; i < n; i++)
            {
                var e = 20 + i * 16; int k = keys + BitConverter.ToUInt16(b, e), fmt = BitConverter.ToUInt16(b, e + 2), len = BitConverter.ToInt32(b, e + 4), at = data + BitConverter.ToInt32(b, e + 12);
                var end = Array.IndexOf(b, (byte)0, k); var key = Encoding.ASCII.GetString(b, k, end - k);
                if (fmt != 0x404) d[key] = Encoding.UTF8.GetString(b, at, len).TrimEnd('\0');
            }
        }
        catch { }
        return d;
    }

    /// <summary>2 = windowed program, 3 = console tool, 0 = not a runnable x86/x64/ARM64 exe.</summary>
    public static int ExeSubsystem(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024);
            var mz = Read(f, 0, 64); if (mz.Length < 64 || mz[0] != 'M' || mz[1] != 'Z') return 0;
            var pe = Read(f, BitConverter.ToInt32(mz, 60), 96); if (pe.Length < 96 || pe[0] != 'P' || pe[1] != 'E') return 0;
            if ((BitConverter.ToUInt16(pe, 22) & 0x2000) != 0) return 0;
            return BitConverter.ToUInt16(pe, 24 + 68);
        }
        catch { return 0; }
    }

    public static bool IsXboxPackage(string path) => Try(() => Encoding.ASCII.GetString(Bytes(path, 0, 4)) is "LIVE" or "PIRS" or "CON ");
    /// <summary>Title baked into an Xbox 360 content package (UTF-16BE at 0x411 / 0x1691).</summary>
    public static string? XboxPackageTitle(string path)
    {
        try { foreach (var at in new[] { 0x1691, 0x411 }) { var s = Encoding.BigEndianUnicode.GetString(Bytes(path, at, 128)).Split('\0')[0].Trim(); if (s.Length > 1) return s; } } catch { }
        return null;
    }
    static bool Try(Func<bool> f) { try { return f(); } catch { return false; } }
}
