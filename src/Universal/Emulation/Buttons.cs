using System.Text.RegularExpressions;
using Universal.Input;

namespace Universal.Emulation;

/// <summary>
/// Where A and B sit in Nintendo's games. Nintendo puts A on the right, everyone else at the bottom. The player picks one
/// and every Nintendo game follows it, whatever controller is in use: buttons are always counted by where they are, never
/// by what's printed on them. "auto" leaves each game as it was made.
///
/// Systems that already have the big A button at the bottom (Nintendo 64, GameCube, Wii) turn a quarter for "right":
/// A moves to the right and B takes the bottom.
/// </summary>
internal static class Buttons
{
    static readonly HashSet<string> OnTheRight = ["nintendo_nes", "nintendo_famicom_disk", "nintendo_super_nes", "nintendo_gameboy", "nintendo_gameboycolor", "nintendo_gameboyadvance", "nintendo_ds", "nintendo_dsi", "nintendo_3ds", "nintendo_wiiu", "nintendo_virtualboy", "pokemon_mini"];
    static readonly HashSet<string> AtTheBottom = ["nintendo_64", "nintendo_gamecube", "nintendo_wii"];
    /// <summary>What to ask for when this system's game starts, or null when it isn't Nintendo's or nothing was asked.</summary>
    public static string? For(string? system, string setting) => setting is "right" or "bottom" && system != null && (OnTheRight.Contains(system) || AtTheBottom.Contains(system)) ? setting : null;

    /// <summary>RetroArch's names for the four buttons, with where they go (0 bottom, 1 right, 2 left, 3 top). Its Nintendo 64 cores read A from "b" and B from "y".</summary>
    public static (string, string)[]? RetroArch(string? system, string? layout) => (system == "nintendo_64", layout) switch
    {
        (_, null) or (true, "bottom") => null,
        (true, _) => [("b_btn", "1"), ("y_btn", "0"), ("a_btn", "2"), ("x_btn", "3")],
        (false, "bottom") => [("a_btn", "0"), ("b_btn", "1"), ("x_btn", "2"), ("y_btn", "3")],
        _ => [("a_btn", "1"), ("b_btn", "0"), ("x_btn", "3"), ("y_btn", "2")],
    };

    /// <summary>
    /// For games and emulators Universal doesn't set up itself: SDL, which most of them read controllers with, takes a changed
    /// layout from its environment. Null when the system is already the way the player wants it.
    /// </summary>
    public static string? Sdl(string? system, string? layout, IEnumerable<SeenPad> pads)
    {
        if (layout is null || system is null || AtTheBottom.Contains(system) == (layout == "bottom")) return null;
        var l = pads.Select(p => Turn(p.Mapping, p.Guid, layout)).OfType<string>().Distinct().ToList(); return l.Count == 0 ? null : string.Join("\n", l);
    }
    internal static string? Turn(string? mapping, string guid, string layout)
    {
        if (string.IsNullOrEmpty(mapping) || guid.Length != 32) return null;
        var f = mapping.Split(',', StringSplitOptions.RemoveEmptyEntries).Skip(2).Where(x => !x.StartsWith("crc:") && !x.StartsWith("hint:") && !x.StartsWith("platform:")).ToList();
        string? At(string k) => f.FirstOrDefault(x => x.StartsWith(k + ":"))?[2..]; if (At("a") is not { } south || At("b") is not { } east || At("x") is not { } west || At("y") is not { } north) return null;
        var to = layout == "bottom" ? (A: east, B: south, X: north, Y: west) : (A: east, B: west, X: south, Y: north);
        for (var i = 0; i < f.Count; i++) f[i] = f[i][..2] switch { "a:" => "a:" + to.A, "b:" => "b:" + to.B, "x:" => "x:" + to.X, "y:" => "y:" + to.Y, _ => f[i] };
        return $"{guid[..4]}0000{guid[8..]},Universal,{string.Join(',', f)},platform:Windows,"; // the checksum in the middle differs between SDL versions; without it every version agrees
    }
}
