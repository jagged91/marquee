using System.Diagnostics;
using System.IO;
using System.Text;
using Summa.Core;

namespace Summa.Library;

/// <summary>
/// Steam only applies Steam Input to things Steam started. Rather than adding thousands of ROMs to Steam, we add one
/// shortcut, "Summa Game", which points back at Summa.exe --run-pending. Launching goes through it, so every
/// emulator and non-Steam game inherits Steam Input and the overlay.
/// </summary>
internal static class SteamBridge
{
    const string Name = "Summa Game";
    static string Pending => Path.Combine(Paths.Data, "pending-launch.json");
    static string Exe => Paths.Exe;
    /// <summary>The entries from before the new names. They still work, and Steam finds an entry by its program and name together.</summary>
    static string? OldName => Paths.Former.LastOrDefault(n => Has(OldExe(n)));
    static string OldExe(string n) => Path.Combine(Paths.App, n + ".exe");
    public sealed record Request(string Exe, string Args, string Cwd, DateTime At, PadPlan? Pads = null);

    internal static uint AppId(string exe, string name)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in Encoding.UTF8.GetBytes($"\"{exe}\"{name}")) { c ^= b; for (var i = 0; i < 8; i++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1; }
        return ~c | 0x80000000;
    }
    /// <summary>The number Steam knows the hidden shortcut by.</summary>
    public static uint Shortcut => !Has(Exe) && OldName is { } n ? AppId(OldExe(n), n + " Game") : AppId(Exe, Name);
    static ulong GameId => ((ulong)Shortcut << 32) | 0x02000000;
    public static bool SteamRunning => Process.GetProcessesByName("steam").Length > 0;

    static IEnumerable<string> ShortcutFiles()
    {
        var root = Stores.SteamDir is { } d ? Path.Combine(d, "userdata") : null; if (root is null || !Directory.Exists(root)) yield break;
        foreach (var u in Directory.GetDirectories(root)) if (Path.GetFileName(u) is not ("0" or "ac" or "anonymous") && Directory.Exists(Path.Combine(u, "config"))) yield return Path.Combine(u, "config", "shortcuts.vdf");
    }
    static bool Has(string exe) => ShortcutFiles().Any(f => File.Exists(f) && File.ReadAllBytes(f).AsSpan().IndexOf(Encoding.UTF8.GetBytes(exe)) >= 0);
    public static bool Installed => Has(Exe) || OldName != null;

    /// <summary>Steam rewrites shortcuts.vdf when it exits, so this refuses to run while Steam is open.</summary>
    public static string? Install()
    {
        if (SteamRunning) return "Close Steam first. It overwrites its shortcut list when it exits.";
        var files = ShortcutFiles().ToList(); if (files.Count == 0) return "No Steam account was found on this PC.";
        foreach (var f in files)
        {
            var old = File.Exists(f) ? File.ReadAllBytes(f) : null;
            if (old != null) { if (old.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Exe)) >= 0) continue; File.Copy(f, f + ".universal-backup", true); }
            var next = Append(old, Exe, Name); if (next is null) return "Steam's shortcut file has an unexpected format, so it was left alone.";
            File.WriteAllBytes(f, next);
        }
        return null;
    }

    /// <summary>Appends one entry to a binary VDF "shortcuts" map. Returns null if the file doesn't look right.</summary>
    internal static byte[]? Append(byte[]? old, string exe, string name)
    {
        old ??= (byte[])[0, .. "shortcuts\0"u8, 8, 8];
        if (old.Length < 13 || old[0] != 0 || !Encoding.ASCII.GetString(old, 1, 9).Equals("shortcuts", StringComparison.OrdinalIgnoreCase) || old[^1] != 8 || old[^2] != 8) return null;
        var n = 0; while (old.AsSpan().IndexOf((byte[])[0, .. Encoding.ASCII.GetBytes(n.ToString()), 0, 2]) >= 0) n++;
        using var ms = new MemoryStream(); ms.Write(old, 0, old.Length - 2);
        void Str(string k, string v) { ms.WriteByte(1); ms.Write(Encoding.UTF8.GetBytes(k + "\0" + v + "\0")); }
        void Int(string k, uint v) { ms.WriteByte(2); ms.Write(Encoding.UTF8.GetBytes(k + "\0")); ms.Write(BitConverter.GetBytes(v)); }
        ms.WriteByte(0); ms.Write(Encoding.ASCII.GetBytes(n + "\0"));
        Int("appid", AppId(exe, name)); Str("AppName", name); Str("Exe", $"\"{exe}\""); Str("StartDir", $"\"{Path.GetDirectoryName(exe)}\""); Str("icon", exe); Str("ShortcutPath", ""); Str("LaunchOptions", Paths.DataArg + "--run-pending");
        Int("IsHidden", 1); Int("AllowDesktopConfig", 1); Int("AllowOverlay", 1); Int("OpenVR", 0); Int("Devkit", 0); Str("DevkitGameID", ""); Int("DevkitOverrideAppID", 0); Int("LastPlayTime", 0);
        ms.WriteByte(0); ms.Write("tags\0"u8); ms.WriteByte(8);
        ms.Write([8, 8, 8]);
        return ms.ToArray();
    }

    public static bool TryLaunch(string exe, string args, string cwd, PadPlan? pads = null)
    {
        if (!Installed) return false;
        Json.Save(Pending, new Request(exe, args, cwd, DateTime.UtcNow, pads));
        Process.Start(new ProcessStartInfo($"steam://rungameid/{GameId}") { UseShellExecute = true });
        return true;
    }

    /// <summary>Runs inside the process Steam started: start the real game as our child and stay alive until it ends.</summary>
    public static int RunPending()
    {
        var r = Json.Load<Request>(Pending); if (r is null || DateTime.UtcNow - r.At > TimeSpan.FromMinutes(3)) return 2;
        foreach (var f in new[] { Pending, Pending + ".bak" }) try { File.Delete(f); } catch { }
        var args = r.Args; var start = new ProcessStartInfo(r.Exe) { WorkingDirectory = r.Cwd, UseShellExecute = false };
        // Steam gives its games controllers of its own making, so the look around has to happen on this side.
        if (r.Pads is { } plan) args = plan.Ready(start, r.Exe, args);
        start.Arguments = args; using var p = Process.Start(start);
        p?.WaitForExit(); return p?.ExitCode ?? 1;
    }
}
