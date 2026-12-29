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
