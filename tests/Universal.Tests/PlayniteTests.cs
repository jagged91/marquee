using System.Text.Json;
using Universal.Core;
using Universal.Library;
using Universal.Store;
using Xunit;

namespace Universal.Tests;

public class PlayniteTests
{
    static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;

    [Fact] public void ReadsAnExtensionsDescription()
    {
        var y = PlayniteHost.Yaml("\uFEFFId: Some_Id\r\nName: 'A: name'\r\nVersion: 1.2\r\nLinks:\r\n  - Name: Site\r\n    Url: https://x.test\r\nShortDescription: >\r\n  Two\r\n  lines\r\nType: GameLibrary\r\n");
        Assert.Equal("Some_Id", y["Id"]); Assert.Equal("A: name", y["Name"]); Assert.Equal("Two lines", y["ShortDescription"]); Assert.Equal("GameLibrary", y["Type"]);
    }
    const string Manifest = """
        AddonId: X
        Packages:
          - Version: 1.10
            RequiredApiVersion: 6.4.0
            ReleaseDate: 2023-01-01
            PackageUrl: https://a.test/110.pext
            Changelog:
              - Version: not a package
              - fixed things
          - Version: 1.9
            RequiredApiVersion: 6.0.0
            PackageUrl: https://a.test/19.pext
          - PackageUrl: https://a.test/20.pext
            Version: 2.0
            RequiredApiVersion: 7.0.0
          - Version: 3.0
            RequiredApiVersion: 6.4.0
            PackageUrl: http://a.test/plain.pext
        """;
    [Fact] public void PicksTheNewestVersionThatFits() => Assert.Equal("https://a.test/110.pext", PlayniteShelf.Newest(Manifest)!.Url);
    [Fact] public void PicksNothingFromAnEmptyManifest() => Assert.Null(PlayniteShelf.Newest("AddonId: X\nPackages:\n"));

    [Theory]
    [InlineData("<p>One</p><p>Two &amp; three</p>", "One\n\nTwo & three")]
    [InlineData("<ul><li>a</li><li>b</li></ul>", "• a\n• b")]
    [InlineData("Plain\ntext", "Plain\ntext")]
    [InlineData("a<br/>b<script>alert(1)</script>", "a\nb")]
    [InlineData("<p> </p>", null)]
    public void TurnsWebPagesIntoText(string html, string? text) => Assert.Equal(text, PlayniteHost.Plain(html));

    [Theory]
    [InlineData("Not Played", null)] [InlineData("Played", null)] [InlineData("Plan to Play", "Want to play")] [InlineData("Abandoned", "Gave up")] [InlineData("completed", "Completed")] [InlineData("Endless", "Endless")]
    public void TranslatesStatuses(string theirs, string? ours) => Assert.Equal(ours, PlayniteImport.Status(theirs, new Settings().Statuses));

    static Entry Rom(string id, string name, string system, string path) => new() { Id = id, Name = name, Kind = Kind.Rom, System = system, Files = [new() { Path = path }] };
    [Fact] public void MatchesGamesByStoreThenFileThenName()
    {
        List<Entry> ours = [new() { Id = "1", Name = "Hades", Kind = Kind.Game, SteamAppId = "1145360" }, new() { Id = "2", Name = "Hades II", Kind = Kind.Game }, Rom("3", "Tetris", "nintendo_nes", @"D:\nes\Tetris.nes"), Rom("4", "Tetris", "nintendo_gameboy", @"D:\gb\Tetris.gb")];
        List<PlayniteImport.Game> theirs = [new() { Name = "Hades (beta)", Plugin = PlayniteImport.Steam, StoreId = "1145360", System = "pc_windows" }, new() { Name = "HADES II" }, new() { Name = "Tetris", System = "nintendo_gameboy" }, new() { Name = "Renamed", System = "nintendo_nes", Roms = [@"d:\NES\Tetris.nes"] }, new() { Name = "Tetris", System = "sega_genesis" }];
        Assert.Equal(["1", "2", "4", "3"], PlayniteImport.Match(theirs, ours).Select(x => x.To.Id));
    }
    [Fact] public void BringingInNeverLosesWhatIsHere()
    {
        var e = new Entry { PlaySeconds = 500, Notes = "mine", Lists = ["Couch"], Added = new(2025, 1, 1), Status = "Beaten" };
        PlayniteImport.Apply(e, new() { Played = 100, Count = 7, Notes = "theirs", Score = 80, Fav = true, Lists = ["Couch", "Old"], Status = "Playing", Added = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), Actions = [new() { Name = "Play", Play = true, Target = "a.exe" }, new() { Name = "Editor", Target = "b.exe" }] }, new Settings().Statuses);
        Assert.Equal(500, e.PlaySeconds); Assert.Equal(7, e.PlayCount); Assert.Equal("mine", e.Notes); Assert.Equal(80, e.Score); Assert.True(e.Favorite); Assert.Equal(["Couch", "Old"], e.Lists); Assert.Equal("Beaten", e.Status); Assert.True(e.Added.Year <= 2020); Assert.Equal("Editor", Assert.Single(e.Actions!).Name);
    }
    [Fact] public void SortsAnExtensionsChanges()
    {
        var r = Host.Changes(J("""{"fav":true,"genres":["RPG"],"tags":[],"about":"<b>x</b>","status":"Playing"}"""), new Settings());
        Assert.True(r.GetProperty("fav").GetBoolean()); Assert.Equal("Playing", r.GetProperty("status").GetString()); Assert.Equal("x", r.GetProperty("edits").GetProperty("about").GetString()); Assert.False(r.GetProperty("edits").TryGetProperty("tags", out _));
    }
    [Fact] public void ReadsFactsFromAnExtension()
    {
        var m = PlayniteHost.Read(J("""{"about":"<p>Hi</p>","features":["Single Player","Co-Operative"],"critic":0,"community":87,"links":[{"name":"a","url":"nope"},{"name":"b","url":"https://b.test"}]}"""), "IGDB")!;
        Assert.Equal("Hi", m.About); Assert.Equal("IGDB", m.From); Assert.Null(m.Critic); Assert.Equal(87, m.Community); Assert.Equal(["Single-player", "Co-op"], m.Features); Assert.Equal("b", Assert.Single(m.Links!).Name);
    }
    [Fact] public void ReadsGogOnlyWhenTheNameFits()
    {
        var j = J("""{"products":[{"title":"Theme Hospital 2"},{"title":"Theme Hospital™","releaseDate":"1997.03.31","genres":[{"name":"Simulation"}],"developers":["Bullfrog"],"reviewsRating":46,"screenshots":["https://i.test/a_{formatter}.jpg"],"storeLink":"https://www.gog.com/x"}]}""");
        var m = MetaService.ReadGog(j, "Theme Hospital")!; Assert.Equal("1997-03-31", m.Released); Assert.Equal(92, m.Community); Assert.Equal("https://i.test/a_1600.jpg", m.Hero); Assert.Equal(["Simulation"], m.Genres); Assert.Null(MetaService.ReadGog(j, "Theme Park"));
    }
    [Theory] [InlineData(11, "1995-03-11")] [InlineData(10, "1995-03")] [InlineData(9, "1995")] [InlineData(8, null)]
    public void ReadsWikidataDates(int precision, string? day) => Assert.Equal(day, MetaService.Day(J($$"""{"time":"+1995-03-11T00:00:00Z","precision":{{precision}}}""")));
    [Theory] [InlineData("role-playing video game", "RPG")] [InlineData("platform game", "Platformer")] [InlineData("survival horror", "Survival horror")]
    public void UsesOneWordPerGenre(string theirs, string ours) => Assert.Equal(ours, MetaService.Kindly(theirs));
}
