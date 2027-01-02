using System.IO;
using Summa.Store;
using Xunit;

namespace Summa.Tests;

public sealed class DownloadTests
{
    static string Acf(long flags, long done = 0, long total = 0, string name = "Super Hexagon") => $"\"AppState\"\n{{\n\t\"appid\"\t\t\"221640\"\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"BytesToDownload\"\t\t\"{total}\"\n\t\"BytesDownloaded\"\t\t\"{done}\"\n}}";

    [Theory]
    [InlineData(1026, 50, 200, "downloading", true)]      // started
    [InlineData(1026 | 1 << 20, 50, 200, "downloading", true)]
    [InlineData(1026 | 512, 50, 200, "paused", true)]
    [InlineData(1026, 200, 200, "installing", true)]      // everything is here, now being put in place
    [InlineData(2, 0, 200, "queued", true)]
    [InlineData(1030, 50, 200, "downloading", false)]     // an update to a game that already plays
    public void SteamDownload(long flags, long done, long total, string stage, bool fresh)
    {
        var l = Downloads.SteamLoad(Acf(flags, done, total), true)!.Value;
        Assert.Equal(("steam:221640", "Super Hexagon", stage, done, total, fresh), (l.Key, l.Name, l.Stage, l.Done, l.Total, l.Fresh));
    }
    [Theory] [InlineData(4)] [InlineData(6)] [InlineData(0)] public void SteamHasNothingToDo(long flags) => Assert.Null(Downloads.SteamLoad(Acf(flags, 0, flags == 0 ? 0 : 200), true));
    [Theory] [InlineData(4, true)] [InlineData(6, true)] [InlineData(68, false)] [InlineData(2, false)] public void SharedFilesAloneAreNotAnInstalledGame(long flags, bool here) => Assert.Equal(here, Summa.Library.Stores.Installed(flags));
    [Fact] public void SteamsOwnPartsAreLeftOut() => Assert.Null(Downloads.SteamLoad(Acf(1026, 1, 2, "Steamworks Common Redistributables"), true));
    [Theory]
    [InlineData("App update changed : Running Update,Downloading,Staging,", "downloading")]
    [InlineData("App update changed : Running Update,Downloading,Staging,|update canceled : Disabled (Suspended)|App update changed : Running Update,Stopping,|App update changed : None|state changed : Update Required,Fully Installed,Update Queued,Update Started, (Suspended)|scheduler finished : staying in schedule (result Suspended, state 0x4ae)", "paused")]
    [InlineData("state changed : Update Required,Update Started, (Suspended)|state changed : Update Required,Update Queued,Update Running,Update Started,", "downloading")]
    [InlineData("App update changed : None|state changed : Update Required,Update Queued,Update Started,", "queued")]
    public void SteamsDiaryKnowsWhetherItIsPaused(string lines, string stage)
    {
        var log = new Dictionary<string, Downloads.Pace>(); foreach (var line in lines.Split('|')) Downloads.ReadLog($"[2026-12-31 17:07:44] AppID 620 {line}\n", log); var id = log.Values.Single();
        foreach (var flags in new[] { 1026, 1026 + 512, 1030 }) { var acf = Acf(flags, 1, 200); log = new() { [System.Text.RegularExpressions.Regex.Match(acf, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value] = id }; Assert.Equal(stage, Downloads.SteamLoad(acf, true, log)!.Value.Stage); }
    }
    [Fact] public void NothingMovesWhileSteamIsClosed() => Assert.Equal("paused", Downloads.SteamLoad(Acf(1026, 1, 2), false)!.Value.Stage);

    [Theory] [InlineData("2000000", "500000", 500000)] [InlineData("2000000", "25", 500000)] [InlineData("2000000", "0", 0)]
    public void GogProgressIsBytesOrAPercentage(string size, string at, long done) => Assert.Equal((done, 2000000), Downloads.GogLoad(new() { ["productId"] = "1", ["gameName"] = "A", ["downloadSize"] = size, ["downloadProgress"] = at }, true) is { } l ? (l.Done, l.Total) : default);

    [Theory] [InlineData("true", true)] [InlineData("false", false)]
    public void EpicMarksWhatIsnTComplete(string incomplete, bool listed) => Assert.Equal(listed, Downloads.EpicLoad($"{{\"bIsIncompleteInstall\":{incomplete},\"AppName\":\"x\",\"DisplayName\":\"A Game\"}}", true) != null);
    [Fact] public void EpicFileHalfWritten() => Assert.Null(Downloads.EpicLoad("{\"bIsIncomp", true));

    [Fact]
    public void MessagesSurviveARestart()
    {
        var f = Path.Combine(Directory.CreateTempSubdirectory("notes").FullName, "notes.json");
        try
        {
            var n = new Notes(f); n.Add(new(DateTime.Now, "One")); n.Add(new(DateTime.Now, "Two", "why", "update")); n.Read(); n.Add(new(DateTime.Now, "Three", Id: "abc"));
            var back = new Notes(f).All; Assert.Equal(["Three", "Two", "One"], back.Select(x => x.Title)); Assert.Equal([false, true, true], back.Select(x => x.Read)); Assert.Equal("abc", back[0].Id);
            n.Add(new(DateTime.Now, "Two", "why", "update")); Assert.True(n.All[0].Read);     // the same update again
            n.Add(new(DateTime.Now, "Two", "more", "update")); Assert.False(n.All[0].Read);   // there's more to it now
            n.Add(new(DateTime.Now, "One")); Assert.False(n.All[0].Read); Assert.Equal(3, n.All.Length);
            n.Drop(x => x.Title == "One"); Assert.Equal(2, new Notes(f).All.Length); for (var i = 0; i < 60; i++) n.Add(new(DateTime.Now, "n" + i)); Assert.Equal(40, n.All.Length);
        }
        finally { Directory.Delete(Path.GetDirectoryName(f)!, true); }
    }
}
