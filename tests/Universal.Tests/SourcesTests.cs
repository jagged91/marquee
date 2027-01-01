using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Universal.Core;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public class SourcesTests
{
    const string H = "0123456789abcdef0123456789abcdef01234567";
    sealed class Wire(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Seen = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) { var body = q.Content is null ? "" : await q.Content.ReadAsStringAsync(ct); Seen.Add($"{q.Method} {q.RequestUri} {body}"); return answer(q, body); }
    }
    static HttpResponseMessage Ok(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s) };
    static HttpResponseMessage To(string at) { var r = new HttpResponseMessage(HttpStatusCode.Found); r.Headers.TryAddWithoutValidation("Location", at); return r; }
    static string Feed(params string[] items) => $"""<?xml version="1.0"?><rss xmlns:torznab="http://torznab.com/schemas/2015/feed"><channel>{string.Concat(items.Select(i => "<item>" + i + "</item>"))}</channel></rss>""";
    static (Sources S, Wire W) On(Func<HttpRequestMessage, string, HttpResponseMessage> answer) { var w = new Wire(answer); return (new Sources(new Settings { Sources = [new() { Id = "a", Name = "Mine", Url = "http://localhost:9696/1/api", Key = "K" }] }, w), w); }

    [Fact]
    public void There_are_none_to_begin_with() => Assert.Empty(new Settings().Sources);
    [Fact]
    public async Task Finds_and_gives_a_magnet()
    {
        var (s, w) = On((_, _) => Ok(Feed($"""<title>Open Game A</title><size>70</size><pubDate>Mon, 07 Dec 2026 10:00:00 +0000</pubDate><torznab:attr name="seeders" value="3"/><torznab:attr name="infohash" value="{H}"/>""", $"""<title>Open Game B</title><enclosure url="magnet:?xt=urn:btih:{H}&amp;dn=B" length="5"/><torznab:attr name="seeders" value="9"/>""", "<title>No link</title>")));
        var (l, bad) = await s.Search("open game"); Assert.Empty(bad); Assert.Equal(["Open Game B", "Open Game A"], l.Select(o => o.Name)); Assert.Equal(70, l[1].Size); Assert.Equal(2026, l[1].When!.Value.Year); Assert.Contains("t=search&limit=100&q=open", w.Seen[0]);
        Assert.Equal($"magnet:?xt=urn:btih:{H}&dn=B", await s.Magnet(l[0].Id)); Assert.Contains(H, await s.Magnet(l[1].Id)); Assert.DoesNotContain("apikey", JsonSerializer.Serialize(l)); await Assert.ThrowsAsync<IOException>(() => s.Magnet("99"));
    }
    [Fact]
    public async Task Follows_a_link_to_a_magnet_but_not_into_the_home_network()
    {
        var next = ""; var (s, w) = On((q, _) => q.RequestUri!.Query.Contains("t=search") ? Ok(Feed("""<title>X</title><link>http://localhost:9696/1/download?f=1</link>""")) : To(next));
        next = $"magnet:?xt=urn:btih:{H}"; var (l, _) = await s.Search("x"); Assert.Equal(next, await s.Magnet(l[0].Id));
        foreach (var to in new[] { "http://192.168.1.1/admin", "https://192.168.1.1/admin", "http://example.org/x.torrent", "file:///c:/x" }) { next = to; await Assert.ThrowsAsync<IOException>(() => s.Magnet(l[0].Id)); Assert.DoesNotContain(w.Seen, q => q.Contains(to)); }
    }
    [Fact]
    public void Reads_a_torrent_file()
    {
        var info = "d6:lengthi5e4:name4:Gamee"; var m = Sources.FromFile(Encoding.ASCII.GetBytes($"d8:announce9:udp://t:113:announce-listll9:udp://t:1ee4:info{info}e"));
        Assert.Equal($"magnet:?xt=urn:btih:{Convert.ToHexStringLower(SHA1.HashData(Encoding.ASCII.GetBytes(info)))}&dn=Game&tr={Uri.EscapeDataString("udp://t:1")}", m);
        foreach (var bad in new[] { "", "<html>", "d4:info", "d4:infod99999:x", "de", "d3:fooi5ee" }) Assert.Throws<IOException>(() => Sources.FromFile(Encoding.ASCII.GetBytes(bad)));
    }
    [Theory, InlineData("""<error code="100" description="bad"/>""", "didn't accept that key"), InlineData("<html></html>", "isn't a Torznab search"), InlineData("nope", "isn't a Torznab search")]
    public async Task Says_why_a_source_cannot_be_added(string answer, string why) { var (s, _) = On((_, _) => Ok(answer)); Assert.Contains(why, (await Assert.ThrowsAsync<IOException>(() => s.Add("", "http://localhost:9696/2/api", "K"))).Message); }
    [Fact]
    public async Task A_key_only_travels_encrypted() { var (s, w) = On((_, _) => Ok("<caps/>")); await Assert.ThrowsAsync<IOException>(() => s.Add("", "http://example.org/api", "K")); Assert.Empty(w.Seen); }

    [Theory, InlineData("torbox", "torrents/createtorrent", """{"success":true,"data":{"torrent_id":1}}"""), InlineData("premiumize", "transfer/create", """{"status":"success","id":"x"}"""), InlineData("alldebrid", "magnet/upload", """{"status":"success","data":{"magnets":[{"id":1}]}}"""), InlineData("realdebrid", "torrents/selectFiles/AB", """{"id":"AB","status":"waiting_files_selection"}""")]
    public async Task Goes_to_the_account_the_player_chose(string kind, string call, string answer)
    {
        var w = new Wire((_, _) => Ok(answer)); await new Debrid(new Settings(), new HttpClient(w)).Add(new() { Id = "d", Kind = kind, Name = kind, Password = "K" }, $"magnet:?xt=urn:btih:{H}"); Assert.Contains(w.Seen, s => s.Contains(call)); Assert.Contains(w.Seen, s => s.Contains(H));
    }
    [Fact]
    public async Task AllDebrid_says_no_inside_a_yes() { var w = new Wire((_, _) => Ok("""{"status":"success","data":{"magnets":[{"error":{"code":"MAGNET_INVALID"}}]}}""")); await Assert.ThrowsAsync<IOException>(() => new Debrid(new Settings(), new HttpClient(w)).Add(new() { Id = "d", Kind = "alldebrid", Password = "K" }, "magnet:?x")); }
}
