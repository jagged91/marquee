using System.IO;
using Universal;
using Universal.Emulation;
using Universal.Input;
using Universal.Library;
using Universal.Store;
using Xunit;

/// <summary>Three controllers the way SDL listed them on a real PC: a PS4 pad first, then two Xbox pads. Player 1 has the last one.</summary>
public class PadTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "universal-pads-" + Guid.NewGuid().ToString("n")[..8]);
    static SeenPad Pad(int i, string name, string path, int player, string guid) => new(i, name, guid, path, "", 0, 0, player, "");
    static readonly SeenPad Ps4 = Pad(0, "PS4 Controller", @"\\?\HID#x", 2, "aa"), X0 = Pad(1, "Xbox 360 Controller", "XInput#0", 0, "bb"), X1 = Pad(2, "Xbox 360 Controller", "XInput#1", 1, "bb");
    static readonly List<SeenPad> Players = PadSetup.Order([Ps4, X0, X1], ["XInput#1", @"\\?\HID#x", "XInput#0"]);

    public PadTests() { Directory.CreateDirectory(Path.Combine(dir, "data")); }
    public void Dispose() => Directory.Delete(dir, true);
    string Put(string rel, string text) { var p = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
    PadSetup New() => new(Path.Combine(dir, "data"));
    string Exe(string n) => Path.Combine(dir, n);

    [Fact] public void Players_follow_universals_order() => Assert.Equal([X1, Ps4, X0], Players);
    [Fact] public void Unknown_controllers_go_last() => Assert.Equal([X0, Ps4, X1], PadSetup.Order([Ps4, X0, X1], ["XInput#0"]));
    [Fact] public void Pcsx2_numbers_follow_the_player_index() => Assert.Equal([1, 2, 0], PadSetup.Numbers(Players));
    [Fact] public void A_controller_without_a_number_gets_the_lowest_free_one() => Assert.Equal([0, 1], PadSetup.Numbers([X0, Ps4 with { Index = 5, PlayerIndex = -1 }]));

    [Fact]
    public void Retroarch_seats_everyone_and_leaves_the_rest_free()
    {
        var l = PadSetup.RetroArchLines(Players).ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal(["2", "0", "1", "3"], Enumerable.Range(1, 4).Select(i => l[$"input_player{i}_joypad_index"]));
    }
    [Fact]
    public void Retroarch_hotkeys_made_for_xinput_are_renumbered()
    {
        var l = PadSetup.Keep(PadSetup.RetroArchLines(Players), new("input_enable_hotkey_btn = \"7\"\ninput_state_slot_increase_btn = \"h0right\"\ninput_player1_l_y_minus_axis = \"+1\"\ninput_player9_a_btn = \"3\"\ninput_player1_b_btn = \"nul\""), true).ToDictionary(x => x.Key, x => x.Value);
        Assert.Equal(("4", "14", "-1", "0"), (l["input_enable_hotkey_btn"], l["input_state_slot_increase_btn"], l["input_player1_l_y_minus_axis"], l["input_player1_b_btn"])); Assert.False(l.ContainsKey("input_player9_a_btn"));
    }
    [Fact]
    public void An_unusual_retroarch_driver_is_left_alone()
    {
        Put("retroarch.cfg", "input_joypad_driver = \"dinput\"\n"); Assert.Equal("", New().Apply("retroarch", Exe("retroarch.exe"), false, Players));
    }

    [Fact]
    public void Line_endings_and_byte_order_mark_survive()
    {
        Put("portable.txt", ""); var ini = Put(@"inis\PCSX2.ini", ""); File.WriteAllText(ini, Ps2.TrimEnd().Replace("\n", "\r\n") + "\r\n", new System.Text.UTF8Encoding(true)); var was = File.ReadAllBytes(ini);
        var s = New(); s.Apply("pcsx2", Exe("pcsx2-qt.exe"), false, Players); Assert.NotEqual(was, File.ReadAllBytes(ini)); s.Restore(); Assert.Equal(was, File.ReadAllBytes(ini));
    }

    const string Ps2 = "[UI]\nTheme = dark\n\n[Pad1]\nType = DualShock2\nCross = SDL-0/FaceEast\nCross = Keyboard/X\n\n[Pad2]\nType = None\n";
    [Fact]
    public void Only_the_controller_number_changes_and_it_goes_back()
    {
        Put("portable.txt", ""); var ini = Put(@"inis\PCSX2.ini", Ps2); var s = New(); s.Apply("pcsx2", Exe("pcsx2-qt.exe"), false, Players);
        var now = new Ini(File.ReadAllText(ini)); Assert.Equal(["SDL-1/FaceEast", "Keyboard/X"], now.Lines("Pad1").Where(l => l.Key == "Cross").Select(l => l.Value));
        Assert.Equal(("SDL-2/FaceSouth", "DualShock2"), (now.Get("Pad2", "Cross"), now.Get("Pad2", "Type")));
        New().Restore(Exe("pcsx2-qt.exe")); // a different instance, as after a crash
        var after = new Ini(File.ReadAllText(ini)); Assert.Equal(new Ini(Ps2).Lines("Pad1"), after.Lines("Pad1")); Assert.Equal([("Type", "None")], after.Lines("Pad2"));
    }
    [Fact]
    public void Starting_twice_still_restores_the_original()
    {
        Put("portable.txt", ""); var ini = Put(@"inis\PCSX2.ini", Ps2); var s = New(); s.Apply("pcsx2", Exe("pcsx2-qt.exe"), false, Players); s.Apply("pcsx2", Exe("pcsx2-qt.exe"), false, [Ps4, X1]); s.Restore();
        Assert.Equal(new Ini(Ps2).Lines("Pad1"), new Ini(File.ReadAllText(ini)).Lines("Pad1"));
    }
    [Fact]
    public void A_line_the_player_changed_meanwhile_stays()
    {
        Put("portable.txt", ""); var ini = Put(@"inis\PCSX2.ini", Ps2); var s = New(); s.Apply("pcsx2", Exe("pcsx2-qt.exe"), false, Players);
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("SDL-1/FaceEast", "SDL-1/FaceNorth")); s.Restore(); Assert.Contains("Cross = SDL-1/FaceNorth", File.ReadAllText(ini));
    }
    [Fact]
    public void Duckstation_uses_its_own_button_names()
    {
        Put("portable.txt", ""); var ini = Put("settings.ini", "[Pad1]\nType = AnalogController\nCross = SDL-0/A\n"); New().Apply("duckstation", Exe("duckstation.exe"), false, Players);
        var now = new Ini(File.ReadAllText(ini)); Assert.Equal(("SDL-1/A", "SDL-2/A"), (now.Get("Pad1", "Cross"), now.Get("Pad2", "Cross")));
    }
    [Fact]
    public void Dolphin_points_at_devices_and_plugs_in_gamecube_ports()
    {
        Put("portable.txt", ""); var c = @"User\Config\"; Put(c + "Dolphin.ini", "[Core]\nSIDevice0 = 6\nSIDevice1 = 0\nSIDevice2 = 12\n"); Put(c + "WiimoteNew.ini", "[Wiimote1]\nSource = 1\nDevice = XInput/0/Gamepad\n[Wiimote2]\nSource = 2\nDevice = XInput/1/Gamepad\n");
        Put(c + "GCPadNew.ini", "[GCPad1]\nDevice = XInput/0/Gamepad\nButtons/A = `Button B`\n"); var s = New(); s.Apply("dolphin", Exe("Dolphin.exe"), false, Players); Ini I(string n) => new(File.ReadAllText(Path.Combine(dir, c + n)));
        var gc = I("GCPadNew.ini"); Assert.Equal(("XInput/1/Gamepad", "`Button B`", "SDL/0/PS4 Controller", "XInput/0/Gamepad"), (gc.Get("GCPad1", "Device"), gc.Get("GCPad1", "Buttons/A"), gc.Get("GCPad2", "Device"), gc.Get("GCPad3", "Device")));
        Assert.Equal(("6", "12"), (I("Dolphin.ini").Get("Core", "SIDevice1"), I("Dolphin.ini").Get("Core", "SIDevice2")));
        Assert.Equal(("XInput/1/Gamepad", "XInput/1/Gamepad"), (I("WiimoteNew.ini").Get("Wiimote1", "Device"), I("WiimoteNew.ini").Get("Wiimote2", "Device")));
        s.Restore(); Assert.Equal("XInput/0/Gamepad", I("GCPadNew.ini").Get("GCPad1", "Device")); Assert.Equal("0", I("Dolphin.ini").Get("Core", "SIDevice1"));
    }
    [Theory]
    [InlineData("nunchuk", "Nunchuk", "0")]
    [InlineData("sideways", "None", "0")]
    [InlineData("gamecube", null, "6")]
    public void Dolphin_gives_a_wii_remote_on_the_keyboard_a_gamepad_layout(string way, string? plugged, string port)
    {
        Put("portable.txt", ""); var c = @"User\Config\"; Put(c + "Dolphin.ini", "[Core]\nSIDevice0 = 6\n"); var before = "[Wiimote1]\nDevice = DInput/0/Keyboard Mouse\nButtons/A = `Click 0`\nSource = 1\n"; Put(c + "WiimoteNew.ini", before);
        var s = New(); s.Apply("dolphin", Exe("Dolphin.exe"), false, Players, "nintendo_wii", null, way); Ini I(string n) => new(File.ReadAllText(Path.Combine(dir, c + n)));
        var w = I("WiimoteNew.ini"); Assert.Equal((plugged, way == "gamecube" ? "0" : "1", port), (w.Get("Wiimote1", "Extension"), w.Get("Wiimote1", "Source"), I("Dolphin.ini").Get("Core", "SIDevice0")));
        if (way != "gamecube") Assert.Equal("XInput/1/Gamepad", w.Get("Wiimote1", "Device"));
        s.Restore(); w = I("WiimoteNew.ini"); Assert.Equal(("DInput/0/Keyboard Mouse", "`Click 0`", "1", (string?)null, "6"), (w.Get("Wiimote1", "Device"), w.Get("Wiimote1", "Buttons/A"), w.Get("Wiimote1", "Source"), w.Get("Wiimote1", "Extension"), I("Dolphin.ini").Get("Core", "SIDevice0")));
    }
    [Theory]
    [InlineData("Super Smash Bros. Brawl", "gamecube")]
    [InlineData("New Super Mario Bros. Wii", "sideways")]
    [InlineData("Super Mario Galaxy 2", "nunchuk")]
    public void A_wii_game_says_how_it_is_held(string name, string way) => Assert.Equal(way, PadSetup.WiiWay(name));
    [Fact]
    public void Cemu_profiles_switch_between_xbox_and_other_controllers()
    {
        const string X = "<emulated_controller><type>Wii U GamePad</type><controller><api>XInput</api><uuid>0</uuid><mappings><entry><mapping>1</mapping><button>13</button></entry><entry><mapping>17</mapping><button>39</button></entry></mappings></controller></emulated_controller>";
        var sdl = PadSetup.CemuProfile(X, Ps4, Players)!; Assert.Contains("<api>SDLController</api>", sdl); Assert.Contains("<uuid>0_aa</uuid>", sdl); Assert.Contains("<button>1</button>", sdl); Assert.Contains("<button>45</button>", sdl);
        var back = PadSetup.CemuProfile(sdl, X1, Players)!; Assert.Contains("<uuid>1</uuid>", back); Assert.Contains("<button>13</button>", back); Assert.Contains("<button>39</button>", back);
        Assert.Null(PadSetup.CemuProfile("<emulated_controller><controller><api>DSUController</api></controller></emulated_controller>", X1, Players));
    }
    [Fact]
    public void Rpcs3_copies_the_xinput_layout_to_other_xbox_players()
    {
        const string Y = "Player 1 Input:\n  Handler: XInput\n  Device: \"XInput Pad #1\"\n  Config:\n    Cross: B\nPlayer 2 Input:\n  Handler: \"Null\"\n  Device: \"Null\"\nPlayer 3 Input:\n  Handler: \"Null\"\n  Device: \"Null\"\n";
        var now = PadSetup.Rpcs3Players(Y, Players)!; Assert.StartsWith("Player 1 Input:\n  Handler: XInput\n  Device: \"XInput Pad #2\"", now);
        Assert.Contains("Player 2 Input:\n  Handler: \"Null\"", now); Assert.Contains("Player 3 Input:\n  Handler: XInput\n  Device: \"XInput Pad #1\"\n  Config:\n    Cross: B", now);
    }
    [Fact] public void Xemu_binds_ports() { var f = Put("xemu.toml", "[input.bindings]\nport1 = 'zz'\n"); New().Apply("xemu", Exe("xemu.exe"), false, [X1]); Assert.Contains("port1 = 'bb'", File.ReadAllText(f)); }
    [Fact] public void Switch_emulators_are_never_set_up() { foreach (var e in new[] { "eden", "ryujinx", "citron", "yuzu", "suyu", "sudachi" }) Assert.DoesNotContain(e, PadSetup.Supported); Assert.True(Policy.HandsOff("nintendo_switch")); }

    [Fact]
    public void Knows_when_the_same_controllers_are_back()
    {
        var again = Ps4 with { Path = @"\\?\HID#y" };
        Assert.True(PadSetup.SameSeats([X1, Ps4, X0], [again, X0, X1])); // the same kind in the same place, whatever Windows calls it now
        Assert.False(PadSetup.SameSeats([Ps4, X0, X1], [X0 with { Index = 0 }, X1 with { Index = 1 }]));
        Assert.False(PadSetup.SameSeats([Ps4, Ps4 with { Index = 1, Path = "b" }], [Ps4 with { Path = "b" }, Ps4 with { Index = 1 }])); // two alike that swapped places
    }

    static LibraryService.EmuChoice Copy(string key, string old, bool own = false) => new(key, "Eden", @"C:\x\eden.exe", new("", "", "", [], [], [], null), null, "eden", own, old);
    [Fact]
    public void Choices_saved_before_copies_had_names_still_work()
    {
        List<LibraryService.EmuChoice> all = [Copy("marquee:eden", "eden", true), Copy("eden@1", "eden"), Copy("eden@2", "eden")];
        Assert.Equal("eden@2", LibraryService.Find(all, "eden@2")!.Key); Assert.Equal("eden@1", LibraryService.Find(all, "eden")!.Key); Assert.Null(LibraryService.Find(all, "eden@3")); Assert.Null(LibraryService.Find(all, null));
    }
}
