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
    public async Task TorBox_fetches_and_links()
    {
        var done = false; var (d, w) = On((p, _) => p.EndsWith("createtorrent") ? """{"success":true,"data":{"torrent_id":5,"hash":"x"}}""" : p.EndsWith("torrents/mylist") ? $$$"""{"success":true,"data":{"id":5,"name":"My Homebrew","progress":0.4,"size":12,"download_state":"downloading","download_finished":{{{(done ? "true" : "false")}}},"download_present":{{{(done ? "true" : "false")}}},"files":[{"id":1,"name":"My Homebrew/disc/game.iso","size":10},{"id":2,"name":"My Homebrew/readme.txt","size":2}]}}"""
            : p.EndsWith("requestdl") ? """{"success":true,"data":"https://cdn.example/x"}""" : null);
        var c = Drive("torbox"); Assert.Equal("5", await d.Add(c, "magnet:?xt=1")); Assert.Equal(new(false, .4, 12, "My Homebrew"), await d.Look(c, "5")); done = true; Assert.True((await d.Look(c, "5")).Ready);
        var l = await d.Files(c, "5"); Assert.Equal(["disc/game.iso", "readme.txt"], l.Select(f => f.Path)); Assert.Equal("https://cdn.example/x", (await d.Link(c, l[0], default)).AbsoluteUri); Assert.Contains("torrent_id=5&file_id=1", w.Seen[^1]);
    }
    [Fact]
    public async Task RealDebrid_is_told_which_files()
    {
        var state = "waiting_files_selection"; var (d, w) = On((p, b) => p.EndsWith("addMagnet") ? """{"id":"A"}""" : p.EndsWith("selectFiles/A") ? "" : p.Contains("/info/A") ? $$"""{"status":"{{state}}","progress":50,"bytes":9,"filename":"Pack","files":[{"id":1,"path":"/x/one.bin","bytes":3,"selected":1},{"id":2,"path":"/x/skip.txt","bytes":1,"selected":0},{"id":3,"path":"/two.bin","bytes":6,"selected":1}],"links":["https://rd.example/1","https://rd.example/3"]}""" : p.EndsWith("unrestrict/link") ? """{"download":"https://dl.example/z"}""" : null);
        var c = Drive("realdebrid"); Assert.Equal("A", await d.Add(c, "magnet:?xt=1")); Assert.False((await d.Look(c, "A")).Ready); Assert.Contains("files=all", w.Seen[^1]); state = "downloaded"; Assert.True((await d.Look(c, "A")).Ready); state = "dead"; Assert.True((await d.Look(c, "A")).Trouble);
        var l = await d.Files(c, "A"); Assert.Equal(["x/one.bin", "two.bin"], l.Select(f => f.Path)); await d.Link(c, l[1], default); Assert.Contains(Uri.EscapeDataString("https://rd.example/3"), w.Seen[^1]);
    }
    [Fact]
    public async Task RealDebrid_swaps_an_old_key_for_a_new_one()
    {
        var (d, w) = On((p, _) => p.EndsWith("/token") ? """{"access_token":"NEW","refresh_token":"R2","expires_in":3600}""" : "[]"); var c = Drive("realdebrid"); c.Refresh = "R1"; c.Until = DateTime.UtcNow.AddMinutes(-1);
        await d.Key(c, default); Assert.Equal("NEW", c.Password); Assert.Equal("R2", c.Refresh); Assert.True(c.Until > DateTime.UtcNow.AddMinutes(30)); Assert.Contains("code=R1", w.Seen[0]);
    }
    [Fact]
    public async Task AllDebrid_reads_nested_files()
    {
        var (d, _) = On((p, b) => p.EndsWith("magnet/upload") ? """{"status":"success","data":{"magnets":[{"id":7}]}}""" : p.EndsWith("magnet/status") ? """{"status":"success","data":{"magnets":{"id":7,"filename":"Set","statusCode":4,"size":3,"downloaded":3}}}""" : p.EndsWith("magnet/files") ? """{"status":"success","data":{"magnets":[{"id":"7","files":[{"n":"Set","e":[{"n":"a.bin","s":1,"l":"https://ad.example/a"},{"n":"sub","e":[{"n":"b.bin","s":2,"l":"https://ad.example/b"}]}]}]}]}}""" : p.EndsWith("unlock") ? """{"status":"success","data":{"link":"https://dl.example/b"}}""" : null);
        var c = Drive("alldebrid"); Assert.Equal("7", await d.Add(c, "m")); Assert.True((await d.Look(c, "7")).Ready); var l = await d.Files(c, "7"); Assert.Equal(["sub/b.bin", "a.bin"], l.Select(f => f.Path)); Assert.Equal("https://dl.example/b", (await d.Link(c, l[0], default)).AbsoluteUri);
    }
    [Fact]
    public async Task AllDebrid_says_no_inside_a_yes() { var (d, _) = On((_, _) => """{"status":"success","data":{"magnets":[{"error":{"code":"MAGNET_INVALID"}}]}}"""); await Assert.ThrowsAsync<IOException>(() => d.Add(Drive("alldebrid"), "m")); }
    [Fact]
    public async Task Premiumize_reads_the_folder_it_made()
    {
        var (d, w) = On((p, _) => p.EndsWith("transfer/create") ? """{"status":"success","id":"T"}""" : p.EndsWith("transfer/list") ? """{"status":"success","transfers":[{"id":"T","name":"Saga","status":"finished","progress":1,"folder_id":"F9","file_id":null}]}""" : p.EndsWith("folder/list") ? """{"status":"success","content":[{"id":"i1","name":"saga.zip","type":"file","size":5}]}""" : p.EndsWith("item/details") ? """{"id":"i1","link":"https://pm.example/s"}""" : null);
        var c = Drive("premiumize"); Assert.Equal("T", await d.Add(c, "m")); Assert.True((await d.Look(c, "T")).Ready); var f = Assert.Single(await d.Files(c, "T")); Assert.Equal("saga.zip", f.Path); Assert.Contains("id=F9", w.Seen[^1]); Assert.Equal("https://pm.example/s", (await d.Link(c, f, default)).AbsoluteUri); await Assert.ThrowsAsync<GoneException>(() => d.Look(c, "U"));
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
