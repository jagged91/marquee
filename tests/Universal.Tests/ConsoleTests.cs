using System.IO;
using System.Text.Json;
using Universal.Library;
using Universal.Shell;
using Xunit;

public class ConsoleTests
{
    [Theory] [InlineData("Baldur's Gate 3 2026-12-28 21-04-05.png", "Baldur's Gate 3")] [InlineData("Halo Infinite 12_28_2026 9_04_05 PM.mp4", "Halo Infinite")] [InlineData("Halo 2026-12-28 21-04.mp4", "Halo")] [InlineData("holiday.png", "holiday")]
    public void ACaptureKnowsItsGame(string file, string game) => Assert.Equal(game, Captures.GameOf(file));
    [Theory] [InlineData("..\\secret.png")] [InlineData("C:\\x.png")] [InlineData("a/b.png")] public void OnlyFilesInTheFolder(string name) => Assert.Throws<IOException>(() => Captures.Find(name));

    const string Steam = """[["friends",{"version":1}],["achievements",{"version":2,"data":{"nTotal":4,"nAchieved":2,"vecHighlight":[{"strID":"A","strName":"The End","strDescription":"Nap","bAchieved":true,"rtUnlocked":1755923546,"strImage":"https://steamloopback.host/clientassets/achievements/10/ce93fb28f7bbe32272e36856cf6cfb56dd32d399.jpg","flAchieved":54.5}],"vecUnachieved":[{"strID":"C","strName":"Later","bAchieved":false,"rtUnlocked":0,"strImage":"","flAchieved":9,"flCurrentProgress":3,"flMaxProgress":10}],"vecAchievedHidden":[{"strID":"B","strName":"Secret","bAchieved":true,"rtUnlocked":1755923999},{"strID":"A","strName":"The End","bAchieved":true}]}}]]""";
    [Fact] public void AchievementsComeNewestFirstAndOnlyOnce()
    {
        using var d = JsonDocument.Parse(Steam); var s = Trophies.Read("10", d.RootElement)!; Assert.Equal((4, 2), (s.Total, s.Got)); Assert.Equal(["Secret", "The End", "Later"], s.List.Select(o => o.Name)); Assert.Equal("https://shared.steamstatic.com/community_assets/images/apps/10/ce93fb28f7bbe32272e36856cf6cfb56dd32d399.jpg", s.List[1].Pic); Assert.Null(s.List[2].Pic); Assert.Equal((3d, 10d), (s.List[2].Done, s.List[2].Goal));
    }
    [Theory] [InlineData("[]")] [InlineData("{}")] [InlineData("[[\"achievements\",{\"version\":2}]]")] [InlineData("[[\"achievements\",{\"data\":{\"nTotal\":0}}]]")] public void GamesWithoutAnySayNothing(string json) { using var d = JsonDocument.Parse(json); Assert.Null(Trophies.Read("10", d.RootElement)); }
}
