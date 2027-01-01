using System.IO;
using System.IO.Compression;
using System.Text;
using Universal.Core;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public sealed class UnpackTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("universal-unpack").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    string At(string n) => Path.Combine(dir, n);
    static readonly byte[] Data = [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 7 + i / 251))];
    static uint Crc(ReadOnlySpan<byte> b) => ~Util.CrcMore(0xFFFFFFFF, b);

    static byte[] Zip(params (string Name, byte[] Data)[] files) { var m = new MemoryStream(); using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (var (n, d) in files) using (var s = z.CreateEntry(n).Open()) s.Write(d); return m.ToArray(); }

    /// <summary>One part of a RAR with a stored file, or a piece of one, written from the format's description.</summary>
    static byte[] Rar(string name, byte[] piece, bool before, bool after, int whole, uint crc)
    {
        var m = new MemoryStream(); m.Write([0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00]);
        void Block(byte type, int flags, byte[] rest) { var h = new MemoryStream(); var w = new BinaryWriter(h); w.Write(type); w.Write((ushort)flags); w.Write((ushort)(7 + rest.Length)); w.Write(rest); var b = h.ToArray(); m.Write(BitConverter.GetBytes((ushort)Crc(b))); m.Write(b); }
        Block(0x73, before || after ? 0x11 | (before ? 0 : 0x100) : 0, new byte[6]);
        var f = new MemoryStream(); var v = new BinaryWriter(f); v.Write(piece.Length); v.Write(whole); v.Write((byte)2); v.Write(crc); v.Write(0x5A21_0000); v.Write((byte)20); v.Write((byte)0x30); v.Write((ushort)name.Length); v.Write(0x20); v.Write(Encoding.ASCII.GetBytes(name));
        Block(0x74, 0x8000 | (before ? 1 : 0) | (after ? 2 : 0), f.ToArray()); m.Write(piece); Block(0x7B, 0x4000 | (after ? 1 : 0), []); return m.ToArray();
    }
    /// <summary>A ZIP with the older kind of password, which .NET can't make.</summary>
    static byte[] Locked(string name, byte[] data, string password)
    {
        uint a = 0x12345678, b = 0x23456789, c = 0x34567890; static uint One(uint crc, byte x) => Util.CrcMore(crc, [x]);
        void Mix(byte x) { a = One(a, x); b = (b + (a & 0xFF)) * 134775813 + 1; c = One(c, (byte)(b >> 24)); } foreach (var ch in password) Mix((byte)ch);
        var crc = Crc(data); byte[] plain = [.. new byte[11], (byte)(crc >> 24), .. data]; var body = plain.Select(x => { var t = (ushort)(c | 2); var k = (byte)((t * (t ^ 1)) >> 8); Mix(x); return (byte)(x ^ k); }).ToArray();
        var m = new MemoryStream(); var w = new BinaryWriter(m); var n = Encoding.ASCII.GetBytes(name);
        void Shared() { w.Write((ushort)20); w.Write((ushort)1); w.Write((ushort)0); w.Write(0); w.Write(crc); w.Write(body.Length); w.Write(data.Length); w.Write((ushort)n.Length); w.Write((ushort)0); }
        w.Write(0x04034b50); Shared(); w.Write(n); w.Write(body); var at = (int)m.Position; w.Write(0x02014b50); w.Write((ushort)20); Shared(); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0); w.Write(0); w.Write(n); var size = (int)m.Position - at;
        w.Write(0x06054b50); w.Write(0); w.Write((ushort)1); w.Write((ushort)1); w.Write(size); w.Write(at); w.Write((ushort)0); return m.ToArray();
    }

    [Theory, InlineData("a.zip", true, true), InlineData("a.part1.rar", true, true), InlineData("a.part01.rar", true, true), InlineData("a.part02.rar", false, true), InlineData("a.part10.rar", false, true), InlineData("a.r00", false, true), InlineData("a.7z.001", true, true), InlineData("a.7z.002", false, true), InlineData("a.iso", false, false)]
    public void Knows_the_first_part(string name, bool first, bool any) { Assert.Equal(first, Unpack.First(name)); Assert.Equal(any, Unpack.Is(name)); }

    [Fact]
    public void Finds_every_part()
    {
        foreach (var n in new[] { "g.part1.rar", "g.part2.rar", "g.rar", "g.r00", "g.r01", "gg.part1.rar", "h.7z.001", "h.7z.002" }) File.WriteAllText(At(n), "");
        string[] P(string n) => [.. Unpack.Parts(At(n)).Select(Path.GetFileName)!]; Assert.Equal(["g.part1.rar", "g.part2.rar"], P("g.part1.rar")); Assert.Equal(["g.r00", "g.r01", "g.rar"], P("g.rar")); Assert.Equal(["h.7z.001", "h.7z.002"], P("h.7z.001"));
    }
    [Fact]
    public void One_file_goes_next_to_the_archive_and_several_get_a_folder()
    {
        File.WriteAllBytes(At("one.zip"), Zip(("game.sfc", Data))); File.WriteAllBytes(At("Two Files.zip"), Zip(("a.bin", Data), ("b/setup.exe", Data))); Assert.Equal(At("game.sfc"), Unpack.Run(At("one.zip"), null, default)); Assert.Equal(Data, File.ReadAllBytes(At("game.sfc")));
        Assert.Equal(At("game (2).sfc"), Unpack.Run(At("one.zip"), null, default)); Assert.Equal(At("Two Files"), Unpack.Run(At("Two Files.zip"), null, default)); Assert.Equal(Data, File.ReadAllBytes(At(@"Two Files\b\setup.exe")));
        Assert.Contains("ZoneId=3", File.ReadAllText(At(@"Two Files\b\setup.exe") + ":Zone.Identifier")); Assert.DoesNotContain(Directory.GetDirectories(dir), d => d.EndsWith(".unpacking"));
    }
    [Fact]
    public void Rar_in_two_parts()
    {
        File.WriteAllBytes(At("g.part1.rar"), Rar("game.iso", Data[..3000], false, true, Data.Length, Crc(Data.AsSpan(0, 3000)))); File.WriteAllBytes(At("g.part2.rar"), Rar("game.iso", Data[3000..], true, false, Data.Length, Crc(Data)));
        Assert.Equal(At("game.iso"), Unpack.Run(At("g.part1.rar"), null, default)); Assert.Equal(Data, File.ReadAllBytes(At("game.iso")));
    }
    [Fact]
    public void A_missing_part_is_an_error_and_leaves_nothing()
    {
        File.WriteAllBytes(At("g.part1.rar"), Rar("game.iso", Data[..3000], false, true, Data.Length, Crc(Data.AsSpan(0, 3000)))); Assert.Throws<IOException>(() => Unpack.Run(At("g.part1.rar"), null, default)); Assert.Equal([At("g.part1.rar")], Directory.GetFileSystemEntries(dir));
    }
    [Fact]
    public void A_zip_cut_in_pieces() { var z = Zip(("game.iso", Data), ("x.txt", Data)); File.WriteAllBytes(At("g.zip.001"), z[..400]); File.WriteAllBytes(At("g.zip.002"), z[400..]); var to = Unpack.Run(At("g.zip.001"), null, default); Assert.Equal(At("g"), to); Assert.Equal(Data, File.ReadAllBytes(Path.Combine(to, "game.iso"))); }
    [Fact]
    public void A_locked_one_asks_for_its_password()
    {
        File.WriteAllBytes(At("l.zip"), Locked("game.iso", Data, "right")); Assert.Equal("This archive needs a password.", Assert.Throws<LockedException>(() => Unpack.Run(At("l.zip"), null, default)).Message);
        Assert.Equal("That password doesn't open this archive.", Assert.Throws<LockedException>(() => Unpack.Run(At("l.zip"), "wrong", default)).Message); Assert.Equal(Data, File.ReadAllBytes(Unpack.Run(At("l.zip"), "right", default)));
    }
    [Fact]
    public void An_archive_in_an_archive_but_not_the_games_own()
    {
        var inner = Zip(("game.iso", Data), ("extra.bin", Data)); File.WriteAllBytes(At("o.zip"), Zip(("inner.zip", inner), ("read.nfo", Data))); var to = Unpack.Run(At("o.zip"), null, default); Assert.True(File.Exists(Path.Combine(to, "inner", "game.iso"))); Assert.False(File.Exists(Path.Combine(to, "inner.zip")));
        File.WriteAllBytes(At("p.zip"), Zip(("data.zip", inner), ("game.exe", Data))); Assert.True(File.Exists(Path.Combine(Unpack.Run(At("p.zip"), null, default), "data.zip")));
    }
    [Fact]
    public void Nothing_is_written_outside() { File.WriteAllBytes(At("s.zip"), Zip(("../../evil.txt", Data))); Assert.Throws<IOException>(() => Unpack.Run(At("s.zip"), null, default)); Assert.Equal([At("s.zip")], Directory.GetFileSystemEntries(dir)); }
    [Fact]
    public void A_damaged_one_is_refused() { var z = Zip(("game.iso", Data)); z[60] ^= 0xFF; File.WriteAllBytes(At("d.zip"), z); Assert.Throws<IOException>(() => Unpack.Run(At("d.zip"), null, default)); }
    [Fact]
    public void Saving_from_several_places_at_once() { var l = new List<int> { 1 }; var f = At("s.json"); Parallel.For(0, 60, i => { lock (l) l.Add(i); Json.Save(f, l.ToArray()); }); Assert.NotEmpty(Json.Load<List<int>>(f)!); }
    [Theory, InlineData("a.part2.rar", 'a'), InlineData("setup.exe", 'p'), InlineData("Game (USA).iso", 'd'), InlineData("read.txt", ' ')]
    public void Sorts_files_by_what_they_are(string name, char kind) => Assert.Equal(kind, Debrid.Sort(name));
    [Fact]
    public void Setups_likeliest_first()
    {
        foreach (var n in new[] { @"g\game.exe", @"g\setup.exe", @"g\_Redist\vcredist.exe", @"g\extra\installer_x.exe", @"g\unins000.exe", @"g\read.txt" }) { Directory.CreateDirectory(Path.GetDirectoryName(At(n))!); File.WriteAllText(At(n), ""); }
        Assert.Equal(["setup.exe", @"extra\installer_x.exe", "game.exe"], Unpack.Setups(At("g")).Select(s => s.Name));
    }
}
