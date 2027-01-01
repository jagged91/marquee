using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Universal.Core;

namespace Universal.Library;

/// <summary>What happens around a game: scripts before and after, HDR, and closing launchers it opened.</summary>
internal static class Around
{
    public static Dictionary<string, string> Facts(Entry e, string ev, string? rom = null, string? emulator = null, long seconds = 0) => new()
    {
        ["EVENT"] = ev, ["GAME_ID"] = e.Id, ["GAME_NAME"] = e.CustomName ?? e.Name, ["GAME_SOURCE"] = e.Source, ["GAME_SYSTEM"] = e.System ?? "", ["GAME_DIR"] = e.InstallDir ?? "", ["GAME_ROM"] = rom ?? e.Files?[0].Path ?? "", ["EMULATOR"] = emulator ?? "", ["SECONDS"] = seconds.ToString(),
    };

    /// <summary>
    /// Runs a program, a script file, or a line of PowerShell. Details about the game arrive as UNIVERSAL_ environment variables,
    /// and as $Game in PowerShell. Nothing from a game's name is ever pasted into the command itself.
    /// </summary>
    public static Process? Start(string? command, Dictionary<string, string> facts, string? cwd = null)
    {
        command = command?.Trim(); if (string.IsNullOrEmpty(command)) return null;
        var (file, args) = Split(command); ProcessStartInfo s;
        const string game = "$Game=[pscustomobject]@{Id=$env:UNIVERSAL_GAME_ID;Name=$env:UNIVERSAL_GAME_NAME;Source=$env:UNIVERSAL_GAME_SOURCE;Platform=$env:UNIVERSAL_GAME_SYSTEM;InstallDirectory=$env:UNIVERSAL_GAME_DIR;Rom=$env:UNIVERSAL_GAME_ROM;Playtime=[int64]$env:UNIVERSAL_SECONDS};";
        ProcessStartInfo Ps(string code) => new("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(game + code)));
        if (file is null) s = Ps(command);
        else s = Path.GetExtension(file).ToLowerInvariant() switch { ".ps1" => Ps(Load(file) + " " + args), ".bat" or ".cmd" => new("cmd.exe", $"/d /c \"\"{file}\" {args}\""), _ => new(file, args) };
        s.UseShellExecute = false; s.CreateNoWindow = true; s.WorkingDirectory = cwd ?? (file is null ? Paths.Data : Path.GetDirectoryName(file)!);
        foreach (var (k, v) in facts) s.Environment["UNIVERSAL_" + k] = s.Environment["MARQUEE_" + k] = v; // the second for scripts from before the new name
        return Process.Start(s);
    }
    /// <summary>Windows PowerShell reads a script without a byte order mark in the PC's old code page, which mangles accents.</summary>
    internal static string Load(string file)
    {
        var q = "'" + file.Replace("'", "''") + "'"; var b = File.ReadAllBytes(file);
        return b is [0xEF, 0xBB, 0xBF, ..] or [0xFF, 0xFE, ..] || b.All(x => x < 128) ? ". " + q : $". ([scriptblock]::Create([IO.File]::ReadAllText({q})))";
    }
    /// <summary>"C:\Tools\a b.exe" -x, or the same without quotes, as long as the file exists. Otherwise it's PowerShell.</summary>
    internal static (string? File, string Args) Split(string c)
    {
        if (c[0] == '"' && c.IndexOf('"', 1) is > 1 and var q && File.Exists(c[1..q])) return (c[1..q], c[(q + 1)..].Trim());
        for (var i = c.Length; i > 0; i = c.LastIndexOf(' ', i - 1)) if (Path.IsPathRooted(c[..i]) && File.Exists(c[..i])) return (c[..i], c[i..].Trim());
        return (null, "");
    }
    public static void Run(IEnumerable<string?> commands, Dictionary<string, string> facts, bool wait)
    {
        foreach (var c in commands)
            try
            {
                using var p = Start(c, facts); if (p is null) continue; Log.Info($"script ({facts["EVENT"]}): {c}");
                if (wait && !p.WaitForExit(120_000)) Log.Warn("a script before the game took over two minutes, so the game started without it");
            }
            catch (Exception e) { Log.Error("script " + c, e); if (wait) throw new LaunchException("The script that runs before this game didn't start. " + e.Message); }
    }

    // ---------- HDR ----------
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Lo; public int Hi; }
    [StructLayout(LayoutKind.Sequential)] struct HEAD { public int Type, Size; public LUID Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct INFO { public HEAD H; public uint Value; public int Encoding; public uint Bits; }
    [StructLayout(LayoutKind.Sequential)] struct STATE { public HEAD H; public uint Enable; }
    [StructLayout(LayoutKind.Sequential, Size = 72)] struct PATH { public LUID SrcAdapter; public uint SrcId, SrcMode, SrcStatus; public LUID Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE { }
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint f, out uint paths, out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint f, ref uint np, [Out] PATH[] p, ref uint nm, [Out] MODE[] m, nint t);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(ref INFO i);
    [DllImport("user32")] static extern int DisplayConfigSetDeviceInfo(ref STATE s);
    static IEnumerable<(PATH P, uint Value)> Screens()
    {
        if (GetDisplayConfigBufferSizes(2, out var np, out var nm) != 0) yield break; var p = new PATH[np]; if (QueryDisplayConfig(2, ref np, p, ref nm, new MODE[nm], 0) != 0) yield break;
        for (var i = 0; i < np; i++) { var x = new INFO { H = new() { Type = 9, Size = Marshal.SizeOf<INFO>(), Adapter = p[i].Adapter, Id = p[i].Id } }; if (DisplayConfigGetDeviceInfo(ref x) == 0) yield return (p[i], x.Value); }
    }
    /// <summary>Null when no screen can do it, otherwise whether it's on.</summary>
    public static bool? Hdr => Screens().Where(s => (s.Value & 1) != 0).ToList() is { Count: > 0 } l ? l.Any(s => (s.Value & 2) != 0) : null;
    public static void SetHdr(bool on) { foreach (var (p, v) in Screens()) if ((v & 1) != 0 && ((v & 2) != 0) != on) { var s = new STATE { H = new() { Type = 10, Size = Marshal.SizeOf<STATE>(), Adapter = p.Adapter, Id = p.Id }, Enable = on ? 1u : 0 }; var rc = DisplayConfigSetDeviceInfo(ref s); Log.Info($"HDR {(on ? "on" : "off")}: {rc}"); } }

    // ---------- launchers ----------
    static readonly Dictionary<string, string[]> Clients = new() { ["steam"] = ["steam"], ["epic"] = ["EpicGamesLauncher"], ["gog"] = ["GalaxyClient"], ["ubisoft"] = ["upc", "UbisoftConnect"], ["ea"] = ["EADesktop"], ["battlenet"] = ["Battle.net"], ["amazon"] = ["Amazon Games UI", "Amazon Games"], ["itch"] = ["itch"], ["humble"] = ["Humble App"], ["riot"] = ["RiotClientServices"], ["legacy"] = ["Legacy Games Launcher"], ["rockstar"] = ["Launcher", "RockstarService"] };
    /// <summary>Programs whose windows belong to a store's own app: its main one, sign-in, updates.</summary>
    static readonly Dictionary<string, string> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        ["steam"] = "steam", ["steamwebhelper"] = "steam", ["EpicGamesLauncher"] = "epic", ["EpicWebHelper"] = "epic", ["GalaxyClient"] = "gog", ["GalaxyClient Helper"] = "gog", ["upc"] = "ubisoft", ["UbisoftConnect"] = "ubisoft", ["UplayWebCore"] = "ubisoft", ["UbisoftGameLauncher"] = "ubisoft", ["UbisoftGameLauncher64"] = "ubisoft",
        ["EADesktop"] = "ea", ["EALauncher"] = "ea", ["EALaunchHelper"] = "ea", ["Origin"] = "ea", ["Battle.net"] = "battlenet", ["Battle.net Launcher"] = "battlenet", ["Amazon Games UI"] = "amazon", ["Amazon Games"] = "amazon", ["itch"] = "itch", ["Humble App"] = "humble",
        ["Launcher"] = "rockstar", ["LauncherPatcher"] = "rockstar", ["SocialClubHelper"] = "rockstar", ["XboxPcApp"] = "xbox", ["WinStore.App"] = "xbox", ["RiotClientServices"] = "riot", ["RiotClientUx"] = "riot", ["Riot Client"] = "riot", ["Legacy Games Launcher"] = "legacy"
    };
    /// <summary>The store whose app this program is, or nothing.</summary>
    public static string? StoreOf(string exe) => Windows.TryGetValue(Path.GetFileNameWithoutExtension(exe), out var s) && (s != "rockstar" || exe.Contains("Rockstar", StringComparison.OrdinalIgnoreCase)) ? s : null;
    public static bool ClientOpen(string source) => Clients.TryGetValue(source, out var n) && n.Any(x => { var l = Process.GetProcessesByName(x); foreach (var p in l) p.Dispose(); return l.Length > 0; });
    public static void CloseClient(string source)
    {
        if (!Clients.TryGetValue(source, out var names)) return; Log.Info("closing launcher " + source);
        if (source == "steam") { if (Stores.SteamDir is { } d) Process.Start(new ProcessStartInfo(Path.Combine(d, "steam.exe"), "-shutdown") { UseShellExecute = true }); return; }
        foreach (var p in names.SelectMany(Process.GetProcessesByName)) using (p) try { if (source == "rockstar" && p.MainModule?.FileName.Contains("Rockstar", StringComparison.OrdinalIgnoreCase) != true) continue; if (!p.CloseMainWindow() || !p.WaitForExit(4000)) p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Every time a game was played, for the statistics page.</summary>
    public sealed record Play(string Id, DateTime At, long Seconds);
    static string PlaysPath => Path.Combine(Paths.Data, "sessions.json"); static readonly object plays = new();
    public static List<Play> Plays { get { lock (plays) return Json.Load<List<Play>>(PlaysPath) ?? []; } }
    public static void Remember(Play p) { lock (plays) { var l = Json.Load<List<Play>>(PlaysPath) ?? []; l.Add(p); Json.Save(PlaysPath, l); } }
}
