using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Universal.Core;

namespace Universal.Shell;

/// <summary>
/// Games from the Microsoft Store keep reading the controller while something else is in front, and nothing can take it away from them.
/// So they stand still while the player is in Universal. What stands still is written down, and the guard process lets it go again after a crash.
/// </summary>
internal static class Held
{
    internal sealed record One(uint Pid, DateTime Started);
    [DllImport("ntdll")] static extern int NtSuspendProcess(nint h);
    [DllImport("ntdll")] static extern int NtResumeProcess(nint h);
    [DllImport("kernel32", SetLastError = true)] static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    static readonly object gate = new(); static readonly List<One> held = [];
    static string At => Path.Combine(Paths.Data, "held.json");
    public static bool Any { get { lock (gate) return held.Count > 0; } }
    public static bool Is(uint pid) { lock (gate) return held.Any(o => o.Pid == pid); }

    static DateTime? Born(uint pid) { try { using var p = Process.GetProcessById((int)pid); return p.StartTime; } catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; } }
    static bool Do(uint pid, Func<nint, int> what) { var h = OpenProcess(0x800, false, pid); if (h == 0) return false; try { return what(h) >= 0; } finally { CloseHandle(h); } }

    public static void Take(IEnumerable<uint> pids)
    {
        lock (gate)
        {
            var fresh = pids.Where(p => p != 0 && p != Environment.ProcessId && !held.Any(o => o.Pid == p)).Select(p => (p, At: Born(p))).Where(p => p.At != null).Select(p => new One(p.p, p.At!.Value)).ToList(); if (fresh.Count == 0) return;
            // Written down first: a game mustn't be able to stay stopped because Universal went away in between.
            try { Json.Save(At, held.Concat(fresh).ToList()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("not holding the game: " + e.Message); return; }
            var done = fresh.Where(o => Do(o.Pid, NtSuspendProcess)).ToList(); held.AddRange(done); Log.Info($"holding {done.Count} of {fresh.Count} processes");
            if (done.Count < fresh.Count) Note();
        }
    }
    public static void Release() { lock (gate) { if (held.Count == 0) return; foreach (var o in held) Resume(o); Log.Info($"let go of {held.Count} processes"); held.Clear(); Note(); } }
    static void Resume(One o) { if (Born(o.Pid) == o.Started) Do(o.Pid, NtResumeProcess); }
    static void Note() { try { if (held.Count == 0) File.Delete(At); else Json.Save(At, held); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("held: " + e.Message); } }

    /// <summary>Lets go of whatever an earlier run left standing still.</summary>
    public static void ReleaseSaved()
    {
        try { if (!File.Exists(At)) return; foreach (var o in Json.Load<List<One>>(At) ?? []) Resume(o); File.Delete(At); Log.Info("let go of what the last run held"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("held: " + e.Message); }
    }
}
