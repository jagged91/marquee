using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Universal.Core;
using Universal.Files;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public sealed class FtpTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("ftp").FullName; string access = "add"; readonly FtpServer s; readonly List<string> got = [];
    public FtpTests() { Directory.CreateDirectory(Path.Combine(dir, "games", "snes")); File.WriteAllText(Path.Combine(dir, "games", "a b.sfc"), "hello world"); File.WriteAllText(Path.Combine(dir, "secret.txt"), "no"); s = new(() => new("couch", "pass word", access, [("Games", Path.Combine(dir, "games"))])); s.Received += f => { lock (got) got.Add(f); }; s.Start(0); }
    public void Dispose() { s.Dispose(); Directory.Delete(dir, true); }

    sealed class Device : IDisposable
    {
        readonly TcpClient c = new(); Stream s; StreamReader r; bool tls; readonly int port;
        public Device(int port) { this.port = port; c.Connect(IPAddress.Loopback, port); s = c.GetStream(); r = new(s); Assert.StartsWith("220", r.ReadLine()); }
        public string Do(string t) { s.Write(Encoding.UTF8.GetBytes(t + "\r\n")); return Next(); }
        string Next() { var l = r.ReadLine()!; if (l is { Length: > 3 } && l[3] == '-') { var end = l[..3] + " "; string m; do { m = r.ReadLine()!; l += "\n" + m; } while (!m.StartsWith(end)); } return l; }
        public Device In() { Do("USER Couch"); Assert.StartsWith("230", Do("PASS pass word")); return this; }
        public void Secure() { Assert.StartsWith("234", Do("AUTH TLS")); var t = new SslStream(s, true, (_, _, _, _) => true); t.AuthenticateAsClient("x"); s = t; r = new(t); Do("PBSZ 0"); Assert.StartsWith("200", Do("PROT P")); tls = true; }
        public (string Say, byte[] Data) Move(string cmd, byte[]? send = null)
        {
            var e = Do("EPSV"); Assert.StartsWith("229", e); using var d = new TcpClient(); d.Connect(IPAddress.Loopback, int.Parse(e.Split('|')[3])); var a = Do(cmd); if (!a.StartsWith("150")) return (a, []);
            Stream x = d.GetStream(); if (tls) { var t = new SslStream(x, false, (_, _, _, _) => true); t.AuthenticateAsClient("x"); x = t; }
            var m = new MemoryStream(); if (send != null) { x.Write(send); if (x is SslStream q) q.ShutdownAsync().Wait(); d.Client.Shutdown(SocketShutdown.Send); } else x.CopyTo(m); d.Close(); return (Next(), m.ToArray());
        }
        public void Dispose() => c.Dispose();
    }
    Device Here() => new(s.Port);

    [Fact] public void Nothing_works_before_signing_in() { using var d = Here(); foreach (var c in new[] { "LIST", "PWD", "RETR /Games/a b.sfc", "STOR /Games/x", "EPSV", "CWD /" }) Assert.StartsWith("530", d.Do(c)); Assert.StartsWith("331", d.Do("USER couch")); Assert.StartsWith("530", d.Do("PASS wrong")); Assert.StartsWith("530", d.Do("PWD")); }
    [Fact]
    public void Five_wrong_passwords_lock_that_device_out()
    {
        for (var i = 0; i < 5; i++) { using var d = Here(); d.Do("USER couch"); Assert.StartsWith("530", d.Do("PASS no" + i)); }
        using var l = Here(); l.Do("USER couch"); Assert.StartsWith("421", l.Do("PASS pass word"));
    }
    [Fact]
    public void Lists_reads_and_resumes()
    {
        using var d = Here().In(); Assert.Contains("Games", Encoding.UTF8.GetString(d.Move("LIST").Data)); Assert.StartsWith("250", d.Do("CWD Games")); var l = Encoding.UTF8.GetString(d.Move("MLSD").Data); Assert.Contains("size=11;", l); Assert.Contains("type=dir;", l);
        Assert.Contains("a b.sfc", Encoding.UTF8.GetString(d.Move("LIST -la").Data)); Assert.Equal("hello world", Encoding.UTF8.GetString(d.Move("RETR a b.sfc").Data)); Assert.StartsWith("350", d.Do("REST 6")); Assert.Equal("world", Encoding.UTF8.GetString(d.Move("RETR a b.sfc").Data)); Assert.Equal("213 11", d.Do("SIZE a b.sfc"));
    }
    [Theory] [InlineData("RETR /../secret.txt")] [InlineData("RETR /Games/../../secret.txt")] [InlineData(@"RETR /Games/..\..\secret.txt")] [InlineData("RETR /Games/C:/Windows/win.ini")] [InlineData("RETR /Games/a b.sfc::$DATA")] [InlineData("RETR /Games/NUL")] [InlineData("RETR /secret.txt")]
    public void Nothing_outside_the_shared_folders_can_be_read(string cmd) { using var d = Here().In(); var (say, data) = d.Move(cmd); Assert.True(say[0] is '4' or '5', say); Assert.Empty(data); }
    [Theory] [InlineData(@"STOR /Games/..\..\x.txt")] [InlineData("STOR /x.txt")] [InlineData("STOR /Games")] [InlineData("STOR /Games/con.txt")]
    public void Nothing_outside_the_shared_folders_can_be_written(string cmd) { using var d = Here().In(); Assert.True(d.Move(cmd, [1]).Say[0] is '4' or '5'); Assert.False(File.Exists(Path.Combine(dir, "x.txt"))); }
    [Fact]
    public void A_new_file_arrives_whole_and_old_ones_are_safe()
    {
        var big = new byte[3_000_000]; new Random(1).NextBytes(big); using var d = Here().In(); Assert.StartsWith("226", d.Move("STOR /Games/snes/new.sfc", big).Say); var f = Path.Combine(dir, "games", "snes", "new.sfc"); Assert.Equal(big, File.ReadAllBytes(f)); Assert.Equal([f], got); Assert.Single(Directory.GetFiles(Path.GetDirectoryName(f)!));
        Assert.StartsWith("550", d.Move("STOR /Games/snes/new.sfc", [1]).Say); Assert.Equal(3_000_000, new FileInfo(f).Length); foreach (var c in new[] { "DELE /Games/a b.sfc", "RNFR /Games/a b.sfc", "RMD /Games/snes" }) Assert.StartsWith("550", d.Do(c)); Assert.True(File.Exists(Path.Combine(dir, "games", "a b.sfc")));
    }
    [Fact] public void Download_only_means_only_that() { access = "read"; using var d = Here().In(); Assert.StartsWith("550", d.Move("STOR /Games/x.sfc", [1]).Say); Assert.StartsWith("550", d.Do("MKD /Games/new")); Assert.NotEmpty(d.Move("RETR /Games/a b.sfc").Data); }
    [Fact]
    public void Full_control_renames_and_keeps_the_shared_folder_itself()
    {
        access = "full"; using var d = Here().In(); Assert.StartsWith("350", d.Do("RNFR /Games/a b.sfc")); Assert.StartsWith("250", d.Do("RNTO /Games/snes/c.sfc")); Assert.True(File.Exists(Path.Combine(dir, "games", "snes", "c.sfc")));
        Assert.StartsWith("550", d.Do("RMD /Games/snes")); Assert.StartsWith("550", d.Do("RNFR /Games")); Assert.StartsWith("550", d.Do("RMD /Games")); Assert.StartsWith("257", d.Do("MKD /Games/x")); Assert.StartsWith("250", d.Do("RMD /Games/x"));
    }
    [Fact] public void Works_encrypted_too() { using var d = Here(); d.Secure(); d.In(); Assert.Equal("hello world", Encoding.UTF8.GetString(d.Move("RETR /Games/a b.sfc").Data)); Assert.StartsWith("226", d.Move("STOR /Games/t.sfc", "abc"u8.ToArray()).Say); Assert.Equal("abc", File.ReadAllText(Path.Combine(dir, "games", "t.sfc"))); }
    [Theory] [InlineData("192.168.1.20", true)] [InlineData("10.0.0.5", true)] [InlineData("172.20.1.1", true)] [InlineData("172.32.1.1", false)] [InlineData("100.100.1.1", true)] [InlineData("8.8.8.8", false)] [InlineData("::ffff:192.168.0.9", true)] [InlineData("::ffff:1.1.1.1", false)] [InlineData("fe80::1", true)] [InlineData("2606:4700::1111", false)] [InlineData("127.0.0.1", true)]
    public void Only_the_home_network_gets_in(string ip, bool yes) => Assert.Equal(yes, FtpServer.Nearby(IPAddress.Parse(ip)));
}

public class ClientTests
{
    [Theory] [InlineData("\"C:\\Program Files (x86)\\Steam\\steam.exe\" -- \"%1\"", "C:\\Program Files (x86)\\Steam\\steam.exe")] [InlineData(@"C:\Program Files\EA\EALauncher.exe ""%1""", @"C:\Program Files\EA\EALauncher.exe")] [InlineData("", null)] [InlineData(null, null)]
    public void The_program_behind_a_link_is_found(string? command, string? exe) => Assert.Equal(exe, Clients.ProgramOf(command));
    [Fact] public void Gog_says_where_its_setup_is() => Assert.Equal("https://content-system.gog.com/x?path=/setup_galaxy_2.exe", Clients.GogSetup("""{"content":{"windows":{"downloadLink":"https:\/\/content-system.gog.com\/x?path=\/setup_galaxy_2.exe"}}}"""));
    [Theory] [InlineData("http://content-system.gog.com/a.exe")] [InlineData("https://gog.com.example.net/a.exe")] [InlineData("https://notgog.com/a.exe")]
    public void A_gog_setup_from_anywhere_else_is_refused(string url) => Assert.Throws<IOException>(() => Clients.GogSetup("""{"content":{"windows":{"downloadLink":"URL"}}}""".Replace("URL", url)));
    [Fact]
    public void Signatures_are_checked_by_windows()
    {
        var real = new[] { @"C:\Windows\explorer.exe", @"C:\Windows\regedit.exe" }.Append(Environment.ProcessPath!).FirstOrDefault(f => Signature.Of(f) != null); Assert.NotNull(real); Assert.True(Signature.By(real!, "Microsoft"), Signature.Of(real!)); Assert.False(Signature.By(real!, "Valve"));
        var bad = Path.GetTempFileName(); try { var b = File.ReadAllBytes(real!); b[b.Length / 3] ^= 0xFF; File.WriteAllBytes(bad, b); Assert.Null(Signature.Of(bad)); File.WriteAllText(bad, "nothing"); Assert.Null(Signature.Of(bad)); } finally { File.Delete(bad); }
    }
    [Fact] public void Every_setup_comes_over_https_and_names_its_signer() => Assert.All(Clients.All.Where(c => c.Url != null), c => { Assert.StartsWith("https://", c.Url); Assert.NotEmpty(c.Signer); });
    [Theory] [InlineData("steam", "221640", "steam://store/221640")] [InlineData("gog", "vvvvvv", "goggalaxy://openStoreUrl/embed.gog.com/game/vvvvvv")] [InlineData("epic", null, "com.epicgames.launcher://store/browse?q=A%20B&sortBy=relevancy&sortDir=DESC")]
    public void Games_open_inside_the_store_app(string shop, string? at, string to) => Assert.Equal(to, Shops.Address(shop, at, "A B", true));
    [Theory] [InlineData("2026-12-31T09:13:03", "2026-12-31T09:13:04", false)] [InlineData("2026-06-07T20:00:00", "2026-05-16T10:00:00", true)] [InlineData("2026-12-31T09:13:03", null, true)]
    public void Installing_a_steam_game_isnt_playing_it(string last, string? unplayed, bool played) => Assert.Equal(played, Universal.Library.LibraryService.ReallyPlayed(DateTime.Parse(last), unplayed is null ? null : DateTime.Parse(unplayed)) != null);
    [Fact] public void Epic_gets_names_without_signs_it_refuses() => Assert.Contains("q=Heroes%20of%20Might%20and%20Magic%203%20Complete&", Shops.Address("epic", null, "Heroes of Might and Magic® 3: Complete", true));
    [Fact] public void Shared_folders_get_names_of_their_own() => Assert.Equal(["ROMs", "ROMs (2)", "K drive"], Host.Named([@"D:\ROMs", @"E:\Old\ROMs", @"K:\"]).Select(x => x.Name));
    [Theory] [InlineData(@"C:\", true)] [InlineData(@"C:\Windows\System32", true)] [InlineData(@"C:\Users", true)] [InlineData(@"D:\ROMs", false)]
    public void Windows_itself_is_never_shared(string dir, bool much) => Assert.Equal(much, Host.TooMuch(dir));
}
