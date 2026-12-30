using System.IO;

namespace Universal.Emulation;

/// <summary>One answer to a question, and what it writes into the emulator's settings.</summary>
internal sealed record Choice(string Id, string Name, params (string Key, string Value)[] Set);
/// <summary>One thing people change about a console. Usual is the choice a new install behaves like.</summary>
internal sealed record Tweak(string Id, string Title, string? Note, string Usual, Choice[] Choices, string[]? Only = null);

/// <summary>
/// What each console's emulator can do beyond the settings every classic game shares, in plain words. Names and values come from
/// the emulators' own option lists. The same question keeps its id across emulators, so a choice survives picking another one.
/// </summary>
internal static class ConsoleOptions
{
    const string Faster = "Higher needs a faster PC", Lag = "For games that were slow on the real console. A few may misbehave.", Flicker = "The console could only draw so many things in a row";
    static Tweak Detail(string key, string usual, params (string Id, string Value)[] c) => new("detail", "3D detail", Faster, usual, [.. c.Select(x => new Choice(x.Id, x.Id == "1" ? "Original" : x.Id + "×", (key, x.Value)))]);
    static Tweak Switch(string id, string title, string? note, string key, string off, string on, string usual = "off", string[]? only = null) => new(id, title, note, usual, [new("off", "Off", (key, off)), new("on", "On", (key, on))], only);
    static Tweak Many(string id, string title, string? note, string key, string usual, (string Id, string Name, string Value)[] c, string[]? only = null) => new(id, title, note, usual, [.. c.Select(x => new Choice(x.Id, x.Name, (key, x.Value)))], only);
    static Tweak Region(string key, string auto, string us, string pal) => Many("region", "Console from", "Games from Europe ran slower on purpose", key, "auto", [("auto", "Matches the game", auto), ("us", "America or Japan", us), ("eu", "Europe", pal)]);
    static Tweak Slowdown(string key, params (string Id, string Name, string Value)[] c) => Many("slow", "Less slowdown", Lag, key, "off", c);
    static readonly (string, string, string)[] Plain2To16 = [("off", "Off", "0"), ("4", "4×", "4"), ("8", "8×", "8"), ("16", "16×", "16")];
    static readonly (string Id, string Value)[] Times = [("1", "1"), ("2", "2"), ("3", "3"), ("4", "4"), ("6", "6"), ("8", "8")];

    static readonly Tweak[] Dolphin =
    [
        Detail("dolphin_efb_scale", "1", Times),
        Switch("wide", "Widescreen", "Shows more to the sides. Some games draw things wrong there.", "dolphin_widescreen_hack", "disabled", "enabled"),
        Many("edges3d", "Smooth 3D edges", Faster, "dolphin_anti_aliasing", "off", [("off", "Off", "0"), ("2", "2×", "1"), ("4", "4×", "2"), ("8", "8×", "3")]),
        Many("far", "Clear textures at an angle", null, "dolphin_max_anisotropy", "off", [("off", "Off", "0"), ("4", "4×", "2"), ("8", "8×", "3"), ("16", "16×", "4")]),
        Many("stutter", "Less stutter", "For the short hitches when something appears for the first time", "dolphin_shader_compilation_mode", "off", [("off", "Off", "0"), ("on", "On", "2"), ("max", "Needs a strong graphics card", "1")]),
        Switch("load", "Faster loading", null, "dolphin_fast_disc_speed", "disabled", "enabled"),
    ];
    static readonly Tweak[] Genesis =
    [
        Switch("flicker", "Less flicker", Flicker, "genesis_plus_gx_no_sprite_limit", "disabled", "enabled"),
        Slowdown("genesis_plus_gx_overclock", ("off", "Off", "100"), ("some", "Some", "125"), ("more", "More", "150"), ("most", "Most", "200")),
        Many("chip", "Music chip", null, "genesis_plus_gx_ym2612", "usual", [("usual", "Usual", "mame (ym2612)"), ("exact", "Exact, needs a faster PC", "nuked (ym2612)")], ["sega_genesis", "sega_cd"]),
        Switch("ghost", "Screen blur", "Like the real screen, which some games relied on for see-through effects", "genesis_plus_gx_lcd_filter", "disabled", "enabled", only: ["sega_gamegear"]),
        Switch("extra", "Show the hidden border", null, "genesis_plus_gx_gg_extra", "disabled", "enabled", only: ["sega_gamegear"]),
        Region("genesis_plus_gx_region_detect", "auto", "ntsc-u", "pal"),
    ];
    static readonly Tweak[] Pce =
    [
        Switch("flicker", "Less flicker", Flicker, "pce_nospritelimit", "disabled", "enabled"),
        Slowdown("pce_ocmultiplier", ("off", "Off", "1"), ("some", "Some", "2"), ("more", "More", "3"), ("most", "Most", "4")),
        new("six", "Controller", "Fighting games use six buttons. Others can get confused by them.", "2", [new("2", "2 buttons", Pads("2 Buttons")), new("6", "6 buttons", Pads("6 Buttons"))]),
        Many("load", "Faster loading", null, "pce_cdspeed", "off", [("off", "Off", "1"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")], ["nec_turbografx_cd"]),
    ];
    static (string, string)[] Pads(string v) => [.. Enumerable.Range(1, 5).Select(i => ($"pce_default_joypad_type_p{i}", v))];
    static (string, string)[] N64(string tv, string wide) => [("mupen64plus-43screensize", tv), ("mupen64plus-169screensize", wide)];
    static (string, string)[] Trim(string v) => [.. new[] { "up", "down", "left", "right" }.Select(d => ($"mesen_overscan_{d}", v))];
    static (string, string)[] Ds(string renderer, string scale) => [("melonds_render_mode", renderer), ("melonds_opengl_resolution", scale)];

    /// <summary>By RetroArch core, or by emulator for the ones that run on their own. For those a key is "section|name".</summary>
    public static readonly Dictionary<string, Tweak[]> All = new()
    {
        ["mesen"] =
        [
            Switch("flicker", "Less flicker", Flicker, "mesen_nospritelimit", "disabled", "enabled"),
            Slowdown("mesen_overclock", ("off", "Off", "None"), ("some", "Some", "Low"), ("more", "More", "Medium"), ("most", "Most", "High")),
            Many("colors", "Colors", null, "mesen_palette", "usual", [("usual", "Usual", "Default"), ("console", "Like the real console", "Original Hardware (by FirebrandX)"), ("monitor", "Like a studio monitor", "PVM Style (by FirebrandX)"), ("mini", "Like the mini console", "Nes Classic"), ("soft", "Softer", "Unsaturated v6 (by FirebrandX)")]),
            new("trim", "Trim the edges", "Hides the garbage some games left at the border", "off", [new("off", "Off", Trim("None")), new("on", "On", Trim("8px"))]),
            Switch("load", "Faster loading", null, "mesen_fdsfastforwardload", "disabled", "enabled", only: ["nintendo_famicom_disk"]),
            Region("mesen_region", "Auto", "NTSC", "PAL"),
        ],
        ["snes9x"] =
        [
            Switch("flicker", "Less flicker", Flicker, "snes9x_reduce_sprite_flicker", "disabled", "enabled"),
            Slowdown("snes9x_overclock_cycles", ("off", "Off", "disabled"), ("some", "Some", "light"), ("more", "More", "compatible"), ("most", "Most", "max")),
            Many("tilt", "Sharper tilted scenes", "The tracks in racing games and maps seen from the sky", "snes9x_mode7_hires", "off", [("off", "Off", "disabled"), ("2", "2×", "2x_hv"), ("4", "4×", "4x_hv")]),
            Many("chip3d", "Faster 3D chip", "For the few games with real 3D. They run smoother.", "snes9x_overclock_superfx", "off", [("off", "Off", "100%"), ("150", "1.5×", "150%"), ("200", "2×", "200%"), ("300", "3×", "300%")]),
            Switch("trim", "Trim the edges", "Hides the garbage some games left at the border", "snes9x_overscan", "disabled", "enabled", "on"),
            Region("snes9x_region", "auto", "ntsc", "pal"),
        ],
        ["mupen64plus_next"] =
        [
            new("detail", "3D detail", Faster, "2", [new("1", "Original", N64("320x240", "640x360")), new("2", "2×", N64("640x480", "960x540")), new("4", "4×", N64("1280x960", "1920x1080")), new("6", "6×", N64("1920x1440", "2560x1440")), new("8", "8×", N64("2560x1920", "3840x2160"))]),
            Switch("wide", "Widescreen", "Shows more to the sides. Some games draw things wrong there.", "mupen64plus-aspect", "4:3", "16:9 adjusted"),
            Many("edges3d", "Smooth 3D edges", Faster, "mupen64plus-MultiSampling", "off", [("off", "Off", "0"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")]),
            Many("pak", "In the controller", "Some games can only save with a memory pak", "mupen64plus-pak1", "memory", [("memory", "Memory pak", "memory"), ("rumble", "Rumble pak", "rumble"), ("none", "Nothing", "none")]),
            Many("dead", "Ignore small stick movements", "Raise it if things move by themselves", "mupen64plus-astick-deadzone", "15", [("0", "Off", "0"), ("5", "5%", "5"), ("10", "10%", "10"), ("15", "15%", "15"), ("20", "20%", "20"), ("30", "30%", "30")]),
        ],
        ["dolphin"] = Dolphin,
        ["gambatte"] =
        [
            new("colors", "Colors", "The real one had none", "gray",
            [
                new("gray", "Black and white", ("gambatte_gb_colorization", "disabled")), new("auto", "Picked for each game", ("gambatte_gb_colorization", "auto")),
                new("green", "Green, like the first model", ("gambatte_gb_colorization", "internal"), ("gambatte_gb_internal_palette", "GB - DMG")), new("pocket", "Gray, like the pocket model", ("gambatte_gb_colorization", "internal"), ("gambatte_gb_internal_palette", "GB - Pocket")),
            ], ["nintendo_gameboy"]),
            Many("real", "Colors like the real screen", "Otherwise they're stronger than on the console", "gambatte_gbc_color_correction", "on", [("on", "On", "GBC only"), ("off", "Off", "disabled")], ["nintendo_gameboycolor"]),
            Switch("ghost", "Screen blur", "Like the real screen, which some games relied on for see-through effects", "gambatte_mix_frames", "disabled", "mix"),
        ],
        ["mgba"] =
        [
            Many("colors", "Colors", "The real one had none", "mgba_gb_colors", "gray", [("gray", "Black and white", "Grayscale"), ("green", "Green, like the first model", "DMG Green"), ("pocket", "Gray, like the pocket model", "GB Pocket")], ["nintendo_gameboy"]),
            Switch("real", "Colors like the real screen", "Otherwise they're stronger than on the console", "mgba_color_correction", "OFF", "Auto", only: ["nintendo_gameboyadvance", "nintendo_gameboycolor"]),
            Switch("ghost", "Screen blur", "Like the real screen, which some games relied on for see-through effects", "mgba_interframe_blending", "OFF", "mix"),
            Many("sun", "Sunlight", "For the few cartridges with a light sensor", "mgba_solar_sensor_level", "0", [("0", "None", "0"), ("3", "A little", "3"), ("6", "Bright", "6"), ("10", "Full sun", "10")], ["nintendo_gameboyadvance"]),
        ],
        ["melondsds"] =
        [
            Many("screens", "Screens", null, "melonds_screen_layout1", "stack", [("stack", "One above the other", "top-bottom"), ("side", "Side by side", "left-right"), ("big", "Top one large", "largescreen-top"), ("bigtouch", "Touch screen large", "largescreen-bottom"), ("top", "Only the top one", "top"), ("touch", "Only the touch screen", "bottom")]),
            new("detail", "3D detail", "Higher needs a faster PC. A few games draw things wrong with it.", "1", [new("1", "Original", Ds("software", "1")), new("2", "2×", Ds("opengl", "2")), new("4", "4×", Ds("opengl", "4")), new("6", "6×", Ds("opengl", "6")), new("8", "8×", Ds("opengl", "8"))]),
        ],
        ["citra"] =
        [
            Many("screens", "Screens", null, "citra_layout_option", "stack", [("stack", "One above the other", "Default Top-Bottom Screen"), ("side", "Side by side", "Side by Side"), ("big", "One large, one small", "Large Screen, Small Screen"), ("top", "Only one", "Single Screen Only")]),
            Detail("citra_resolution_factor", "1", ("1", "1x (Native)"), ("2", "2x"), ("3", "3x"), ("4", "4x"), ("6", "6x"), ("8", "8x")),
            Switch("newer", "Use the newer model", "A few games need it", "citra_is_new_3ds", "Old 3DS", "New 3DS"),
        ],
        ["swanstation"] =
        [
            Detail("swanstation_GPU_ResolutionScale", "1", Times),
            Switch("steady", "Steady 3D", "Stops walls and textures from wobbling", "swanstation_GPU_PGXPEnable", "false", "true"),
            new("wide", "Widescreen", "Shows more to the sides. Some games draw things wrong there.", "off", [new("off", "Off", ("swanstation_GPU_WidescreenHack", "false"), ("swanstation_Display_AspectRatio", "4:3")), new("on", "On", ("swanstation_GPU_WidescreenHack", "true"), ("swanstation_Display_AspectRatio", "16:9"))]),
            Many("textures", "Textures", null, "swanstation_GPU_TextureFilter", "sharp", [("sharp", "Sharp", "Nearest"), ("soft", "Soft", "Bilinear"), ("drawn", "Smooth like a drawing", "xBR")]),
            Switch("deep", "Finer colors", "No more dots in fog and shadows", "swanstation_GPU_TrueColor", "false", "true"),
            Many("load", "Faster loading", "Go back to off if music or videos stumble", "swanstation_CDROM_ReadSpeedup", "off", [("off", "Off", "1"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")]),
            Switch("skip", "Skip the console's startup screen", null, "swanstation_BIOS_PatchFastBoot", "false", "true"),
        ],
        ["pcsx2"] =
        [
            Detail("EmuCore/GS|upscale_multiplier", "1", Times),
            new("wide", "Widescreen", "For games that Universal's PlayStation 2 emulator has a patch for. Others are stretched.", "off", [new("off", "Off", ("EmuCore/GS|AspectRatio", "Auto 4:3/3:2"), ("EmuCore|EnableWideScreenPatches", "false")), new("on", "On", ("EmuCore/GS|AspectRatio", "16:9"), ("EmuCore|EnableWideScreenPatches", "true"))]),
            Switch("steady", "Less flicker", "For games with a shaking or striped picture. Not every game has a patch.", "EmuCore|EnableNoInterlacingPatches", "false", "true"),
            Many("far", "Clear textures at an angle", null, "EmuCore/GS|MaxAnisotropy", "off", Plain2To16),
            Switch("edges3d", "Smooth 3D edges", null, "EmuCore/GS|fxaa", "false", "true"),
        ],
        ["ppsspp"] =
        [
            Detail("ppsspp_internal_resolution", "1", ("1", "480x272"), ("2", "960x544"), ("3", "1440x816"), ("4", "1920x1088"), ("6", "2880x1632"), ("8", "3840x2176")),
            Many("textures", "Smoother textures", Faster, "ppsspp_texture_scaling_level", "off", [("off", "Off", "disabled"), ("2", "2×", "2x"), ("3", "3×", "3x"), ("4", "4×", "4x")]),
            Many("confirm", "Button that confirms", "Japanese games expect the circle", "ppsspp_button_preference", "cross", [("cross", "Cross", "Cross"), ("circle", "Circle", "Circle")]),
        ],
        ["genesis_plus_gx"] = Genesis,
        ["picodrive"] =
        [
            Switch("flicker", "Less flicker", Flicker, "picodrive_sprlim", "disabled", "enabled"),
            Slowdown("picodrive_overclk68k", ("off", "Off", "disabled"), ("some", "Some", "+25%"), ("more", "More", "+50%"), ("most", "Most", "+100%")),
        ],
        ["flycast"] =
        [
            Detail("reicast_internal_resolution", "1", ("1", "640x480"), ("2", "1280x960"), ("3", "1920x1440"), ("4", "2560x1920"), ("6", "3840x2880")),
            Switch("wide", "Widescreen", "Shows more to the sides. Some games draw things wrong there.", "reicast_widescreen_hack", "disabled", "enabled"),
            Many("glass", "See-through things", "Pick exact if smoke or glass looks wrong", "reicast_alpha_sorting", "usual", [("usual", "Usual", "per-triangle (normal)"), ("exact", "Exact, needs a faster PC", "per-pixel (accurate)")]),
            Switch("load", "Faster loading", null, "reicast_gdrom_fast_loading", "disabled", "enabled", only: ["sega_dreamcast"]),
        ],
        ["mednafen_saturn"] =
        [
            Switch("glass", "Real see-through effects", "Instead of the dotted patterns the console used", "beetle_saturn_mesh_transparency", "disabled", "enabled"),
            Many("pace", "Accuracy", null, "beetle_saturn_sh2_interleave", "exact", [("exact", "Exact", "exact"), ("fast", "Lighter, for a slower PC", "8")]),
            Switch("tap", "Up to six players on the first port", "Only for games made for it", "beetle_saturn_multitap_port1", "disabled", "enabled"),
        ],
        ["mednafen_pce"] = Pce,
        ["fbneo"] = [Slowdown("fbneo-cpu-speed-adjust", ("off", "Off", "100%"), ("some", "Some", "125%"), ("more", "More", "150%"), ("most", "Most", "200%"))],
    };
    static readonly Dictionary<string, HashSet<string>> Known = All.Values.SelectMany(t => t).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.SelectMany(t => t.Choices).Select(c => c.Id).ToHashSet());
    /// <summary>Whether this is a choice of any console, or one all classic games share.</summary>
    public static bool Valid(string id, string? value) => value != null && (Known.TryGetValue(id, out var c) && c.Contains(value) || RetroOptions.All.TryGetValue(id, out var ok) && ok.Contains(value));

    public static IEnumerable<Tweak> For(string? runs, string? system) => All.GetValueOrDefault(runs ?? "")?.Where(t => t.Only is null || t.Only.Contains(system)) ?? [];

    /// <summary>What was chosen, the game's own first and then its console's. Things nobody touched aren't in here, so the emulator keeps what it has.</summary>
    public static List<(string Key, string Value)> Chosen(string? runs, string? system, Dictionary<string, string>? console, Dictionary<string, string>? game)
    {
        var l = new List<(string, string)>();
        foreach (var t in For(runs, system))
        {
            Choice? Of(Dictionary<string, string>? d) => d?.GetValueOrDefault(t.Id) is { } v ? t.Choices.FirstOrDefault(c => c.Id == v) : null;
            if ((Of(game) ?? Of(console)) is { } c) l.AddRange(c.Set);
        }
        return l;
    }

    // ---------- RetroArch ----------
    /// <summary>A core's option file for one launch: what it had, with the choices on top.</summary>
    public static string CoreFile(string? had, IEnumerable<(string Key, string Value)> chosen)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var l in (had ?? "").Split('\n')) if (l.Split('=', 2) is [var k, var v] && k.Trim().Length > 0) d[k.Trim()] = v.Trim().Trim('"');
        foreach (var (k, v) in chosen) d[k] = v;
        return string.Concat(d.Select(x => $"{x.Key} = \"{x.Value}\"\n"));
    }
    /// <summary>The options RetroArch kept for this core. It names the folder after what the core calls itself, so they're found by what's inside.</summary>
    public static string? Kept(string dir, string core)
    {
        var root = Path.Combine(dir, "config"); if (!All.TryGetValue(core, out var t) || !Directory.Exists(root)) return null;
        var keys = t.SelectMany(x => x.Choices).SelectMany(c => c.Set).Select(s => s.Key + " =").ToArray();
        foreach (var d in Directory.EnumerateDirectories(root)) if (Path.Combine(d, Path.GetFileName(d) + ".opt") is var f && File.Exists(f) && File.ReadAllText(f) is var s && s.Split('\n').Any(l => keys.Any(k => l.StartsWith(k, StringComparison.Ordinal)))) return s;
        return null;
    }

    // ---------- emulators with one settings file ----------
    /// <summary>
    /// Puts the choices into the ini and remembers what was there, so a choice taken back leaves the emulator as it was.
    /// Before holds "section|name" to the old value, or null where there was none.
    /// </summary>
    public static void Write(Ini ini, List<(string Key, string Value)> chosen, Dictionary<string, string?> before)
    {
        static (string S, string K) At(string key) => key.Split('|', 2) is [var s, var k] ? (s, k) : ("", key);
        foreach (var (key, old) in before.Where(b => chosen.All(c => c.Key != b.Key)).ToList()) { var (s, k) = At(key); if (ini.Get(s, k) is { } now) ini.Swap(s, k, now, old); before.Remove(key); }
        foreach (var (key, v) in chosen) { var (s, k) = At(key); before.TryAdd(key, ini.Get(s, k)); ini.Set(s, k, v); }
    }
}
