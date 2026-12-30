using Universal.Core;
using System.IO;
using System.IO.Compression;
using System.Text;
using Universal.Library;
using Universal.Shell;
using Universal.Store;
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
    const string Exe = @"C:\Apps\Universal\Universal.exe";
    static int Count(byte[] hay, string s) { var n = 0; var b = Encoding.UTF8.GetBytes(s); for (var i = 0; i <= hay.Length - b.Length; i++) if (hay.AsSpan(i, b.Length).SequenceEqual(b)) n++; return n; }

    [Fact]
    public void Creates_a_file_from_nothing()
    {
        var f = SteamBridge.Append(null, Exe, "Universal Game")!;
        Assert.Equal(0, f[0]); Assert.Equal((byte)8, f[^1]); Assert.Equal(1, Count(f, "--run-pending"));
    }
    [Fact]
    public void Keeps_every_existing_byte()
    {
        var one = SteamBridge.Append(null, @"C:\Other.exe", "Other")!; var two = SteamBridge.Append(one, Exe, "Universal Game")!;
        Assert.Equal(one[..^2], two[..(one.Length - 2)]); Assert.Equal(1, Count(two, "\0" + "1\0" + "\u0002appid"));
    }
    [Theory]
    [InlineData("not a shortcuts file at all")]
    [InlineData("")]
    public void Refuses_files_it_does_not_understand(string s) => Assert.Null(SteamBridge.Append(Encoding.ASCII.GetBytes(s), Exe, "x"));
    /// <summary>Set UNIVERSAL_SHORTCUTS to a copy of a real shortcuts.vdf to run this against it.</summary>
    [Fact]
    public void Result_reads_back_as_valid_vdf()
    {
        var old = Environment.GetEnvironmentVariable("UNIVERSAL_SHORTCUTS") is { Length: > 0 } f ? File.ReadAllBytes(f) : SteamBridge.Append(null, @"C:\Other.exe", "Other")!;
        var before = Vdf(old); var after = Vdf(SteamBridge.Append(old, Exe, "Universal Game")!);
        Assert.Equal(before.Count + 1, after.Count); Assert.Equal(before, after[..before.Count]);
        Assert.Contains($"exe=\"{Exe}\"", after[^1], StringComparison.OrdinalIgnoreCase); Assert.Contains($"LaunchOptions={Paths.DataArg}--run-pending", after[^1]);
    }
    static List<string> Vdf(byte[] d)
    {
        var i = 0; string S() { var e = Array.IndexOf(d, (byte)0, i); var r = Encoding.UTF8.GetString(d, i, e - i); i = e + 1; return r; }
        string Map() { var sb = new StringBuilder("{"); for (; ; ) { var t = d[i++]; if (t == 8) return sb.Append('}').ToString(); var k = S(); sb.Append(k).Append('=').Append(t switch { 0 => Map(), 1 => S(), 2 => Int(), _ => throw new InvalidDataException("type " + t) }).Append(';'); } }
        string Int() { var v = BitConverter.ToUInt32(d, i); i += 4; return v.ToString(); }
        Assert.Equal(0, d[i++]); Assert.Equal("shortcuts", S(), ignoreCase: true); var list = new List<string>();
        while (d[i] != 8) { Assert.Equal(0, d[i++]); S(); list.Add(Map()); }
        Assert.Equal(d.Length, i + 2); return list;
    }
    [Fact] public void App_ids_have_the_high_bit() => Assert.True((SteamBridge.AppId(Exe, "Universal Game") & 0x80000000) != 0);
}

public class DownloadTests
{
    static Asset A(string n) => new(n, "https://example.test/" + n, 1000, null);
    [Fact] public void Picks_the_portable_64_bit_windows_build() => Assert.Equal("app-win-x64.zip", StoreService.Choose([A("app-linux-x64.tar.gz"), A("app-win-arm64.zip"), A("app-win-x86.zip"), A("app-win-x64.zip"), A("app-win-x64-setup.exe"), A("app-macos.zip")], null)!.Name);
    [Fact] public void Returns_nothing_without_a_windows_build() => Assert.Null(StoreService.Choose([A("app-linux.zip"), A("source.zip"), A("app.dmg")], null));

    [Fact]
    public void Archives_cannot_write_outside_their_folder()
    {
        var root = Directory.CreateTempSubdirectory("universal-test"); var dest = root.CreateSubdirectory("dest").FullName; var zip = Path.Combine(root.FullName, "evil.zip");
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

public class PolicyTests
{
    [Theory]
    [InlineData("eden-emulator/Releases", "Eden, a Nintendo Switch emulator")]
    [InlineData("eden-emu/eden", null)]
    [InlineData("someone/yuzu-mirror", null)]
    [InlineData("someone/Ryujinx", "backup")]
    [InlineData("Kenji-NX/Releases", null)]
    [InlineData("someone/tool", "Gets prod.keys from your console")]
    [InlineData("someone/thing", "Experimental emulator for the Nintendo Switch")]
    [InlineData("chiyuki0325/RyujinxCN", "translation patch")]
    [InlineData("someone/panning", "Mouse panning for Ryujinx")]
    [InlineData("shchmue/Lockpick_RCM", null)]
    public void Store_refuses_switch_emulators_and_key_tools(string repo, string? about) => Assert.True(Policy.Blocks(repo, about));

    [Theory]
    [InlineData("libretro/RetroArch", "Cross-platform frontend for the libretro API, also on Nintendo Switch")]
    [InlineData("PCSX2/pcsx2", "PCSX2 - The Playstation 2 Emulator")]
    [InlineData("someone/eden", "A gardening game")]
    [InlineData("someone/citronella", "Lamp simulator")]
    public void Store_leaves_everything_else_alone(string repo, string? about) => Assert.False(Policy.Blocks(repo, about));

    static string Data(string f) { var d = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(d, "data", f))) d = Path.GetDirectoryName(d.TrimEnd('\\'))!; return File.ReadAllText(Path.Combine(d, "data", f)); }

    [Fact]
    public void No_shipped_data_offers_or_links_a_switch_emulator()
    {
        using var cat = System.Text.Json.JsonDocument.Parse(Data("catalog.json"));
        foreach (var i in cat.RootElement.EnumerateArray())
        {
            Assert.False(Policy.Blocks(i.GetProperty("repo").GetString()!, i.GetProperty("about").GetString()));
            if (i.TryGetProperty("systems", out var s)) Assert.DoesNotContain(s.EnumerateArray(), x => x.GetString() == "nintendo_switch");
        }
        using var emu = System.Text.Json.JsonDocument.Parse(Data("emulators.json")); var seen = 0;
        foreach (var e in emu.RootElement.EnumerateArray().Where(e => e.GetProperty("profiles").EnumerateArray().Any(p => p.GetProperty("systems").EnumerateArray().Any(x => x.GetString() == "nintendo_switch"))))
        { seen++; Assert.Equal(System.Text.Json.JsonValueKind.Null, e.GetProperty("website").ValueKind); Assert.DoesNotContain(e.GetProperty("id").GetString(), Universal.Emulation.Backends.Supported); }
        Assert.True(seen > 0);
    }
}

public class BackendTests
{
    [Fact]
    public void Core_info_lists_firmware_and_checksums()
    {
        var c = Universal.Emulation.CoreInfo.Parse("firmware_count = 2\nfirmware0_path = \"sega_101.bin\"\nfirmware0_opt = \"false\"\nfirmware1_path = \"dc/boot.bin\"\nfirmware1_opt = \"true\"\nnotes = \"(!) sega_101.bin (md5): 85EC9ca47d8f6807718151cbcca8b964|x\"\n");
        Assert.Equal([("sega_101.bin", false), ("dc/boot.bin", true)], c.Firmware);
        Assert.Equal("85ec9ca47d8f6807718151cbcca8b964", c.Md5["SEGA_101.BIN"]);
    }
    [Theory]
    [InlineData("Game (USA).state", "Game (USA)", 0)]
    [InlineData("Game.state12", "Game", 12)]
    [InlineData("Game.state.auto", "Game", -1)]
    [InlineData("Game.state3.png", null, 0)]
    public void Reads_state_names(string f, string? stem, int slot) => Assert.Equal((stem, slot), Universal.Emulation.Backends.ParseState(f));

    [Fact] public void Crc_matches_the_standard_check_value() => Assert.Equal(0xCBF43926u, Universal.Core.Util.Crc32("123456789"u8));
    [Fact] public void Finds_a_core_checksum() => Assert.Equal(0xabcdef01u, Universal.Emulation.Backends.CrcFor("2026-01-01 00000001 a_libretro.dll.zip\n2026-01-01 abcdef01 b_libretro.dll.zip\n", "b_libretro.dll.zip"));

    [Fact]
    public void Generated_config_opens_no_network_port()
    {
        var c = Universal.Emulation.Backends.RetroArchConfig(@"C:\a", @"C:\b", @"C:\c", true, false);
        Assert.Contains("network_cmd_enable = \"false\"", c); Assert.Contains("network_remote_enable = \"false\"", c); Assert.Contains("savefile_directory = \"C:/a\"", c); Assert.Contains("savestate_auto_load = \"false\"", c);
    }
    [Fact]
    public void RetroArch_keeps_its_own_menu_closed()
    {
        var c = Universal.Emulation.Backends.RetroArchConfig(@"C:\a", @"C:\b", @"C:\c", true, false); Assert.Contains("input_menu_toggle = \"nul\"", c); Assert.Contains("input_menu_toggle_gamepad_combo = \"0\"", c);
        Assert.DoesNotContain(Universal.Emulation.Backends.Commands("retroarch"), k => k.Id == "menu");
    }
    [Fact]
    public void One_games_picture_wins_over_all_games()
    {
        var o = Universal.Emulation.RetroOptions.Merge(new() { ["shape"] = "full", ["speed"] = "3" }, new() { ["shape"] = "tv", ["look"] = "nonsense" });
        Assert.Equal("tv", o["shape"]); Assert.Equal("3", o["speed"]); Assert.Equal("plain", o["look"]);
        var l = Universal.Emulation.RetroOptions.Lines(o, false).ToDictionary(x => x.Item1, x => x.Item2); Assert.Equal("0", l["aspect_ratio_index"]); Assert.Equal("3.0", l["fastforward_ratio"]); Assert.Equal("false", l["run_ahead_enabled"]);
    }
    [Theory]
    [InlineData(@"C:\Program Files\Epic Games\Launcher\EpicGamesLauncher.exe", "epic")] [InlineData(@"C:\Program Files\Rockstar Games\Launcher\Launcher.exe", "rockstar")] [InlineData(@"C:\Games\Some Game\Launcher.exe", null)] [InlineData("steamwebhelper.exe", "steam")]
    public void Knows_store_windows(string exe, string? store) => Assert.Equal(store, Universal.Library.Around.StoreOf(exe));
    [Theory] [InlineData(1, .8, 1)] [InlineData(1, 1, 1)] [InlineData(1, 1.2, 1.5)] [InlineData(0, 1.2, 1.2)] [InlineData(2, .8, .8)]
    public void Chosen_sizes_stay_what_they_were(int look, double was, double now) => Assert.Equal(now, new Universal.Core.Settings { Look = look, TextSize = was }.Refresh().TextSize, 3);
    [Fact]
    public void Ini_edits_keep_everything_else()
    {
        var i = new Universal.Emulation.Ini("[UI]\nTheme = dark\nA = 1\n\n[Pad1]\nCross = x\n"); i.Set("UI", "A", "2"); i.Set("UI", "B", "3"); i.Set("New", "K", "v");
        Assert.Equal("[UI]\nTheme = dark\nA = 2\nB = 3\n\n[Pad1]\nCross = x\n\n[New]\nK = v\n", i.ToString()); Assert.True(i.Has("Pad1", "Cross"));
    }
}

public class BiosSearchTests
{
    [Fact]
    public void Never_looks_inside_switch_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), "universal-" + Guid.NewGuid().ToString("n"), "bios");
        try
        {
            foreach (var f in new[] { "scph1001.bin", @"dc\boot.bin", @"switch\a.bin", @"Switch\firmware\b.bin", @"yuzu\keys\c.bin", @"ryujinx-1.1\d.bin", @"eden\e.bin", @"citron\f.bin", @"other\keys\g.bin", "prod.keys", "h.nca" })
            { var p = Path.Combine(root, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, ""); }
            Assert.Equal(["boot.bin", "scph1001.bin"], Universal.Emulation.Backends.BiosFiles(root).Select(Path.GetFileName).Order());
        }
        finally { Directory.Delete(Path.GetDirectoryName(root)!, true); }
    }
}

public class ExcludedFolderTests
{
    [Fact]
    public void A_folder_left_out_stays_out_even_when_the_search_starts_there()
    {
        var root = Directory.CreateTempSubdirectory("universal-ex").FullName; var hidden = Directory.CreateDirectory(Path.Combine(root, "Hidden", "sub")).FullName; var shown = Directory.CreateDirectory(Path.Combine(root, "Hidden2")).FullName;
        try
        {
            foreach (var d in new[] { hidden, shown }) File.WriteAllBytes(Path.Combine(d, "app.exe"), new byte[50_000]);
            var scanner = new Universal.Library.DiskScanner([], [], new(), new() { ExcludedFolders = [Path.Combine(root, "hidden")] });
            scanner.Walk([Path.Combine(root, "Hidden"), hidden, shown], [], TestContext.Current.CancellationToken); Assert.Equal(1, scanner.Folders);
        }
        finally { Directory.Delete(root, true); }
    }
}
