using System.IO;
using System.Net;
using System.Net.Http;
using Universal.Core;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public class DebridTests
{
    sealed class Wire(Func<HttpRequestMessage, string, string?> answer) : HttpMessageHandler
    {
        public readonly List<string> Seen = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) { var body = q.Content is null ? "" : await q.Content.ReadAsStringAsync(ct); Seen.Add($"{q.Method} {q.RequestUri!.Host}{q.RequestUri.PathAndQuery} {q.Headers.Authorization?.Parameter} {body}"); return answer(q, body) is { } a ? new(HttpStatusCode.OK) { Content = new StringContent(a) } : new(HttpStatusCode.Unauthorized) { Content = new StringContent("{}") }; }
    }
    static (Debrid D, Wire W) On(Func<string, string, string?> answer) { var w = new Wire((q, b) => answer(q.RequestUri!.AbsolutePath, b)); return (new Debrid(new Settings(), new HttpClient(w)), w); }
    static CloudDrive Drive(string kind) => new() { Id = "d", Kind = kind, Name = kind, Password = "K" };

    [Fact]
    public async Task TorBox_library_search_and_link()
    {
        var (d, w) = On((p, _) => p.EndsWith("torrents/mylist") ? """{"success":true,"data":[{"id":5,"name":"My Homebrew","download_finished":true,"download_present":true,"files":[{"id":1,"name":"My Homebrew/disc/game.iso","size":10},{"id":2,"name":"My Homebrew/readme.txt","size":2}]},{"id":6,"name":"Not here yet","download_finished":false,"download_present":false,"files":[]}]}"""
            : p.EndsWith("requestdl") ? """{"success":true,"data":"https://cdn.example/x"}""" : """{"success":true,"data":[]}""");
        var c = Drive("torbox"); Assert.Equal(["My Homebrew"], (await d.List(c, "")).Select(f => f.Name)); Assert.Equal([("My Homebrew/disc", true), ("My Homebrew/readme.txt", false)], (await d.List(c, "My Homebrew")).Select(f => (f.Path, f.Dir)));
        Assert.Equal("My Homebrew/disc/game.iso", Assert.Single(await d.Search(c, "game")).Path); Assert.Equal("My Homebrew", Assert.Single(await d.Search(c, "home my")).Path); Assert.Empty(await d.Search(c, "zelda"));
        Assert.Equal("https://cdn.example/x", (await d.Link(c, "My Homebrew/disc/game.iso", default)).AbsoluteUri); Assert.Contains("torrent_id=5&file_id=1", w.Seen[^1]); Assert.DoesNotContain(w.Seen, s => s.Contains("create") || s.Contains("search"));
    }
    [Fact]
    public async Task RealDebrid_opens_items_when_asked()
    {
        var (d, w) = On((p, b) => p.EndsWith("/torrents") ? """[{"id":"A","filename":"Pack","bytes":9,"status":"downloaded"},{"id":"B","filename":"Waiting","status":"queued"}]""" : p.EndsWith("/downloads") ? """[{"filename":"a.zip","filesize":4,"link":"https://host.example/a"}]""" : p.Contains("/info/A") ? """{"files":[{"id":1,"path":"/x/one.bin","bytes":3,"selected":1},{"id":2,"path":"/x/skip.txt","bytes":1,"selected":0},{"id":3,"path":"/two.bin","bytes":6,"selected":1}],"links":["https://rd.example/1","https://rd.example/3"]}""" : p.EndsWith("unrestrict/link") ? """{"download":"https://dl.example/z"}""" : null);
        var c = Drive("realdebrid"); Assert.Equal(["Pack", "a.zip"], (await d.List(c, "")).Select(f => f.Name)); Assert.DoesNotContain(w.Seen, s => s.Contains("/info/")); Assert.Equal(["x", "two.bin"], (await d.List(c, "Pack")).Select(f => f.Name));
        await d.Link(c, "Pack/two.bin", default); Assert.Contains(Uri.EscapeDataString("https://rd.example/3"), w.Seen[^1]);
    }
    [Fact]
    public async Task RealDebrid_swaps_an_old_key_for_a_new_one()
    {
        var (d, w) = On((p, _) => p.EndsWith("/token") ? """{"access_token":"NEW","refresh_token":"R2","expires_in":3600}""" : "[]"); var c = Drive("realdebrid"); c.Refresh = "R1"; c.Until = DateTime.UtcNow.AddMinutes(-1);
        await d.Key(c, default); Assert.Equal("NEW", c.Password); Assert.Equal("R2", c.Refresh); Assert.True(c.Until > DateTime.UtcNow.AddMinutes(30)); Assert.Contains("code=R1", w.Seen[0]);
    }
    [Fact]
    public async Task AllDebrid_reads_nested_files_and_waits_for_a_link()
    {
        var (d, _) = On((p, b) => p.EndsWith("magnet/status") ? """{"status":"success","data":{"magnets":[{"id":7,"filename":"Set","statusCode":4},{"id":8,"filename":"Busy","statusCode":1}]}}""" : p.EndsWith("magnet/files") ? """{"status":"success","data":{"magnets":[{"id":"7","files":[{"n":"Set","e":[{"n":"a.bin","s":1,"l":"https://ad.example/a"},{"n":"sub","e":[{"n":"b.bin","s":2,"l":"https://ad.example/b"}]}]}]}]}}""" : p.EndsWith("user/links") ? """{"status":"success","data":{"links":[]}}""" : p.EndsWith("unlock") ? """{"status":"success","data":{"link":"https://dl.example/b"}}""" : null);
        var c = Drive("alldebrid"); Assert.Equal(["Set/sub", "Set/a.bin"], (await d.List(c, "Set")).Select(f => f.Path)); Assert.Equal("https://dl.example/b", (await d.Link(c, "Set/sub/b.bin", default)).AbsoluteUri);
    }
    [Fact]
    public async Task Premiumize_search_results_can_be_opened()
    {
        var (d, w) = On((p, _) => p.EndsWith("folder/search") ? """{"status":"success","content":[{"id":"F9","name":"Saga","type":"folder"}]}""" : p.EndsWith("folder/list") ? """{"status":"success","content":[{"id":"i1","name":"saga.zip","type":"file","size":5}]}""" : p.EndsWith("item/details") ? """{"id":"i1","link":"https://pm.example/s"}""" : null);
        var c = Drive("premiumize"); var hit = Assert.Single(await d.Search(c, "saga")); var f = Assert.Single(await d.List(c, hit.Path)); Assert.Equal("saga.zip", f.Name); Assert.Contains("id=F9", w.Seen[^1]);
        Assert.Equal("https://pm.example/s", (await d.Link(c, f.Path, default)).AbsoluteUri);
    }
    [Fact]
    public async Task A_refused_key_says_so() { var (d, _) = On((_, _) => null); Assert.Contains("didn't accept that key", (await Assert.ThrowsAsync<IOException>(() => d.WithKey("premiumize", "x"))).Message); }
    [Fact]
    public async Task The_page_to_approve_on_is_always_the_service_itself()
    {
        var (d, _) = On((p, _) => """{"success":true,"data":{"device_code":"SECRET","code":"123","interval":5,"expires_in":600,"verification_url_complete":"https://evil.example/?c=1"}}"""); Assert.Equal("https://tor.box/link", (await d.Start("torbox")).Page);
        var (e, _) = On((p, _) => """{"device_code":"SECRET","user_code":"AB","interval":5,"expires_in":600,"verification_url":"https://real-debrid.com/authorize?device_id=SECRET"}"""); Assert.Equal("https://real-debrid.com/device", (await e.Start("realdebrid")).Page);
    }
    [Fact]
    public void Two_things_with_one_name_stay_apart() { var n = Debrid.Item("S", [("a.zip", 1, "1"), ("a.zip", 2, "2"), ("../b", 3, "3")]); Assert.Equal(["a.zip", "a (2).zip", "b"], n.Kids!.Select(k => k.Name)); Assert.Equal("one.iso", Debrid.Item("S", [("S/one.iso", 1, "r")]).Name); }
}
