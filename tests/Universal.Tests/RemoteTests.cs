using System.IO;
using System.Text.Json;
using Universal.Shell;
using Xunit;

public class RemoteTests
{
    static readonly Dictionary<string, string> Deck = new() { ["SUNSHINE_CLIENT_WIDTH"] = "1280", ["SUNSHINE_CLIENT_HEIGHT"] = "800", ["SUNSHINE_CLIENT_FPS"] = "90", ["SUNSHINE_CLIENT_NAME"] = "Couch deck\nstart evil" };
    static string? Env(string k) => Deck.GetValueOrDefault(k);

    [Fact] public void ADeviceAndItsGameArriveInOnePiece()
    {
        var c = RemotePlay.Command(["--stream", "on", "--start", "0123456789abcdef"], Env)!; Assert.DoesNotContain('\n', c);
        var (on, who) = RemotePlay.Read(c)!.Value; Assert.True(on); Assert.Equal(("0123456789abcdef", 1280, 800, 90, "Couch deck\nstart evil"), (who.Game, who.Width, who.Height, who.Fps, who.Name));
        var off = RemotePlay.Read(RemotePlay.Command(["--data", "x", "--stream", "off"], _ => null)!)!.Value; Assert.False(off.On); Assert.Null(off.Who.Game); Assert.Equal(0, off.Who.Width);
    }
    [Theory] [InlineData("--start", "0123456789abcdef")] [InlineData("--stream", "maybe")] [InlineData("--stream")] public void OtherStartsAreLeftAlone(params string[] args) => Assert.Null(RemotePlay.Command(args, Env));
    [Theory] [InlineData("start 0123456789abcdef")] [InlineData("stream on")] [InlineData("")] public void OtherCommandsAreLeftAlone(string c) => Assert.Null(RemotePlay.Read(c));
    [Fact] public void OddIdsNeverStartAnything() => Assert.Null(RemotePlay.Read(RemotePlay.Command(["--stream", "on", "--start", "..\\..\\x"], Env)!)!.Value.Who.Game);

    [Fact] public void EachDeviceGetsItsOwnScreenWhereTheHostCan()
    {
        var c = RemotePlay.Conf(@"C:\Data\remote", "Universal", 48489, true, true); Assert.Contains("virtual_display_mode = per_client", c); Assert.Contains("virtual_display_layout = exclusive", c); Assert.Contains("sunshine_name = Universal", c); Assert.Contains("file_apps = C:/Data/remote/apps.json", c); Assert.DoesNotContain("dd_configuration_option", c);
        Assert.Contains("extended_primary_isolated", RemotePlay.Conf("x", "U", 1, true, false)); var plain = RemotePlay.Conf("x", "U", 1, false, true); Assert.Contains("dd_configuration_option = ", plain); Assert.Contains("virtual_display_mode = disabled", plain);
        Assert.Contains("origin_web_ui_allowed = pc", plain); Assert.Contains("upnp = disabled", plain);
    }
    [Theory] [InlineData("59.940", 60)] [InlineData("90.000", 90)] [InlineData("90", 90)] [InlineData("0", 0)] [InlineData("NaN", 0)] public void OddRatesAreRounded(string fps, int want) => Assert.Equal(want, RemotePlay.Read(RemotePlay.Command(["--stream", "on"], k => k == "SUNSHINE_CLIENT_FPS" ? fps : null)!)!.Value.Who.Fps);
    [Theory] [InlineData("{\"perm\":50331648}", 50331648u)] [InlineData("{\"perm\":117448448}", null)] [InlineData("{\"perm\":119480064}", null)] [InlineData("{\"name\":\"x\"}", null)] public void OnlyDevicesThatCantPlayAreChanged(string device, uint? has) { using var d = JsonDocument.Parse(device); Assert.Equal(has, RemotePlay.Lacks(d.RootElement)); }
    [Fact] public void OnlyAScreenThatArrivesSwitchedOffIsWoken()
    {
        var k = new HashSet<uint>(); Assert.Empty(ScreenWaker.Asleep([], k)); Assert.Equal([257u], ScreenWaker.Asleep([(257, false), (257, false)], k)); Assert.Empty(ScreenWaker.Asleep([(257, false)], k)); // once only
        Assert.Empty(ScreenWaker.Asleep([(257, true)], k)); Assert.Empty(ScreenWaker.Asleep([(257, false)], k)); // on its way out
        Assert.Empty(ScreenWaker.Asleep([], k)); Assert.Equal([257u], ScreenWaker.Asleep([(257, false)], k)); Assert.Empty(ScreenWaker.Asleep([(258, true), (258, false)], new HashSet<uint>())); // gone and back; already on
    }
    [Fact] public void TheHostsNewestLogIsRead()
    {
        var d = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Null(RemotePlay.LogIn(d)); string Put(string n, int age) { var f = Path.Combine(d, n); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, "x"); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-age)); return f; }
            var plain = Put("host.log", 30); Assert.Equal(plain, RemotePlay.LogIn(d)); Put(@"logs\host-20261229-063000-001.log", 20); var newest = Put(@"logs\host-20261229-063933-445.log", 1); Put(@"logs\other.log", 0); Assert.Equal(newest, RemotePlay.LogIn(d));
        }
        finally { Directory.Delete(d, true); }
    }
    [Fact] public void AGameKeepsItsPlaceInMoonlight()
    {
        string J(string? id) => JsonSerializer.Serialize(RemotePlay.App("A", "a.png", id, true, @"C:\U\Universal.exe", "")); Assert.Equal(J("0123456789abcdef"), J("0123456789abcdef")); Assert.NotEqual(J(null), J("0123456789abcdef"));
        using var d = JsonDocument.Parse(J("0123456789abcdef")); var p = d.RootElement.GetProperty("prep-cmd")[0]; Assert.Equal("\"C:\\U\\Universal.exe\" --stream on --start 0123456789abcdef", p.GetProperty("do").GetString()); Assert.True(d.RootElement.GetProperty("virtual-display").GetBoolean());
    }
}
