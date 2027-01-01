using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Universal.Core;
using Universal.Emulation;
using Universal.Library;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public class CloudAndIgdbTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("universal-cloud").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    static List<JsonElement> J(string s) => [.. JsonDocument.Parse(s).RootElement.EnumerateArray()];

    [Fact]
    public void Igdb_reads_a_game()
    {
        var m = Igdb.Read(J("""[{"id":7,"name":"X","summary":"About it","url":"https://www.igdb.com/games/x","first_release_date":815875200,"rating":88.6,"aggregated_rating":91.2,"genres":[{"name":"Platform"}],"game_modes":[{"name":"Single player"}],"cover":{"image_id":"co1"},"screenshots":[{"image_id":"s1"}],"involved_companies":[{"developer":true,"publisher":false,"company":{"name":"Dev"}},{"developer":false,"publisher":true,"company":{"name":"Pub"}}]}]""")[0]);
        Assert.Equal(7, m.Igdb); Assert.Equal("About it", m.About); Assert.Equal("1995-11-09", m.Released); Assert.Equal(89, m.Community); Assert.Equal(91, m.Critic); Assert.Equal(["Dev"], m.Developers); Assert.Equal(["Pub"], m.Publishers); Assert.Equal(["Single-player"], m.Features);
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_cover_big_2x/co1.jpg", m.Cover); Assert.Equal("IGDB", Assert.Single(m.Links!).Name);
        Igdb.Times(m, J("""[{"hastily":3600,"normally":0}]""")[0]); Assert.Equal(3600, m.Story); Assert.Null(m.Extras); Assert.Null(m.Full);
    }
    [Fact]
    public void Igdb_needs_the_same_name_and_prefers_the_console()
    {
        var l = J("""[{"id":1,"name":"Doom II","platforms":[6]},{"id":2,"name":"Doom","platforms":[6],"first_release_date":100},{"id":3,"name":"Doom","platforms":[19],"first_release_date":200},{"id":4,"name":"Other","alternative_names":[{"name":"Akumajou"}]}]""");
        Assert.Equal(3, Igdb.Best(l, "Doom", 19)!.Value.GetProperty("id").GetInt32()); Assert.Equal(2, Igdb.Best(l, "Doom", 0)!.Value.GetProperty("id").GetInt32()); Assert.Equal(4, Igdb.Best(l, "Akumajou", 0)!.Value.GetProperty("id").GetInt32()); Assert.Null(Igdb.Best(l, "Quake", 6));
        Assert.DoesNotContain('"', Igdb.Quote("a\"; fields *; \\"));
    }

    [Theory]
    [InlineData("cloud.example.com/dav", "https://cloud.example.com/dav/")]
    [InlineData("http://192.168.1.4:5005/", "http://192.168.1.4:5005/")]
    [InlineData("http://nas.local/webdav", "http://nas.local/webdav/")]
    public void Cloud_addresses(string typed, string used) => Assert.Equal(used, Cloud.Address(typed).AbsoluteUri);
    [Theory]
    [InlineData("http://cloud.example.com/dav")] [InlineData("http://8.8.8.8/")] [InlineData("ftp://nas.local")] [InlineData("https://me:pw@example.com/")] [InlineData("http://172.32.0.1/")]
    public void Cloud_refuses_open_or_odd_addresses(string typed) => Assert.Throws<IOException>(() => Cloud.Address(typed));

    static string Listing(params (string Href, bool Dir, long Size)[] l) => "<d:multistatus xmlns:d=\"DAV:\">" + string.Concat(l.Select(x => $"<d:response><d:href>{x.Href}</d:href><d:propstat><d:prop><d:resourcetype>{(x.Dir ? "<d:collection/>" : "")}</d:resourcetype><d:getcontentlength>{x.Size}</d:getcontentlength></d:prop></d:propstat></d:response>")) + "</d:multistatus>";
    [Fact]
    public void Cloud_reads_a_folder_and_nothing_above_it()
    {
        var root = new Uri("https://c.example/dav/"); var l = Cloud.Parse(Listing(("/dav/", true, 0), ("/dav/b%20c.zip", false, 9), ("https://c.example/dav/Games/", true, 0), ("/other/x.zip", false, 1), ("/dav/../secret", false, 1)), root, root);
        Assert.Equal([("Games", true, 0L), ("b c.zip", false, 9L)], l.Select(f => (f.Path, f.Dir, f.Size)));
        Assert.Throws<System.Xml.XmlException>(() => Cloud.Parse("<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><a>&x;</a>", root, root));
    }
    [Theory]
    [InlineData("a:b?.zip", "a_b_.zip")] [InlineData("CON.txt", "_CON.txt")] [InlineData("dots...", "dots")] [InlineData("..", "_")]
    public void Cloud_file_names_are_safe(string had, string used) => Assert.Equal(used, Cloud.Safe(had));

    sealed class Wire(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler { public readonly List<(string At, bool Signed)> Seen = []; protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct) { Seen.Add((q.RequestUri!.AbsoluteUri, q.Headers.Authorization != null)); return Task.FromResult(answer(q)); } }
    [Fact]
    public async Task Cloud_keeps_the_password_from_other_servers()
    {
        var w = new Wire(q => q.RequestUri!.Host == "c.example" ? new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://elsewhere.example/f") } } : new(HttpStatusCode.OK) { Content = new StringContent("<a/>") });
        await new Cloud(new Settings(), w).List(new CloudDrive { Url = "https://c.example/dav", User = "u", Password = "p" }, ""); Assert.Equal([("https://c.example/dav/", true), ("https://elsewhere.example/f", false)], w.Seen);
    }

    [Fact]
    public void Riot_games_are_found()
    {
        var game = Directory.CreateDirectory(Path.Combine(dir, "VALORANT", "live")).FullName; var client = Path.Combine(dir, "RiotClientServices.exe"); File.WriteAllText(client, ""); File.WriteAllText(Path.Combine(dir, "RiotClientInstalls.json"), JsonSerializer.Serialize(new { rc_live = client.Replace('\\', '/') }));
        void Put(string id, string at) { var d = Directory.CreateDirectory(Path.Combine(dir, "Metadata", id)).FullName; File.WriteAllText(Path.Combine(d, id + ".product_settings.yaml"), $"a: 1\nproduct_install_full_path: \"{at.Replace('\\', '/')}\"\n"); } Put("valorant.live", game); Put("league_of_legends.live", Path.Combine(dir, "gone")); Put("unknown.live", game);
        var e = Assert.Single(Stores.Riot(dir)); Assert.Equal("VALORANT", e.Name); Assert.Equal("--launch-product=valorant --launch-patchline=live", e.Launch.Args); Assert.Equal(client, e.Launch.Target);
    }
    [Fact]
    public void Legacy_games_in_the_account_are_found()
    {
        var f = Path.Combine(dir, "app-state.json"); File.WriteAllText(f, """{"siteData":{"catalog":[{"id":5,"games":[{"game_name":"A Tale","installer_uuid":"U1","game_description":"<p>Hi</p>","game_coverart":"https://x.example/a.jpg"},{"game_name":"no installer"}]},{"id":6,"games":[{"game_name":"Not mine","installer_uuid":"U2"}]}],"giveawayCatalog":[]},"user":{"giveawayDownloads":[{"product_id":"5"}],"profile":{"downloads":[]}}}""");
        var e = Assert.Single(Owned.Legacy(f, @"C:\L.exe")); Assert.Equal("A Tale", e.Name); Assert.False(e.Installed); Assert.Equal(Stores.LegacyId("{u1}"), e.Id);
    }
    [Fact]
    public void Legacy_setup_only_comes_from_its_own_server()
    {
        const string good = "https://legacy-games-desktop-launcher.sfo3.cdn.digitaloceanspaces.com/legacy-games-launcher-setup-1.10.0-x64-full.exe"; Assert.Equal(good, Clients.LegacySetup($"<a href=\"{good}\">Get</a>")); Assert.Throws<IOException>(() => Clients.LegacySetup("<a href=\"https://evil.example/legacy-games-launcher-setup-1-x64-full.exe\">"));
    }

    [Fact]
    public void One_bios_is_enough_for_retroarch_but_xemu_needs_both()
    {
        LibraryService.EmuChoice C(string id) => new("k", "n", "e.exe", new EmuProfile("x", "", "", [], [], [], null), "core", id); List<Need> half = [new("a", "a", "", true), new("b", "b", "", false)];
        Assert.True(Backends.Enough(C("retroarch"), half)); Assert.False(Backends.Enough(C("xemu"), half)); Assert.True(Backends.Enough(C("xemu"), []));
    }
    [Fact]
    public void The_key_reader_only_takes_things_shaped_like_a_key()
    {
        var js = Host.Reader("^[0-9a-fA-F]{32}$"); Assert.Contains("\"^[0-9a-fA-F]{32}$\"", js.Replace("\\u002B", "+")); Assert.DoesNotContain(".click(", js); Assert.DoesNotContain("password", js); Assert.StartsWith("(() =>", js.TrimStart());
    }
}
