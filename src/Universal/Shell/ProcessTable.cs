using System.Runtime.InteropServices;
using Universal.Native;

namespace Universal.Shell;

internal readonly record struct Proc(uint Pid, uint Parent, string Name);

internal static class ProcessTable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ENTRY { public uint Size, Usage, Pid; public nint Heap; public uint Module, Threads, Parent; public int Pri; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe; }
    [DllImport("kernel32")] static extern nint CreateToolhelp32Snapshot(uint f, uint pid);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool First(nint s, ref ENTRY e);
    [DllImport("kernel32", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Next(nint s, ref ENTRY e);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);

    public static List<Proc> Snapshot()
    {
        var list = new List<Proc>(400);
        var s = CreateToolhelp32Snapshot(2, 0);
        var e = new ENTRY { Size = (uint)Marshal.SizeOf<ENTRY>() };
        try { for (var ok = First(s, ref e); ok; ok = Next(s, ref e)) list.Add(new(e.Pid, e.Parent, e.Exe)); }
        finally { CloseHandle(s); }
        return list;
    }

    static readonly Dictionary<(uint, string), string?> paths = [];
    public static string? PathOf(Proc p)
    {
        lock (paths)
        {
            if (paths.TryGetValue((p.Pid, p.Name), out var v)) return v;
            if (paths.Count > 4000) paths.Clear();
            return paths[(p.Pid, p.Name)] = Win32.ProcessPath(p.Pid);
        }
    }
}
