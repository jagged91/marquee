using Universal.Emulation;
using Universal.Input;
using Xunit;

namespace Universal.Tests;

public class ButtonTests
{
    const string Map = "030000005e0400008e02000000007801,Xbox,a:b0,b:b1,x:b2,y:b3,back:b6,leftx:a0,platform:Windows,";
    static readonly SeenPad Pad = new(0, "Xbox", "0300abcd5e0400008e02000000007801", "XInput#0", "", 0, 0, 0, "", Map);

    [Fact] public void OnlyNintendoFollowsTheSetting()
    {
        Assert.Equal("bottom", Buttons.For("nintendo_super_nes", "bottom")); Assert.Null(Buttons.For("nintendo_super_nes", "auto"));
        Assert.Null(Buttons.For("sony_playstation2", "bottom")); Assert.Null(Buttons.For("nintendo_switch", "bottom")); Assert.Null(Buttons.For(null, "right"));
    }
    [Fact] public void SdlGamesGetATurnedLayout()
    {
        Assert.Equal("030000005e0400008e02000000007801,Universal,a:b1,b:b0,x:b3,y:b2,back:b6,leftx:a0,platform:Windows,", Buttons.Sdl("nintendo_super_nes", "bottom", [Pad]));
        // A Nintendo 64 port has A at the bottom and B on the left. Turned, A is on the right and B at the bottom.
        Assert.Contains(",a:b1,b:b2,x:b0,y:b3,", Buttons.Sdl("nintendo_64", "right", [Pad]));
        Assert.Null(Buttons.Sdl("nintendo_64", "bottom", [Pad])); Assert.Null(Buttons.Sdl("nintendo_super_nes", "right", [Pad])); Assert.Null(Buttons.Sdl("nintendo_nes", "bottom", [Pad with { Mapping = null }]));
    }
    [Fact] public void RetroArchFollowsTheSystem()
    {
        Assert.Contains(("a_btn", "0"), Buttons.RetroArch("nintendo_super_nes", "bottom")!); Assert.Null(Buttons.RetroArch("nintendo_64", "bottom")); Assert.Contains(("b_btn", "1"), Buttons.RetroArch("nintendo_64", "right")!); Assert.Null(Buttons.RetroArch("nintendo_nes", null));
    }
    [Fact] public void CemuKeepsEverythingElse()
    {
        const string X = "<emulated_controller><controller><api>SDLController</api><mappings><entry><mapping>1</mapping><button>1</button></entry><entry><mapping>2</mapping><button>0</button></entry><entry><mapping>5</mapping><button>9</button></entry></mappings></controller></emulated_controller>";
        var y = PadSetup.CemuFace(X, "bottom")!.Replace(" ", "").Replace("\r", "").Replace("\n", "");
        Assert.Contains("<mapping>1</mapping><button>0</button>", y); Assert.Contains("<mapping>2</mapping><button>1</button>", y); Assert.Contains("<mapping>5</mapping><button>9</button>", y); Assert.Equal(X, PadSetup.CemuFace(X, null));
    }
}
