using System.IO;
using Universal.Emulation;
using Universal.Input;
using Universal.Store;
using Xunit;

/// <summary>Universal's own copies: one layout for everyone, seats kept ready, and saves that come along.</summary>
public class OwnEmulatorTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "universal-own-" + Guid.NewGuid().ToString("n")[..8]);
    static SeenPad X(int slot, int index) => new(index, "Xbox Controller", "bb", $"XInput#{slot}", "", 0, 0, slot, "");
    static readonly SeenPad Ps5 = new(1, "PS5 Controller", "aa", @"\\?\HID#x", "", 0, 0, 1, "");
    public OwnEmulatorTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);
    Ini I(string n) => new(File.ReadAllText(Path.Combine(dir, n)));

    [Theory]
    [InlineData(null, "`Button A` | `Button S`")]
    [InlineData("bottom", "`Button A` | `Button S`")]
    [InlineData("right", "`Button B` | `Button E`")]
    public void Every_player_has_the_same_buttons_in_dolphin(string? layout, string a)
    {
        File.WriteAllText(Path.Combine(dir, "GCPadNew.ini"), "[GCPad1]\nButtons/A = `Button Y`\n"); PadSetup.OwnDolphin(dir, [X(0, 0), Ps5], "nintendo_gamecube", layout, null); var gc = I("GCPadNew.ini");
        for (var i = 1; i <= 4; i++) { Assert.Equal(a, gc.Get($"GCPad{i}", "Buttons/A")); Assert.Equal(gc.Lines("GCPad1").Where(l => l.Key != "Device"), gc.Lines($"GCPad{i}").Where(l => l.Key != "Device")); Assert.Equal("6", I("Dolphin.ini").Get("Core", $"SIDevice{i - 1}")); }
        Assert.Equal(["XInput/0/Gamepad", "SDL/0/PS5 Controller", "XInput/1/Gamepad", "XInput/2/Gamepad"], Enumerable.Range(1, 4).Select(i => gc.Get($"GCPad{i}", "Device")));
    }
    [Fact]
    public void Wii_remotes_are_only_there_for_people_who_play()
    {
        PadSetup.OwnDolphin(dir, [X(0, 0), X(1, 1)], "nintendo_wii", null, "nunchuk"); var w = I("WiimoteNew.ini");
        Assert.Equal(["1", "1", "0", "0"], Enumerable.Range(1, 4).Select(i => w.Get($"Wiimote{i}", "Source"))); Assert.Equal("0", I("Dolphin.ini").Get("Core", "SIDevice0")); Assert.Equal(w.Get("Wiimote1", "Buttons/A"), w.Get("Wiimote2", "Buttons/A"));
        PadSetup.OwnDolphin(dir, [], "nintendo_wii", null, "gamecube"); Assert.Equal(("0", "6"), (I("WiimoteNew.ini").Get("Wiimote1", "Source"), I("Dolphin.ini").Get("Core", "SIDevice3")));
    }
    [Fact]
    public void Someone_can_join_on_a_seat_that_was_kept_for_them()
    {
        Assert.True(PadSetup.Joined("dolphin", [X(0, 0)], [X(0, 0), X(1, 1)], 4)); Assert.False(PadSetup.Joined("dolphin", [X(0, 0)], [X(0, 0), Ps5], 4));   // nobody could know its name beforehand
        Assert.False(PadSetup.Joined("dolphin", [X(0, 0)], [X(1, 0)], 4)); Assert.False(PadSetup.Joined("dolphin", [X(0, 0)], [X(0, 0)], 4));
        Assert.True(PadSetup.Joined("retroarch", [X(0, 0)], [X(0, 0), Ps5], 4)); Assert.False(PadSetup.Joined("retroarch", [Ps5 with { Index = 0 }], [X(0, 0), Ps5], 4)); // everyone after it moved
        Assert.True(PadSetup.Joined("pcsx2", [X(0, 0)], [X(0, 0), X(1, 1)], 2)); Assert.False(PadSetup.Joined("pcsx2", [X(0, 0), X(1, 1)], [X(0, 0), X(1, 1), X(2, 2)], 2));
    }
    [Fact]
    public void Player_two_gets_player_ones_layout_in_pcsx2()
    {
        Directory.CreateDirectory(Path.Combine(dir, "inis")); File.WriteAllText(Path.Combine(dir, "portable.txt"), ""); File.WriteAllText(Path.Combine(dir, "inis", "PCSX2.ini"), "[Pad1]\nType = DualShock2\nCross = SDL-0/FaceEast\n[Pad2]\nType = DualShock2\nCross = SDL-1/FaceSouth\n");
        new PadSetup(dir).Apply("pcsx2", Path.Combine(dir, "pcsx2-qt.exe"), true, [X(0, 0)]); Assert.Equal(("SDL-0/FaceEast", "SDL-1/FaceEast"), (I(@"inis\PCSX2.ini").Get("Pad1", "Cross"), I(@"inis\PCSX2.ini").Get("Pad2", "Cross")));
    }
    [Fact]
    public void Cemu_starts_from_its_own_layout_and_forgets_who_left()
    {
        var p = Path.Combine(dir, "portable", "controllerProfiles"); Directory.CreateDirectory(p); File.WriteAllText(Path.Combine(p, "controller1.xml"), "<emulated_controller/>"); File.WriteAllText(Path.Combine(p, "controller0.xml"), "<emulated_controller><controller><api>XInput</api><mappings/></controller></emulated_controller>");
        new PadSetup(dir).Apply("cemu", Path.Combine(dir, "Cemu.exe"), true, [X(2, 0)]); Assert.False(File.Exists(Path.Combine(p, "controller1.xml"))); var x = File.ReadAllText(Path.Combine(p, "controller0.xml")).Replace(" ", ""); Assert.Contains("<uuid>2</uuid>", x); Assert.Contains("<mapping>1</mapping>", x);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saves_are_copied_and_the_originals_stay(bool link)
    {
        var a = Path.Combine(dir, "a"); var b = Path.Combine(dir, "new", "b"); Directory.CreateDirectory(Path.Combine(a, "x", "empty")); File.WriteAllText(Path.Combine(a, "x", "save"), "1"); Directory.CreateDirectory(b);
        Backends.CopyOver(a, b, link); Assert.Equal("1", File.ReadAllText(Path.Combine(b, "x", "save"))); Assert.True(Directory.Exists(Path.Combine(b, "x", "empty"))); Assert.True(File.Exists(Path.Combine(a, "x", "save"))); Assert.False(Directory.Exists(b + ".part"));
        if (!link) { File.WriteAllText(Path.Combine(b, "x", "save"), "2"); Assert.Equal("1", File.ReadAllText(Path.Combine(a, "x", "save"))); }
    }
    [Fact]
    public void Cemu_gets_sound_and_vulkan_unless_something_was_chosen()
    {
        var f = Path.Combine(dir, "settings.xml"); File.WriteAllText(f, "<content><check_update>false</check_update><Graphic><api>0</api></Graphic></content>"); Backends.CemuBasics(f);
        var x = System.Xml.Linq.XDocument.Load(f).Root!; Assert.Equal(("0", "default", "100"), (x.Element("Graphic")!.Element("api")!.Value, x.Element("Audio")!.Element("TVDevice")!.Value, x.Element("Audio")!.Element("TVVolume")!.Value));
        File.Delete(f); Backends.CemuBasics(f); Assert.Equal("1", System.Xml.Linq.XDocument.Load(f).Root!.Element("Graphic")!.Element("api")!.Value);
    }
    [Fact]
    public void Dolphins_own_list_of_versions_is_understood()
    {
        var r = StoreService.ReadFeed("""{"shortrev":"2612","date":"2026-12-25T02:34:32.715Z","hash":"66","artifacts":[{"system":"macOS","url":"https://dl.dolphin-emu.org/releases/2612/dolphin-2612-universal.dmg"},{"system":"Windows x64","url":"https://dl.dolphin-emu.org/releases/2612/dolphin-2612-x64.7z"}]}""");
        Assert.Equal("2612", r.Tag); Assert.Equal("dolphin-2612-x64.7z", StoreService.Choose(r.Assets, @"^dolphin-[0-9a-z.-]+-x64\.7z$")?.Name);
    }
}
