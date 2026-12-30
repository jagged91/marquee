using System.IO;

namespace Universal.Emulation;

/// <summary>
/// The parts of RetroArch people change most, kept by Universal for all games or for one. RetroArch's own menu stays closed,
/// because it would fight with the quick menu over the same buttons.
/// </summary>
internal static class RetroOptions
{
    /// <summary>Every choice there is. The first one is what a new install does.</summary>
    public static readonly Dictionary<string, string[]> All = new()
    {
        ["shape"] = ["game", "full", "wide", "tv", "pixels"], ["look"] = ["plain", "tv", "handheld"], ["edges"] = ["sharp", "soft"], ["whole"] = ["off", "on"], ["delay"] = ["normal", "less", "least"], ["speed"] = ["most", "2", "3", "5"], ["fps"] = ["off", "on"]
    };
    /// <summary>The last one wins: all games, then one console, then one game. Anything unknown counts as not chosen.</summary>
    public static Dictionary<string, string> Merge(params Dictionary<string, string>?[] from)
    {
        string? Of(Dictionary<string, string>? d, string k) => d?.GetValueOrDefault(k) is { } v && All[k].Contains(v) ? v : null;
        return All.Keys.ToDictionary(k => k, k => from.Reverse().Select(d => Of(d, k)).FirstOrDefault(v => v != null) ?? All[k][0]);
    }
    /// <summary>Always every line, also for the usual choice: RetroArch remembers what it was last told.</summary>
    public static IEnumerable<(string, string)> Lines(Dictionary<string, string> o, bool shader)
    {
        yield return ("aspect_ratio_index", o["shape"] switch { "tv" => "0", "wide" => "1", "pixels" => "21", "full" => "24", _ => "22" });
        yield return ("video_smooth", o["edges"] == "soft" ? "true" : "false"); yield return ("video_scale_integer", o["whole"] == "on" ? "true" : "false");
        yield return ("video_shader_enable", shader ? "true" : "false");
        // The second copy of the core keeps the sound clean while the first one runs ahead.
        yield return ("run_ahead_enabled", o["delay"] == "normal" ? "false" : "true"); yield return ("run_ahead_frames", o["delay"] == "least" ? "2" : "1"); yield return ("run_ahead_secondary_instance", "true"); yield return ("run_ahead_hide_warnings", "true");
        yield return ("fastforward_ratio", o["speed"] switch { "2" => "2.0", "3" => "3.0", "5" => "5.0", _ => "0.0" }); yield return ("fps_show", o["fps"] == "on" ? "true" : "false");
    }
    /// <summary>The preset for the chosen look, if this copy of RetroArch has it.</summary>
    public static string? Shader(Dictionary<string, string> o, string dir)
    {
        var f = o["look"] switch { "tv" => @"crt\crt-easymode.slangp", "handheld" => @"handheld\lcd-grid-v2.slangp", _ => null };
        return f != null && Path.Combine(dir, "shaders", "shaders_slang", f) is var p && File.Exists(p) ? p : null;
    }
}
