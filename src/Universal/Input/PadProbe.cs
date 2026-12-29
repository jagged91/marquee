using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Universal.Core;
using SDL;
using static SDL.SDL3;

namespace Universal.Input;

/// <summary>One gamepad, the way a program that starts right now will see it.</summary>
internal sealed record SeenPad(int Index, string Name, string Guid, string Path, string Serial, int Vendor, int Product, int PlayerIndex, string Type, string? Mapping = null);

/// <summary>
/// Emulators number controllers by the order they find them at startup, which isn't the order they were plugged in or the
/// order Universal has them in. So before a launch, a fresh process takes a look with the same library and default settings,
/// and that's the numbering the emulator gets configured with.
/// </summary>
internal static unsafe class PadProbe
{
    public const string Flag = "--probe-pads";

    public static List<SeenPad> Look()
    {
        var f = System.IO.Path.Combine(Paths.Cache, $"pads-{System.Guid.NewGuid():n}.json"); Directory.CreateDirectory(Paths.Cache);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Paths.Exe) { ArgumentList = { Flag, f }, UseShellExecute = false, CreateNoWindow = true });
            if (p is null || !p.WaitForExit(5000)) { try { p?.Kill(); } catch (InvalidOperationException) { } Log.Warn("controller probe timed out"); return []; }
            return File.Exists(f) ? JsonSerializer.Deserialize<List<SeenPad>>(File.ReadAllText(f)) ?? [] : [];
        }
        catch (Exception e) { Log.Error("controller probe", e); return []; }
        finally { try { File.Delete(f); } catch (IOException) { } }
    }

    /// <summary>The other side: runs in the fresh process and writes what it finds.</summary>
    public static void Write(string file)
    {
        foreach (var (k, v) in Emulation.PadSetup.Pins) SDL_SetHint(k, v); if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD)) return;
        List<SeenPad> last = [];
        // Some drivers need a few updates before everything has turned up.
        for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 350; Thread.Sleep(25)) { SDL_UpdateJoysticks(); last = All(); }
        File.WriteAllText(file, JsonSerializer.Serialize(last)); SDL_Quit();
    }
    static List<SeenPad> All()
    {
        var l = new List<SeenPad>(); using var ids = SDL_GetGamepads(); if (ids is null) return l;
        for (var i = 0; i < ids.Count; i++) l.Add(Describe(ids[i], i));
        return l;
    }
    public static SeenPad Describe(SDL_JoystickID id, int index)
    {
        var g = SDL_GetGamepadGUIDForID(id); var b = stackalloc byte[33]; SDL_GUIDToString(g, b, 33); var guid = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)b) ?? "";
        var o = SDL_GetGamepadFromID(id); var serial = o != null ? SDL_GetGamepadSerial(o) ?? "" : "";
        return new(index, SDL_GetGamepadNameForID(id) ?? "", guid, SDL_GetGamepadPathForID(id) ?? "", serial, SDL_GetGamepadVendorForID(id), SDL_GetGamepadProductForID(id), SDL_GetGamepadPlayerIndexForID(id), SDL_GetGamepadTypeForID(id).ToString(), SDL_GetGamepadMappingForID(id));
    }
}
