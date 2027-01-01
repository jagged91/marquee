using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using MonoTorrent;
using MonoTorrent.Client;
using Universal.Core;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

/// <summary>The direct ones are real transfers between two engines, on this PC only.</summary>
public class TorrentTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("universal-torrent").FullName; readonly Settings settings = new(); readonly List<IDisposable> open = [];
    public void Dispose() { foreach (var o in open) o.Dispose(); for (var i = 0; i < 20; i++) try { Directory.Delete(dir, true); return; } catch (IOException) { Thread.Sleep(100); } catch (UnauthorizedAccessException) { Thread.Sleep(100); } }
    string To => Path.Combine(dir, "to");
    Torrents Make(HttpMessageHandler? w = null) { var t = new Torrents(settings, Path.Combine(dir, "state" + open.Count), w) { Quiet = true, Pace = TimeSpan.FromMilliseconds(10) }; open.Add(t); return t; }
    static async Task<Job> End(Torrents t, Action start) { var end = new TaskCompletionSource<Job>(TaskCreationOptions.RunContinuationsAsynchronously); void On(Job j) { if (j.Stage == "done" || j.Error != null) end.TrySetResult(j); } t.Changed += On; try { start(); return await end.Task.WaitAsync(TimeSpan.FromSeconds(40)); } finally { t.Changed -= On; } }
    async Task<(byte[] File, PeerInfo Peer)> Share(params (string Name, byte[] Data)[] files)
    {
        var src = Path.Combine(dir, "src", "My Backup"); foreach (var (n, d) in files) { var p = Path.Combine(src, n); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, d); }
        var file = (await new TorrentCreator(TorrentType.V1Only).CreateAsync(new TorrentFileSource(src))).Encode();
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var e = new ClientEngine(new EngineSettingsBuilder { CacheDirectory = Path.Combine(dir, "seed"), AllowPortForwarding = false, AllowLocalPeerDiscovery = false, DhtEndPoint = null, ListenEndPoints = new() { ["ipv4"] = new(IPAddress.Loopback, port) } }.ToSettings()); open.Add(e);
        var m = await e.AddAsync(Torrent.Load(file), Path.Combine(dir, "src")); await m.StartAsync(); for (var i = 0; i < 100 && m.State != TorrentState.Seeding; i++) await Task.Delay(50); Assert.Equal(TorrentState.Seeding, m.State); return (file, new PeerInfo(new Uri($"ipv4://127.0.0.1:{port}")));
    }
    static byte[] Noise(int n) { var b = new byte[n]; new Random(4).NextBytes(b); return b; }

    [Fact]
    public async Task A_torrent_file_downloads_directly()
    {
        var data = Noise(400_000); var (file, peer) = await Share(("game.iso", data), ("sub/read.txt", Noise(50))); var t = Make(); t.Peers = [peer]; Got? got = null; t.Landed += g => got = g;
        var o = t.Found(file); Assert.Equal("My Backup", o.Name); Assert.Equal(400_050, o.Size); var j = await End(t, () => t.Start(o.Id, null, To)); Assert.Null(j.Error);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(To, "My Backup", "game.iso"))); Assert.True(File.Exists(Path.Combine(To, "My Backup", "sub", "read.txt"))); for (var i = 0; i < 50 && got is null; i++) await Task.Delay(20); Assert.Equal(Path.Combine(To, "My Backup"), got!.At); Assert.Single(settings.Fetched); for (var i = 0; i < 50 && settings.Transfers.Count > 0; i++) await Task.Delay(50); Assert.Empty(settings.Transfers);
    }
    [Fact]
    public async Task A_magnet_link_learns_its_name_and_files_from_others()
    {
        var (file, peer) = await Share(("game.iso", Noise(100_000)), ("read.txt", Noise(9))); var t = Make(); t.Peers = [peer]; var o = t.Found("magnet:?xt=urn:btih:" + Torrent.Load(file).InfoHashes.V1!.ToHex()); var j = await End(t, () => t.Start(o.Id, null, To)); Assert.Null(j.Error); Assert.Equal("My Backup", j.Name); Assert.Equal(100_000, new FileInfo(Path.Combine(settings.Fetched[0].At, "game.iso")).Length);
    }
    [Fact]
    public async Task Cancelling_clears_only_its_own_folder()
    {
        Directory.CreateDirectory(Path.Combine(To, "Mine")); File.WriteAllText(Path.Combine(To, "Mine", "keep.txt"), "x"); var t = Make(); var o = t.Found($"magnet:?xt=urn:btih:{new string('a', 40)}&dn=Mine");
        var j = await End(t, () => { var id = t.Start(o.Id, null, To); Assert.True(Directory.Exists(Path.Combine(To, "Mine (2)"))); Assert.Throws<IOException>(() => t.Start(t.Found(o.Magnet).Id, null, To)); t.Cancel(Torrents.Key(id)); }); Assert.Equal("Cancelled", j.Error); Assert.Equal(["Mine"], Directory.GetDirectories(To).Select(Path.GetFileName)); Assert.True(File.Exists(Path.Combine(To, "Mine", "keep.txt")));
    }
    [Fact]
    public async Task What_was_not_finished_goes_on_the_next_time()
    {
        var (file, peer) = await Share(("game.iso", Noise(100_000)), ("read.txt", Noise(9))); var a = Make(); a.Start(a.Found(file).Id, null, To); await Task.Delay(300); a.Dispose(); Assert.Single(settings.Transfers); Assert.True(Directory.Exists(settings.Transfers[0].At));
        open.Remove(a); var b = new Torrents(settings, Path.Combine(dir, "state1")) { Quiet = true, Peers = [peer] }; open.Add(b); var j = await End(b, b.Resume); Assert.Null(j.Error); Assert.Single(settings.Fetched);
    }

    sealed class Wire(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) => Task.FromResult(answer(q)); }
    [Fact]
    public async Task Through_an_account_it_waits_downloads_goes_on_after_a_drop_and_unpacks()
    {
        var zip = new MemoryStream(); using (var z = new ZipArchive(zip, ZipArchiveMode.Create, true)) foreach (var n in new[] { "Setup.exe", "data/a.bin" }) using (var s = z.CreateEntry(n).Open()) s.Write(Noise(900)); var data = zip.ToArray(); int asked = 0, got = 0;
        var t = Make(new Wire(q =>
        {
            HttpResponseMessage Ok(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) }; var p = q.RequestUri!.AbsolutePath;
            if (p.EndsWith("createtorrent")) return Ok("""{"success":true,"data":{"torrent_id":5}}"""); if (p.EndsWith("requestdl")) return Ok("""{"success":true,"data":"https://cdn.example/x"}""");
            if (p.EndsWith("mylist")) { var ok = ++asked > 3 ? "true" : "false"; return asked == 2 ? throw new HttpRequestException("gone for a moment") : Ok($$$"""{"success":true,"data":{"id":5,"name":"Backup","progress":0.5,"size":1,"download_finished":{{{ok}}},"download_present":{{{ok}}},"files":[{"id":1,"name":"Backup/Game.zip","size":{{{data.Length}}}}]}}"""); }
            if (++got == 1) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(data[..500]) }; Assert.Equal(500, q.Headers.Range!.Ranges.Single().From); return new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data[500..]) };
        }));
        settings.Clouds.Add(new() { Id = "d", Kind = "torbox", Name = "TorBox", Password = "K" }); var o = t.Found($"magnet:?xt=urn:btih:{new string('b', 40)}&dn=Backup"); var j = await End(t, () => t.Start(o.Id, "d", To)); Assert.Null(j.Error); Assert.Equal(2, got);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(To, "Backup", "Game.zip"))); Assert.Single(settings.Fetched[0].Archives); Assert.Empty(t.Setups(o.Id));
        Assert.Null((await End(t, () => t.Open(o.Id, null))).Error); Assert.Equal(["Setup.exe"], t.Setups(o.Id).Select(s => Path.GetFileName(s.Path))); Assert.False(File.Exists(Path.Combine(To, "Backup", "Game.zip")));
    }
    [Fact]
    public void Archives_that_belong_to_a_game_stay_packed() { Assert.Empty(Torrents.Packed([@"C:\g\game.exe", @"C:\g\data.zip"])); Assert.Single(Torrents.Packed([@"C:\g\a.part1.rar", @"C:\g\a.part2.rar", @"C:\g\read.nfo"])); Assert.Empty(Torrents.Packed([.. Enumerable.Range(0, 9).Select(i => $@"C:\g\{i}.zip")])); }
    [Theory]
    [InlineData(@"""C:\Games\Demo""", "", "", @"C:\Games\Demo")]
    [InlineData("", @"C:\Games\Demo\demo.exe,0", "", @"C:\Games\Demo")]
    [InlineData("", "", @"""D:\My Games\Demo\unins000.exe"" /SILENT", @"D:\My Games\Demo")]
    [InlineData("", "", @"C:\Games\Demo\unins.exe /x", @"C:\Games\Demo")]
    [InlineData("", "", "MsiExec.exe /X{1}", "")]
    public void Windows_list_says_where_a_setup_put_things(string place, string icon, string remove, string folder) => Assert.Equal(folder, Universal.Library.Stores.FolderOf(place, icon, remove));
    [Theory, InlineData("magnet:?dn=x"), InlineData("magnet:?xt=urn:btih:abc"), InlineData("nonsense")]
    public void Broken_links_are_refused(string link) => Assert.Throws<IOException>(() => Make().Found(link));
    [Fact]
    public void Broken_files_are_refused() => Assert.Throws<IOException>(() => Make().Found("<html>"u8.ToArray()));
}
