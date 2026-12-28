using System.IO;
using System.IO.Compression;
using System.Text;
using Marquee.Library;
using Marquee.Shell;
using Marquee.Store;
using Xunit;

public class TitleTests
{
    [Theory]
    [InlineData("Legend of Zelda, The - A Link to the Past (USA)", "The Legend of Zelda - A Link to the Past")]
    [InlineData("Chrono Trigger (USA) [!]", "Chrono Trigger")]
    public void Cleans_rom_names(string stem, string want) => Assert.Equal(want, Titles.Clean(stem));

    [Theory]
    [InlineData("Final Fantasy VII", "Final Fantasy 7")]
    [InlineData("The Adventures of Batman & Robin", "Adventures of Batman & Robin, The (USA)")]
    public void Same_game_same_key(string a, string b) => Assert.Equal(Titles.Key(a), Titles.Key(b));

    [Fact] public void Different_numbers_are_different_games() => Assert.NotEqual(Titles.Key("Mega Man 2"), Titles.Key("Mega Man 3"));

    [Theory]
    [InlineData("Final Fantasy IX (USA) (Disc 3)", 3)]
    [InlineData("Final Fantasy IX (USA)", null)]
    public void Finds_discs(string s, int? n) => Assert.Equal(n, Titles.DiscNumber(s));

    [Fact] public void Prefers_retail_over_prototypes() => Assert.True(Titles.Preference("Star Fox 2 (USA)") > Titles.Preference("Star Fox 2 (Beta)"));
}

public class SteamShortcutTests
{
    const string Exe = @"C:\Apps\Marquee\Marquee.exe";
    static int Count(byte[] hay, string s) { var n = 0; var b = Encoding.UTF8.GetBytes(s); for (var i = 0; i <= hay.Length - b.Length; i++) if (hay.AsSpan(i, b.Length).SequenceEqual(b)) n++; return n; }

    [Fact]
    public void Creates_a_file_from_nothing()
    {
        var f = SteamBridge.Append(null, Exe, "Marquee Game")!;
        Assert.Equal(0, f[0]); Assert.Equal((byte)8, f[^1]); Assert.Equal(1, Count(f, "--run-pending"));
    }
    [Fact]
    public void Keeps_every_existing_byte()
    {
        var one = SteamBridge.Append(null, @"C:\Other.exe", "Other")!; var two = SteamBridge.Append(one, Exe, "Marquee Game")!;
        Assert.Equal(one[..^2], two[..(one.Length - 2)]); Assert.Equal(1, Count(two, "\0" + "1\0" + "\u0002appid"));
    }
    [Theory]
    [InlineData("not a shortcuts file at all")]
    [InlineData("")]
    public void Refuses_files_it_does_not_understand(string s) => Assert.Null(SteamBridge.Append(Encoding.ASCII.GetBytes(s), Exe, "x"));
    [Fact] public void App_ids_have_the_high_bit() => Assert.True((SteamBridge.AppId(Exe, "Marquee Game") & 0x80000000) != 0);
}

public class DownloadTests
{
    static Asset A(string n) => new(n, "https://example.test/" + n, 1000, null);
    [Fact] public void Picks_the_portable_64_bit_windows_build() => Assert.Equal("app-win-x64.zip", StoreService.Choose([A("app-linux-x64.tar.gz"), A("app-win-arm64.zip"), A("app-win-x86.zip"), A("app-win-x64.zip"), A("app-win-x64-setup.exe"), A("app-macos.zip")], null)!.Name);
    [Fact] public void Returns_nothing_without_a_windows_build() => Assert.Null(StoreService.Choose([A("app-linux.zip"), A("source.zip"), A("app.dmg")], null));

    [Fact]
    public void Archives_cannot_write_outside_their_folder()
    {
        var root = Directory.CreateTempSubdirectory("marquee-test"); var dest = root.CreateSubdirectory("dest").FullName; var zip = Path.Combine(root.FullName, "evil.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) { using (var w = new StreamWriter(z.CreateEntry("../escaped.txt").Open())) w.Write("x"); using (var w = new StreamWriter(z.CreateEntry("fine.txt").Open())) w.Write("x"); }
        try { StoreService.Extract(zip, dest, CancellationToken.None); } catch (IOException) { }
        Assert.False(File.Exists(Path.Combine(root.FullName, "escaped.txt")));
        root.Delete(true);
    }
}

public class LaunchTests
{
    [Fact] public void Fills_emulator_arguments() => Assert.Equal("""-L core.dll "D:\roms\Game (USA).sfc" Game (USA)""", Launcher.Fill("""-L core.dll "{ImagePath}" {ImageNameNoExt}""", @"D:\roms\Game (USA).sfc"));
}

public class BrowserTests
{
    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("localhost:8080", "http://localhost:8080/")]
    [InlineData("best racing games", "https://duckduckgo.com/?q=best%20racing%20games")]
    [InlineData("javascript:alert(1)", "https://duckduckgo.com/?q=javascript%3Aalert%281%29")]
    public void Understands_what_was_typed(string typed, string url) => Assert.Equal(url, BrowserWindow.Resolve(typed));
}
