using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Universal.Core;
using Universal.Native;

namespace Universal.Emulation;

/// <summary>A graphics card as Windows lists it.</summary>
internal sealed record Card(string Name, uint Vendor, uint Device, ulong Memory);

/// <summary>
/// One answer for how good emulated games should look, instead of the same questions for every console. A preset is the lowest layer: what was
/// chosen for a console or a single game wins over it. It only touches what costs speed. Things people have a taste in, like widescreen, stay as they are.
/// </summary>
internal static class Presets
{
    public static readonly string[] Levels = ["low", "medium", "high", "ultra"];
    /// <summary>What can be saved: a level, "auto" for what suits this PC, or "off" for whatever each emulator does by itself.</summary>
    public static bool Valid(string? v) => v is "auto" or "off" || Levels.Contains(v);

    /// <summary>Lines each console draws. Two screens above each other share the height of ours.</summary>
    static readonly Dictionary<string, int> Lines = new() { ["dolphin"] = 360, ["pcsx2"] = 360, ["mupen64plus_next"] = 240, ["swanstation"] = 240, ["ppsspp"] = 272, ["flycast"] = 480, ["melondsds"] = 384, ["citra"] = 480 };
    /// <summary>Everything else a preset decides, from low to ultra.</summary>
    static readonly Dictionary<string, Dictionary<string, string[]>> Rest = new()
    {
        ["dolphin"] = new() { ["edges3d"] = ["off", "off", "2", "4"], ["far"] = ["off", "4", "8", "16"], ["stutter"] = ["off", "on", "on", "on"] },
        ["pcsx2"] = new() { ["far"] = ["off", "4", "8", "16"] },
        ["mupen64plus_next"] = new() { ["edges3d"] = ["off", "off", "2", "4"] },
        ["swanstation"] = new() { ["steady"] = ["off", "on", "on", "on"], ["deep"] = ["off", "on", "on", "on"] },
        ["flycast"] = new() { ["glass"] = ["usual", "usual", "usual", "exact"] },
        ["snes9x"] = new() { ["tilt"] = ["off", "2", "4", "4"] },
        ["genesis_plus_gx"] = new() { ["chip"] = ["usual", "usual", "exact", "exact"] },
        ["mednafen_saturn"] = new() { ["pace"] = ["fast", "exact", "exact", "exact"] },
    };

    /// <summary>How many lines a level aims for. More than the screen has would be work nobody sees.</summary>
    public static int Aim(string level, int screen) => level switch { "medium" => Math.Min(1080, screen), "high" => Math.Min(1440, screen), "ultra" => screen, _ => 0 };

    /// <summary>What a level means for one console on a screen this high.</summary>
    public static Dictionary<string, string> For(string? runs, string? system, string? level, int screen)
    {
        var d = new Dictionary<string, string>(); var at = Array.IndexOf(Levels, level); if (at < 0 || runs is null) return d;
        foreach (var t in ConsoleOptions.For(runs, system))
            if (t.Id == "detail" && Lines.TryGetValue(runs, out var lines))
            {
                // A little short of the screen looks the same and costs far less than the next step up.
                var sizes = t.Choices.Select(c => int.Parse(c.Id)).ToArray(); var want = Aim(level!, screen) * .88;
                d["detail"] = (at == 0 ? 1 : sizes.FirstOrDefault(s => s * lines >= want) is > 0 and var s ? s : sizes[^1]).ToString();
            }
            else if (Rest.GetValueOrDefault(runs)?.GetValueOrDefault(t.Id) is { } by) d[t.Id] = by[at];
        return d;
    }

    /// <summary>The level that counts: the game's own, then its console's, then the one for everything.</summary>
    public static string Level(string all, Dictionary<string, string>? console = null, Dictionary<string, string>? game = null)
    {
        static string? Of(Dictionary<string, string>? d) => d?.GetValueOrDefault("preset") is { } v && Valid(v) ? v : null;
        var l = Of(game) ?? Of(console) ?? (Valid(all) ? all : "auto"); return l == "auto" ? Auto : l;
    }

    // ---------- this PC ----------
    static readonly Lazy<List<Card>> cards = new(Cards);
    public static Card? Best => cards.Value.OrderByDescending(c => Array.IndexOf(Levels, Rate(c))).ThenByDescending(c => c.Memory).FirstOrDefault();
    /// <summary>More than one kind of graphics card, so Windows has to be told which one an emulator should use.</summary>
    public static bool Several => cards.Value.Select(c => (c.Vendor, c.Device)).Distinct().Count() > 1;
    public static string Processor { get; } = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) is string s ? Regex.Replace(s, @"\((R|TM)\)|\bCPU\b|@.*|\b\d+-Core Processor|\s+w/.*", "", RegexOptions.IgnoreCase) is var t ? Regex.Replace(t, @"\s+", " ").Trim() : s : "";
    public static string Auto => Suggest(Best, Environment.ProcessorCount);
    internal static string Suggest(Card? card, int threads) => Levels[Math.Min(card is null ? 0 : Array.IndexOf(Levels, Rate(card)), threads <= 2 ? 0 : threads <= 4 ? 2 : 3)];

    /// <summary>The highest level a card keeps up with. Judged by its family and memory, which holds for cards that don't exist yet.</summary>
    internal static string Rate(Card c)
    {
        bool Is(string p) => Regex.IsMatch(c.Name, p, RegexOptions.IgnoreCase); var gb = c.Memory / (double)(1 << 30);
        // Graphics inside the processor. The memory Windows reports for them is borrowed, so it says nothing.
        if (c.Vendor == 0x1002 && c.Device is 0x164E or 0x13C0) return "low";     // two small units that desktop Ryzens have for showing a picture at all
        if (Is(@"Radeon\s*(\(TM\)\s*)?80[4-6]0S")) return "high";
        if (Is(@"Radeon\s*(\(TM\)\s*)?(Graphics|\d{3}M|(RX\s*)?Vega\s*\d{1,2}\s*Graphics)|Adreno|Custom GPU")) return "medium";
        if (c.Vendor == 0x8086 && !Is(@"Arc.*\b[AB]\d{3}")) return Is(@"Iris.*Xe|Arc") ? "medium" : "low";
        // Cards of their own.
        if (gb >= 7.5 && !Is(@"GTX (?!1080)|RX [45]\d\d\b|\bR9\b|RTX [23]050|Quadro [KMP]")) return "ultra";
        return gb >= 3.5 ? "high" : gb >= 1.8 ? "medium" : "low";
    }

    [DllImport("dxgi")] static extern int CreateDXGIFactory1(in Guid id, out nint factory);
    static unsafe List<Card> Cards()
    {
        var l = new List<Card>();
        try
        {
            if (CreateDXGIFactory1(new("770aae78-f26f-4dba-a829-253c83d1b387"), out var f) < 0) return l;
            var d = stackalloc byte[312];
            for (uint i = 0; ((delegate* unmanaged<nint, uint, out nint, int>)(*(nint**)f)[12])(f, i, out var a) >= 0; i++)
            {
                if (((delegate* unmanaged<nint, byte*, int>)(*(nint**)a)[10])(a, d) >= 0 && (*(uint*)(d + 304) & 2) == 0) l.Add(new(new string((char*)d).Trim(), *(uint*)(d + 256), *(uint*)(d + 260), (ulong)*(nuint*)(d + 272)));
                Marshal.Release(a);
            }
            Marshal.Release(f);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("graphics cards: " + e.Message); }
        return l;
    }

    // ---------- the right card ----------
    const string Choices = @"Software\Microsoft\DirectX\UserGpuPreferences";
    /// <summary>
    /// Windows gives a program the card its screen is plugged into, which can be the slow one inside the processor. This is the same switch as in
    /// Windows Settings, Display, Graphics. Only for Universal's own copies of emulators, and never over a choice someone made there.
    /// </summary>
    public static void Fastest(string exe)
    {
        if (!Several) return;
        try { using var k = Registry.CurrentUser.CreateSubKey(Choices); var had = k.GetValue(exe) as string; if (had?.Contains("GpuPreference=") != true) k.SetValue(exe, had + "GpuPreference=2;"); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException) { Log.Warn("graphics choice: " + e.Message); }
    }
    /// <summary>Takes the choice back for everything in a folder that is going away.</summary>
    public static void Forget(string dir)
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(Choices, true); foreach (var n in k?.GetValueNames() ?? []) if (Util.Under(n, dir)) k!.DeleteValue(n, false); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException) { Log.Warn("graphics choice: " + e.Message); }
    }

    /// <summary>How many lines the screen games are on shows right now. A handheld's screen may be built in sideways.</summary>
    public static int Screen(string? name) { var r = name is { Length: > 0 } && Win32.MonitorNamed(name) is { } m ? m : Win32.MainMonitor(); return Math.Max(480, Math.Min(r.W, r.H)); }
}
