using System.IO;
using System.Runtime.InteropServices;
using Universal.Core;

namespace Universal.Shell;

/// <summary>
/// Windows remembers how screens were arranged. After a device's first stream it remembers "with that device's screen attached, use only the
/// real one", so from then on the new screen arrives switched off and the host gives up on it. This switches it on as it arrives, and changes
/// nothing else. It only acts while Universal's own host is busy, and never on a screen that has already been on, since that one is leaving.
/// </summary>
internal sealed class ScreenWaker(Func<string?> log) : IDisposable
{
    readonly Lock gate = new(); readonly HashSet<uint> known = []; Timer? timer; string? file; long length; DateTime busy;
    public void Start() { lock (gate) { timer?.Dispose(); known.Clear(); file = null; length = 0; busy = default; timer = new(_ => Tick(), null, 250, 250); } }
    public void Stop() { lock (gate) { timer?.Dispose(); timer = null; } }
    public void Dispose() => Stop();

    void Tick()
    {
        if (!gate.TryEnter()) return;
        try
        {
            if (timer is null) return; var now = DateTime.UtcNow; if (log() is { } f) { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (f != file || s.Length != length) { file = f; length = s.Length; busy = now; } }
            if (now - busy > TimeSpan.FromSeconds(8) || Query() is not var (paths, modes)) return;
            foreach (var id in Asleep([.. paths.Where(p => p.Available != 0 && Ours(p)).Select(p => (p.Target, (p.Flags & 1) != 0))], known)) Log.Info($"remote play: switched on the device's screen, result {Wake(paths, modes, id)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { gate.Exit(); }
    }

    /// <summary>Which screens have just arrived switched off. Ones that are on, or were, are remembered until they're gone.</summary>
    internal static List<uint> Asleep(IReadOnlyCollection<(uint Id, bool On)> screens, HashSet<uint> known)
    {
        known.RemoveWhere(id => screens.All(s => s.Id != id)); var on = screens.Where(s => s.On).Select(s => s.Id).ToHashSet(); known.UnionWith(on);
        var off = screens.Select(s => s.Id).Distinct().Where(id => !known.Contains(id)).ToList(); known.UnionWith(off); return off;
    }

    /// <summary>What is on stays exactly as it is, plus this one.</summary>
    static int Wake(PathInfo[] paths, Mode[] modes, uint id)
    {
        var use = paths.Where(p => (p.Flags & 1) != 0).ToList(); var free = paths.Where(p => p.Target == id && p.Available != 0 && Ours(p) && use.All(u => (u.SourceLow, u.SourceHigh, u.Source) != (p.SourceLow, p.SourceHigh, p.Source))).ToList(); if (free.Count == 0) return -1;
        var add = free[0]; add.Flags |= 1; add.SourceMode = add.TargetMode = uint.MaxValue; use.Add(add); var all = use.ToArray();
        return SetDisplayConfig((uint)all.Length, all, (uint)modes.Length, modes, 0x80 | 0x20 | 0x400); // apply, exactly these, let Windows fill in the new one's mode
    }
    static bool Ours(PathInfo p)
    {
        var n = new Name { Type = 2, Size = (uint)Marshal.SizeOf<Name>(), Low = p.TargetLow, High = p.TargetHigh, Id = p.Target }; return DisplayConfigGetDeviceInfo(ref n) == 0 && n.Path.Contains("#SMK", StringComparison.OrdinalIgnoreCase);
    }
    static (PathInfo[], Mode[])? Query()
    {
        for (var i = 0; i < 3; i++)
        {
            if (GetDisplayConfigBufferSizes(1, out var n, out var m) != 0) return null; var p = new PathInfo[n]; var o = new Mode[m]; var r = QueryDisplayConfig(1, ref n, p, ref m, o, 0);
            if (r == 0) return (p[..(int)n], o[..(int)m]); if (r != 122) return null; // a screen came or went in between
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)] struct PathInfo
    {
        public uint SourceLow; public int SourceHigh; public uint Source, SourceMode, SourceStatus; public uint TargetLow; public int TargetHigh; public uint Target, TargetMode, Tech, Rotation, Scaling, RateN, RateD, Scan; public int Available; public uint TargetStatus, Flags;
    }
    [StructLayout(LayoutKind.Sequential)] struct Mode { public ulong A, B, C, D, E, F, G, H; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Name
    {
        public uint Type, Size, Low; public int High; public uint Id, Flags, Tech; public ushort Maker, Product; public uint Connector; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Friendly; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
    }
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [In, Out] PathInfo[] p, ref uint modes, [In, Out] Mode[] m, nint topology);
    [DllImport("user32")] static extern int SetDisplayConfig(uint paths, PathInfo[] p, uint modes, Mode[] m, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DisplayConfigGetDeviceInfo(ref Name n);
}
