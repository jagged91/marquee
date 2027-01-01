using System.IO;

namespace Universal.Emulation;

/// <summary>One answer to a question, and what it writes into the emulator's settings.</summary>
internal sealed record Choice(string Id, string Name, params (string Key, string Value)[] Set);
/// <summary>One thing people change about a console. Usual is the choice a new install behaves like.</summary>
internal sealed record Tweak(string Id, string Title, string? Note, string Usual, Choice[] Choices, string[]? Only = null);

/// <summary>
/// What each console's emulator can do beyond the settings every classic game shares, in the terms emulators use. Names and values come from
/// the emulators' own option lists. The same question keeps its id across emulators, so a choice survives picking another one.
/// </summary>
internal static class ConsoleOptions
{
    const string Faster = "Higher needs a faster PC", Lag = "Reduces slowdown the real console had. Can break a few games.", Flicker = "Reduces flicker when many sprites are on screen";
    static Tweak Detail(string key, string usual, params (string Id, string Value)[] c) => new("detail", "Internal resolution", Faster, usual, [.. c.Select(x => new Choice(x.Id, x.Id == "1" ? "Native" : x.Id + "×", (key, x.Value)))]);
    static Tweak Switch(string id, string title, string? note, string key, string off, string on, string usual = "off", string[]? only = null) => new(id, title, note, usual, [new("off", "Off", (key, off)), new("on", "On", (key, on))], only);
    static Tweak Many(string id, string title, string? note, string key, string usual, (string Id, string Name, string Value)[] c, string[]? only = null) => new(id, title, note, usual, [.. c.Select(x => new Choice(x.Id, x.Name, (key, x.Value)))], only);
    static Tweak Region(string key, string auto, string us, string pal) => Many("region", "Region", "European (PAL) games run at 50 Hz", key, "auto", [("auto", "Matches the game", auto), ("us", "NTSC (America, Japan)", us), ("eu", "PAL (Europe)", pal)]);
    static Tweak Slowdown(string key, params (string Id, string Name, string Value)[] c) => Many("slow", "CPU overclock", Lag, key, "off", c);
    static readonly (string, string, string)[] Plain2To16 = [("off", "Off", "0"), ("4", "4×", "4"), ("8", "8×", "8"), ("16", "16×", "16")];
    static readonly (string Id, string Value)[] Times = [("1", "1"), ("2", "2"), ("3", "3"), ("4", "4"), ("6", "6"), ("8", "8")];

    static readonly Tweak[] Dolphin =
    [
        Detail("GFX.ini>Settings|InternalResolution", "1", Times),
        Switch("wide", "Widescreen", "Shows more of the scene. Can cause glitches at the edges.", "GFX.ini>Settings|wideScreenHack", "False", "True"),
        Many("edges3d", "Anti-aliasing", Faster, "GFX.ini>Settings|MSAA", "off", [("off", "Off", "1"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")]),
        Many("far", "Anisotropic filtering", "Keeps distant textures sharp", "GFX.ini>Enhancements|MaxAnisotropy", "off", [("off", "Off", "0"), ("4", "4×", "2"), ("8", "8×", "3"), ("16", "16×", "4")]),
        Many("stutter", "Shader compilation", "Hybrid avoids stutter when something appears for the first time", "GFX.ini>Settings|ShaderCompilationMode", "off", [("off", "Specialized", "0"), ("on", "Hybrid ubershaders", "2"), ("max", "Exclusive ubershaders", "1")]),
        Switch("load", "Faster loading", null, "Dolphin.ini>Core|FastDiscSpeed", "False", "True"),
    ];
    static readonly Tweak[] Genesis =
    [
        Switch("flicker", "Remove sprite limit", Flicker, "genesis_plus_gx_no_sprite_limit", "disabled", "enabled"),
        Slowdown("genesis_plus_gx_overclock", ("off", "Off", "100"), ("some", "125%", "125"), ("more", "150%", "150"), ("most", "200%", "200")),
        Many("chip", "FM sound emulation", null, "genesis_plus_gx_ym2612", "usual", [("usual", "MAME", "mame (ym2612)"), ("exact", "Nuked (accurate, needs a faster PC)", "nuked (ym2612)")], ["sega_genesis", "sega_cd"]),
        Switch("ghost", "LCD ghosting", "Blends frames like the real screen. Some games use it for transparency.", "genesis_plus_gx_lcd_filter", "disabled", "enabled", only: ["sega_gamegear"]),
        Switch("extra", "Extended screen area", null, "genesis_plus_gx_gg_extra", "disabled", "enabled", only: ["sega_gamegear"]),
        Region("genesis_plus_gx_region_detect", "auto", "ntsc-u", "pal"),
    ];
    static readonly Tweak[] Pce =
    [
        Switch("flicker", "Remove sprite limit", Flicker, "pce_nospritelimit", "disabled", "enabled"),
        Slowdown("pce_ocmultiplier", ("off", "Off", "1"), ("some", "2×", "2"), ("more", "3×", "3"), ("most", "4×", "4")),
        new("six", "Controller", "Fighting games use six buttons. Others can get confused by them.", "2", [new("2", "2 buttons", Pads("2 Buttons")), new("6", "6 buttons", Pads("6 Buttons"))]),
        Many("load", "Disc read speed", null, "pce_cdspeed", "off", [("off", "Off", "1"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")], ["nec_turbografx_cd"]),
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
            Switch("flicker", "Remove sprite limit", Flicker, "mesen_nospritelimit", "disabled", "enabled"),
            Slowdown("mesen_overclock", ("off", "Off", "None"), ("some", "Low", "Low"), ("more", "Medium", "Medium"), ("most", "High", "High")),
            Many("colors", "Color palette", null, "mesen_palette", "usual", [("usual", "Default", "Default"), ("console", "Original hardware", "Original Hardware (by FirebrandX)"), ("monitor", "PVM monitor", "PVM Style (by FirebrandX)"), ("mini", "NES Classic", "Nes Classic"), ("soft", "Unsaturated", "Unsaturated v6 (by FirebrandX)")]),
            new("trim", "Crop overscan", "Hides glitches some games left at the border", "off", [new("off", "Off", Trim("None")), new("on", "On", Trim("8px"))]),
            Switch("load", "Faster loading", null, "mesen_fdsfastforwardload", "disabled", "enabled", only: ["nintendo_famicom_disk"]),
            Region("mesen_region", "Auto", "NTSC", "PAL"),
        ],
        ["snes9x"] =
        [
            Switch("flicker", "Remove sprite limit", Flicker, "snes9x_reduce_sprite_flicker", "disabled", "enabled"),
            Slowdown("snes9x_overclock_cycles", ("off", "Off", "disabled"), ("some", "Low", "light"), ("more", "Medium", "compatible"), ("most", "High", "max")),
            Many("tilt", "Mode 7 resolution", "Sharper racing tracks and overhead maps", "snes9x_mode7_hires", "off", [("off", "Off", "disabled"), ("2", "2×", "2x_hv"), ("4", "4×", "4x_hv")]),
            Many("chip3d", "Super FX overclock", "Higher frame rates in games with 3D graphics", "snes9x_overclock_superfx", "off", [("off", "Off", "100%"), ("150", "1.5×", "150%"), ("200", "2×", "200%"), ("300", "3×", "300%")]),
            Switch("trim", "Crop overscan", "Hides glitches some games left at the border", "snes9x_overscan", "disabled", "enabled", "on"),
            Region("snes9x_region", "auto", "ntsc", "pal"),
        ],
        ["mupen64plus_next"] =
        [
            new("detail", "Internal resolution", Faster, "2", [new("1", "Native", N64("320x240", "640x360")), new("2", "2×", N64("640x480", "960x540")), new("4", "4×", N64("1280x960", "1920x1080")), new("6", "6×", N64("1920x1440", "2560x1440")), new("8", "8×", N64("2560x1920", "3840x2160"))]),
            Switch("wide", "Widescreen", "Shows more of the scene. Can cause glitches at the edges.", "mupen64plus-aspect", "4:3", "16:9 adjusted"),
            Many("edges3d", "Anti-aliasing", Faster, "mupen64plus-MultiSampling", "off", [("off", "Off", "0"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")]),
            Many("pak", "Controller accessory", "Some games can only save with a Controller Pak", "mupen64plus-pak1", "memory", [("memory", "Controller Pak", "memory"), ("rumble", "Rumble Pak", "rumble"), ("none", "Nothing", "none")]),
            Many("dead", "Stick dead zone", "Raise it if the stick drifts", "mupen64plus-astick-deadzone", "15", [("0", "Off", "0"), ("5", "5%", "5"), ("10", "10%", "10"), ("15", "15%", "15"), ("20", "20%", "20"), ("30", "30%", "30")]),
        ],
        ["dolphin"] = Dolphin,
        ["gambatte"] =
        [
            new("colors", "Color palette", "The original Game Boy had no color", "gray",
            [
                new("gray", "Grayscale", ("gambatte_gb_colorization", "disabled")), new("auto", "Automatic per game", ("gambatte_gb_colorization", "auto")),
                new("green", "Original green", ("gambatte_gb_colorization", "internal"), ("gambatte_gb_internal_palette", "GB - DMG")), new("pocket", "Game Boy Pocket", ("gambatte_gb_colorization", "internal"), ("gambatte_gb_internal_palette", "GB - Pocket")),
            ], ["nintendo_gameboy"]),
            Many("real", "Color correction", "Matches the softer colors of the real screen", "gambatte_gbc_color_correction", "on", [("on", "On", "GBC only"), ("off", "Off", "disabled")], ["nintendo_gameboycolor"]),
            Switch("ghost", "LCD ghosting", "Blends frames like the real screen. Some games use it for transparency.", "gambatte_mix_frames", "disabled", "mix"),
        ],
        ["mgba"] =
        [
            Many("colors", "Color palette", "The original Game Boy had no color", "mgba_gb_colors", "gray", [("gray", "Grayscale", "Grayscale"), ("green", "Original green", "DMG Green"), ("pocket", "Game Boy Pocket", "GB Pocket")], ["nintendo_gameboy"]),
            Switch("real", "Color correction", "Matches the softer colors of the real screen", "mgba_color_correction", "OFF", "Auto", only: ["nintendo_gameboyadvance", "nintendo_gameboycolor"]),
            Switch("ghost", "LCD ghosting", "Blends frames like the real screen. Some games use it for transparency.", "mgba_interframe_blending", "OFF", "mix"),
            Many("sun", "Solar sensor", "For cartridges with a light sensor", "mgba_solar_sensor_level", "0", [("0", "None", "0"), ("3", "A little", "3"), ("6", "Bright", "6"), ("10", "Full sun", "10")], ["nintendo_gameboyadvance"]),
        ],
        ["melondsds"] =
        [
            Many("screens", "Screen layout", null, "melonds_screen_layout1", "stack", [("stack", "Stacked", "top-bottom"), ("side", "Side by side", "left-right"), ("big", "Large top screen", "largescreen-top"), ("bigtouch", "Large touch screen", "largescreen-bottom"), ("top", "Top screen only", "top"), ("touch", "Touch screen only", "bottom")]),
            new("detail", "Internal resolution", "Higher needs a faster PC and can cause glitches in a few games", "1", [new("1", "Native", Ds("software", "1")), new("2", "2×", Ds("opengl", "2")), new("4", "4×", Ds("opengl", "4")), new("6", "6×", Ds("opengl", "6")), new("8", "8×", Ds("opengl", "8"))]),
        ],
        ["citra"] =
        [
            Many("screens", "Screen layout", null, "citra_layout_option", "stack", [("stack", "Stacked", "Default Top-Bottom Screen"), ("side", "Side by side", "Side by Side"), ("big", "One large, one small", "Large Screen, Small Screen"), ("top", "Only one", "Single Screen Only")]),
            Detail("citra_resolution_factor", "1", ("1", "1x (Native)"), ("2", "2x"), ("3", "3x"), ("4", "4x"), ("6", "6x"), ("8", "8x")),
            Switch("newer", "New 3DS mode", "A few games need it", "citra_is_new_3ds", "Old 3DS", "New 3DS"),
        ],
        ["swanstation"] =
        [
            Detail("swanstation_GPU_ResolutionScale", "1", Times),
            Switch("steady", "PGXP geometry correction", "Fixes wobbling polygons and warped textures", "swanstation_GPU_PGXPEnable", "false", "true"),
            new("wide", "Widescreen", "Shows more of the scene. Can cause glitches at the edges.", "off", [new("off", "Off", ("swanstation_GPU_WidescreenHack", "false"), ("swanstation_Display_AspectRatio", "4:3")), new("on", "On", ("swanstation_GPU_WidescreenHack", "true"), ("swanstation_Display_AspectRatio", "16:9"))]),
            Many("textures", "Texture filtering", null, "swanstation_GPU_TextureFilter", "sharp", [("sharp", "Nearest", "Nearest"), ("soft", "Bilinear", "Bilinear"), ("drawn", "xBR", "xBR")]),
            Switch("deep", "True color", "Removes dithering from fog and shadows", "swanstation_GPU_TrueColor", "false", "true"),
            Many("load", "Disc read speed", "Turn off if music or videos stutter", "swanstation_CDROM_ReadSpeedup", "off", [("off", "Off", "1"), ("2", "2×", "2"), ("4", "4×", "4"), ("8", "8×", "8")]),
            Switch("skip", "Fast boot", "Skips the console's startup screen", "swanstation_BIOS_PatchFastBoot", "false", "true"),
        ],
        ["pcsx2"] =
        [
            Detail("EmuCore/GS|upscale_multiplier", "1", Times),
            new("wide", "Widescreen", "For games PCSX2 has a patch for. Others are stretched.", "off", [new("off", "Off", ("EmuCore/GS|AspectRatio", "Auto 4:3/3:2"), ("EmuCore|EnableWideScreenPatches", "false")), new("on", "On", ("EmuCore/GS|AspectRatio", "16:9"), ("EmuCore|EnableWideScreenPatches", "true"))]),
            Switch("steady", "No-interlacing patches", "Fixes shaking or striped video in games that have a patch", "EmuCore|EnableNoInterlacingPatches", "false", "true"),
            Many("far", "Anisotropic filtering", "Keeps distant textures sharp", "EmuCore/GS|MaxAnisotropy", "off", Plain2To16),
            Switch("edges3d", "Anti-aliasing", null, "EmuCore/GS|fxaa", "false", "true"),
        ],
        ["ppsspp"] =
        [
            Detail("ppsspp_internal_resolution", "1", ("1", "480x272"), ("2", "960x544"), ("3", "1440x816"), ("4", "1920x1088"), ("6", "2880x1632"), ("8", "3840x2176")),
            Many("textures", "Texture upscaling", Faster, "ppsspp_texture_scaling_level", "off", [("off", "Off", "disabled"), ("2", "2×", "2x"), ("3", "3×", "3x"), ("4", "4×", "4x")]),
            Many("confirm", "Confirm button", "Japanese games usually use Circle", "ppsspp_button_preference", "cross", [("cross", "Cross", "Cross"), ("circle", "Circle", "Circle")]),
        ],
        ["genesis_plus_gx"] = Genesis,
        ["picodrive"] =
        [
            Switch("flicker", "Remove sprite limit", Flicker, "picodrive_sprlim", "disabled", "enabled"),
            Slowdown("picodrive_overclk68k", ("off", "Off", "disabled"), ("some", "125%", "+25%"), ("more", "150%", "+50%"), ("most", "200%", "+100%")),
        ],
        ["flycast"] =
        [
            Detail("reicast_internal_resolution", "1", ("1", "640x480"), ("2", "1280x960"), ("3", "1920x1440"), ("4", "2560x1920"), ("6", "3840x2880")),
            Switch("wide", "Widescreen", "Shows more of the scene. Can cause glitches at the edges.", "reicast_widescreen_hack", "disabled", "enabled"),
            Many("glass", "Transparency sorting", "Per-pixel fixes wrong smoke or glass, and needs a faster PC", "reicast_alpha_sorting", "usual", [("usual", "Per-triangle", "per-triangle (normal)"), ("exact", "Per-pixel", "per-pixel (accurate)")]),
            Switch("load", "Faster loading", null, "reicast_gdrom_fast_loading", "disabled", "enabled", only: ["sega_dreamcast"]),
        ],
        ["mednafen_saturn"] =
        [
            Switch("glass", "Mesh transparency", "Real transparency instead of dithered patterns", "beetle_saturn_mesh_transparency", "disabled", "enabled"),
            Many("pace", "CPU sync", null, "beetle_saturn_sh2_interleave", "exact", [("exact", "Accurate", "exact"), ("fast", "Fast, for slower PCs", "8")]),
            Switch("tap", "Multitap on port 1", "Up to six players, in games that support it", "beetle_saturn_multitap_port1", "disabled", "enabled"),
        ],
        ["mednafen_pce"] = Pce,
        ["fbneo"] = [Slowdown("fbneo-cpu-speed-adjust", ("off", "Off", "100%"), ("some", "125%", "125%"), ("more", "150%", "150%"), ("most", "200%", "200%"))],
    };
    static readonly Dictionary<string, HashSet<string>> Known = All.Values.SelectMany(t => t).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.SelectMany(t => t.Choices).Select(c => c.Id).ToHashSet());
    /// <summary>Whether this is a choice of any console, or one all classic games share.</summary>
    public static bool Valid(string id, string? value) => value != null && (id == "preset" && Presets.Valid(value) || Known.TryGetValue(id, out var c) && c.Contains(value) || RetroOptions.All.TryGetValue(id, out var ok) && ok.Contains(value));

    public static IEnumerable<Tweak> For(string? runs, string? system) => All.GetValueOrDefault(runs ?? "")?.Where(t => t.Only is null || t.Only.Contains(system)) ?? [];

    /// <summary>What was chosen, the game's own first, then its console's, then what the preset says. Things nobody touched aren't in here, so the emulator keeps what it has.</summary>
    public static List<(string Key, string Value)> Chosen(string? runs, string? system, Dictionary<string, string>? console, Dictionary<string, string>? game, Dictionary<string, string>? preset = null)
    {
        var l = new List<(string, string)>();
        foreach (var t in For(runs, system))
        {
            Choice? Of(Dictionary<string, string>? d) => d?.GetValueOrDefault(t.Id) is { } v ? t.Choices.FirstOrDefault(c => c.Id == v) : null;
            if ((Of(game) ?? Of(console) ?? Of(preset)) is { } c) l.AddRange(c.Set);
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
