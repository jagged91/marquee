using Universal.Input;
using Universal.Shell;
using Xunit;

namespace Universal.Tests;

public class ConflictTests
{
    static string Ids(string vdf, bool big = false) => string.Join(",", Conflicts.Steam(vdf, big).Select(c => c.Id));
    [Fact] public void SteamSettingsThatAreOnAreFound() => Assert.Equal("steam-focus,steam-chord,steam-bigpicture", Ids("\"system\"\n{\n\t\"Controller_CheckGuideButton\"\t\t\"1\"\n\t\"SteamController_Enable_Chord\"\t\t\"1\"\n}", true));
    [Fact] public void SettingsThatAreOffAreNot() => Assert.Equal("", Ids("\"Controller_CheckGuideButton\"\t\t\"0\"\n\"SteamController_Enable_Chord\"\t\t\"0\""));
    [Fact] public void SettingsNeverTouchedCountAsOn() => Assert.Equal("steam-focus", Ids("\"SteamController_Enable_Chord\"\t\t\"0\""));

    static (int Home, string Chords) Press(params (Btn B, int Ticks)[] steps)
    {
        var r = new Router(); var home = 0; var chords = ""; r.Home += () => home++; r.Chord += b => chords += b;
        foreach (var (b, n) in steps) for (var i = 0; i < n; i++) r.Tick(new(b, 0, 0, 0, 0, 0, 0), 0.01);
        return (home, chords);
    }
    [Fact] public void AShortPressOfHomeCountsOnce() => Assert.Equal((1, ""), Press((Btn.Guide, 8), (0, 5)));
    [Fact] public void ALongPressDoesTheSame() => Assert.Equal((1, ""), Press((Btn.Guide, 200), (0, 5)));
    [Fact] public void AShortcutWithHomeIsNotAPress() => Assert.Equal((0, "RB"), Press((Btn.Guide, 5), (Btn.Guide | Btn.RB, 5), (Btn.Guide, 5), (0, 5)));
}

public class SteadyTests
{
    static int Presses(params (Btn B, double Ms)[] steps)
    {
        var s = new Steady(); var r = new Router(); var n = 0; r.Home += () => n++; r.UiButton += (_, _) => n++; var t = 0.0;
        foreach (var (b, ms) in steps) for (var end = t + ms / 1000; t < end; t += 0.007) r.Tick(new(s.Next(b, t), 0, 0, 0, 0, 0, 0), 0.007);
        return n;
    }
    [Theory] [InlineData((int)Btn.A)] [InlineData((int)Btn.Guide)] [InlineData((int)Btn.Down)]
    public void AButtonThatFluttersIsPressedOnce(int b) => Assert.Equal(1, Presses((0, 50), ((Btn)b, 60), (0, 14), ((Btn)b, 40), (0, 200)));
    [Fact] public void QuickTapsStillCountOneByOne() => Assert.Equal(3, Presses((Btn.A, 50), (0, 50), (Btn.A, 50), (0, 50), (Btn.A, 50), (0, 100)));
    [Fact]
    public void AStickHasToComeBackBeforeItCountsAgain()
    {
        Assert.Equal(Btn.SRight, Steady.Stick(0, 0.6f, 0.1f)); Assert.Equal(Btn.SRight, Steady.Stick(Btn.SRight, 0.5f, 0.1f)); Assert.Equal((Btn)0, Steady.Stick(Btn.SRight, 0.3f, 0.1f)); Assert.Equal((Btn)0, Steady.Stick(0, 0.5f, 0));
        Assert.Equal(Btn.SRight, Steady.Stick(Btn.SRight, 0.65f, 0.7f)); Assert.Equal(Btn.SDown, Steady.Stick(Btn.SRight, 0.5f, 0.9f)); Assert.Equal(Btn.SLeft, Steady.Stick(Btn.SRight, -0.9f, 0));
    }
}
