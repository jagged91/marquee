using Xunit;
using Summa.Core;
using Summa.Library;

namespace Summa.Tests;

public class SetupTests
{
    static Entry E(string source, string name, string? dir = null, string kind = Kind.Game) => new() { Id = source + name, Name = name, Source = source, Kind = kind, InstallDir = dir, Launch = new() { Type = "exe", Target = (dir ?? @"C:\Other") + @"\run.exe" } };

    [Fact]
    public void A_store_that_is_off_takes_its_games_and_their_shortcuts_with_it()
    {
        List<Entry> all = [E("epic", "One", @"D:\Epic\One"), E("steam", "Two", @"D:\Steam\Two"), E("startmenu", "One", @"D:\Epic\One"), E("startmenu", "Mine", @"D:\Mine"), E("epic", "Epic Games Launcher", @"D:\Epic\Launcher", Kind.Launcher)];
        var skip = LibraryService.LeaveOut(all, ["epic"]);
        Assert.Equal([@"D:\Epic\One"], skip); Assert.Equal(["Two", "Mine", "Epic Games Launcher"], all.Select(e => e.Name));
    }
    [Fact]
    public void Nothing_is_left_out_when_every_store_is_on() { List<Entry> all = [E("epic", "One", @"D:\One")]; Assert.Empty(LibraryService.LeaveOut(all, [])); Assert.Single(all); }
    [Fact]
    public void Turning_a_store_off_and_on_again_keeps_play_time()
    {
        var s = new Settings(); var l = new LibraryService(s); l.Merge([E("epic", "One")], _ => false); l.Update("epicOne", e => { e.PlaySeconds = 90; });
        s.StoresOff = ["epic"]; Assert.True(l.Off("epic")); l.Merge([], e => e.Source != "epic"); Assert.Empty(l.All); s.StoresOff = []; l.Merge([E("epic", "One")], _ => true); Assert.Equal(90, l.Get("epicOne")!.PlaySeconds);
    }
    [Fact]
    public void Settings_from_before_the_wizard_count_as_set_up()
    {
        var s = Json.Read<Settings>("""{"welcomeDone":true}""")!; Assert.True(s.WelcomeDone); Assert.Equal(0, s.SetupAt); Assert.Empty(s.StoresOff); Assert.Null(s.SetupPicks);
    }
}
