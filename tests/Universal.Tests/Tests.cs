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
        using var shop = System.Text.Json.JsonDocument.Parse(Data("store.json"));
        foreach (var i in cat.RootElement.EnumerateArray().Concat(shop.RootElement.GetProperty("items").EnumerateArray()))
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
    public void A_game_wins_over_its_console_and_the_console_over_all_games()
    {
        var o = Universal.Emulation.RetroOptions.Merge(new() { ["shape"] = "full", ["speed"] = "3", ["fps"] = "on" }, new() { ["shape"] = "tv", ["speed"] = "5" }, new() { ["shape"] = "wide" });
        Assert.Equal("wide", o["shape"]); Assert.Equal("5", o["speed"]); Assert.Equal("on", o["fps"]);
        var c = Universal.Emulation.ConsoleOptions.Chosen("mupen64plus_next", "nintendo_64", new() { ["detail"] = "4", ["wide"] = "on" }, new() { ["wide"] = "off", ["dead"] = "nonsense" }).ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal("1280x960", c["mupen64plus-43screensize"]); Assert.Equal("4:3", c["mupen64plus-aspect"]); Assert.Equal(3, c.Count);
        Assert.Empty(Universal.Emulation.ConsoleOptions.Chosen("mupen64plus_next", "nintendo_64", null, null)); Assert.Empty(Universal.Emulation.ConsoleOptions.Chosen("unknown", "nintendo_64", new() { ["detail"] = "4" }, null));
    }
    [Fact]
    public void Console_questions_are_sound()
    {
        foreach (var (core, list) in Universal.Emulation.ConsoleOptions.All)
        {
            Assert.Equal(list.Length, list.Select(t => t.Id).Distinct().Count());
            foreach (var t in list)
            {
                Assert.Contains(t.Choices, c => c.Id == t.Usual); Assert.Equal(t.Choices.Length, t.Choices.Select(c => c.Id).Distinct().Count()); Assert.False(Universal.Emulation.RetroOptions.All.ContainsKey(t.Id), core + " " + t.Id);
                if (t.Only != null) Assert.All(t.Only, s => Assert.Matches("^[a-z0-9_]+$", s));
            }
        }
        Assert.DoesNotContain(Universal.Emulation.ConsoleOptions.For("genesis_plus_gx", "sega_genesis"), t => t.Id == "ghost"); Assert.Contains(Universal.Emulation.ConsoleOptions.For("genesis_plus_gx", "sega_gamegear"), t => t.Id == "ghost");
        Assert.True(Universal.Emulation.ConsoleOptions.Valid("detail", "4")); Assert.True(Universal.Emulation.ConsoleOptions.Valid("shape", "tv")); Assert.False(Universal.Emulation.ConsoleOptions.Valid("detail", "nope")); Assert.False(Universal.Emulation.ConsoleOptions.Valid("other", "4"));
    }
    static string Here([System.Runtime.CompilerServices.CallerFilePath] string p = "") => p;
    [Fact]
    public void Every_console_phrase_is_translated()
    {
        var d = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
        var have = File.ReadLines(Path.Combine(d, "ui", "src", "words.txt")).Select(l => l.Split('|')[0]).ToHashSet();
        var say = Universal.Emulation.ConsoleOptions.All.Values.SelectMany(l => l).SelectMany(t => t.Choices.Select(c => c.Name).Append(t.Title).Append(t.Note ?? "")).Where(s => s.Any(char.IsLetter)).Distinct();
        Assert.Equal([], say.Where(s => !have.Contains(s)));
    }
    [Fact]
    public void A_core_keeps_the_options_nobody_chose()
    {
        var f = Universal.Emulation.ConsoleOptions.CoreFile("a = \"1\"\r\nb = \"x y\"\n", [("b", "2"), ("c", "+25%")]);
        Assert.Equal("a = \"1\"\nb = \"2\"\nc = \"+25%\"\n", f);
    }
    [Fact]
    public void Taking_a_choice_back_leaves_the_emulator_as_it_was()
    {
        const string text = "[EmuCore]\nOther = 1\n\n[EmuCore/GS]\nupscale_multiplier = 3\n"; var before = new Dictionary<string, string?>();
        List<(string, string)> chosen = [("EmuCore/GS|upscale_multiplier", "6"), ("EmuCore|EnableWideScreenPatches", "true")];
        var one = new Universal.Emulation.Ini(text); Universal.Emulation.ConsoleOptions.Write(one, chosen, before); Assert.Equal("6", one.Get("EmuCore/GS", "upscale_multiplier")); Assert.Equal("true", one.Get("EmuCore", "EnableWideScreenPatches"));
        var two = new Universal.Emulation.Ini(one.ToString()); Universal.Emulation.ConsoleOptions.Write(two, chosen, before); var three = new Universal.Emulation.Ini(two.ToString()); Universal.Emulation.ConsoleOptions.Write(three, [], before);
        Assert.Equal(new Universal.Emulation.Ini(text).ToString(), three.ToString()); Assert.Empty(before);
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

public class EditionTests
{
    static Entry Pc(string id, string name, string source = "steam", string? game = null) => new() { Id = id, Name = name, Kind = Kind.Game, Source = source, Game = game };
    static Entry Rom(string id, string name, string system) => new() { Id = id, Name = name, Kind = Kind.Rom, Source = "rom", System = system };
    static Entry Port(string id, string name) => new() { Id = id, Name = name, Kind = Kind.Port, Source = "recomp" };
    static readonly Dictionary<string, int> Launched = new() { ["nes"] = 1983, ["snes"] = 1990, ["gamecube"] = 2001, ["ps2"] = 2000, ["n64"] = 1996, ["nogame"] = 1990 };
    /// <summary>The groups, each as its ids in order. Years and what a PC version is of come from the second list.</summary>
    static string Groups(Entry[] l, params (string Id, Editions.Fact F)[] known)
    {
        var g = Editions.Group(l, e => known.FirstOrDefault(k => k.Id == e.Id).F ?? new(e.Name), s => Launched.TryGetValue(s, out var y) ? y : null);
        return string.Join(" ", l.Where(e => g.ContainsKey(e.Id)).GroupBy(e => g[e.Id]).Select(x => string.Concat(x.Select(e => e.Id).Order())).Order());
    }

    [Fact]
    public void Stores_consoles_and_pc_versions_of_a_game_are_one()
        => Assert.Equal("abcde", Groups([Pc("a", "TimeSplitters 2"), Pc("b", "TimeSplitters 2", "epic"), Rom("c", "TimeSplitters 2", "gamecube"), Rom("d", "Timesplitters II", "ps2"), Port("e", "Splitter Engine"), Pc("f", "TimeSplitters")],
            ("e", new("TimeSplitters 2", "gamecube")), ("c", new("TimeSplitters 2", null, 2002)), ("d", new("Timesplitters II", null, 2002)), ("a", new("TimeSplitters 2", null, 2003))));

    [Fact]
    public void The_same_name_years_apart_is_another_game()
    {
        Assert.Equal("", Groups([Pc("a", "Mad Max"), Rom("b", "Mad Max", "nes")], ("a", new("Mad Max", null, 2015)), ("b", new("Mad Max", null, 1990))));
        Assert.Equal("", Groups([Pc("a", "Mad Max"), Rom("b", "Mad Max", "nes")], ("a", new("Mad Max", null, 2015)))); // its console says enough
        Assert.Equal("ab", Groups([Pc("a", "Ocarina"), Rom("b", "Ocarina", "n64"), Port("c", "Listen")], ("b", new("Ocarina", null, 1998)), ("c", new("Ocarina", "newest"))));
        // A PC version goes to the game it was made from, not to the new one.
        Assert.Equal("bc", Groups([Pc("a", "DOOM"), Rom("b", "Doom", "snes"), Port("c", "Doom Recomp")], ("a", new("DOOM", null, 2016)), ("b", new("Doom", null, 1995)), ("c", new("Doom", "snes"))));
        Assert.Equal("ab", Groups([Pc("a", "resident evil 4 (2005)"), Rom("b", "Resident Evil 4", "gamecube"), Pc("c", "Resident Evil 4")], ("b", new("Resident Evil 4", null, 2005)), ("c", new("Resident Evil 4", null, 2023))));
    }

    [Fact]
    public void Edition_names_come_off_and_other_games_stay_other_games()
    {
        Assert.Equal("ab", Groups([Pc("a", "Control"), Pc("b", "Control Ultimate Edition", "epic")]));
        Assert.Equal("ab", Groups([Pc("a", "Grand Theft Auto V Legacy"), Pc("b", "Grand Theft Auto V Enhanced")]));
        Assert.Equal("ab", Groups([Pc("a", "Pillars of Eternity"), Pc("b", "Pillars of Eternity - Definitive Edition")]));
        Assert.Equal("", Groups([Pc("a", "Tomb Raider"), Pc("b", "Tomb Raider: Legacy"), Pc("c", "Mass Effect"), Pc("d", "Mass Effect Legendary Edition"), Pc("e", "Metro 2033"), Pc("f", "Metro 2033 Redux")]));
    }

    [Fact]
    public void The_player_has_the_last_word()
    {
        Assert.Equal("ab", Groups([Pc("a", "Zoop"), Rom("b", "Zoop", "snes"), new() { Id = "c", Name = "Zoop", Kind = Kind.Rom, System = "nes", Game = "own:c" }]));
        // Two joined by hand bring along whatever already belonged to them.
        Assert.Equal("abc", Groups([Pc("a", "Ecks", game: "with:1"), Pc("b", "Why", game: "with:1"), Pc("c", "Why", "gog")]));
        var e = Pc("a", "Zoop"); var fresh = Pc("a", "Zoop"); e.Game = Editions.Join(); e.Picked = new(2026, 1, 1); fresh.KeepUserData(e); Assert.Equal((e.Game, e.Picked), (fresh.Game, fresh.Picked));
    }

    [Fact]
    public void Favorites_go_to_the_game_and_settings_to_the_edition()
    {
        Assert.True(Editions.Shared("fav", true)); Assert.True(Editions.Shared("hidden", false)); Assert.False(Editions.Shared("hidden", true));
        foreach (var f in new[] { "retro", "emulator", "args", "version", "input", "borderless", "way" }) Assert.False(Editions.Shared(f, false));
    }
}
