using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Universal.Recomps;

/// <summary>Keeps a setup step and everything it starts together, so waiting covers all of it and cancelling ends all of it.</summary>
internal sealed class ProcessTree : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Accounting { public long User, Kernel, PeriodUser, PeriodKernel; public uint Faults, Total, Active, Terminated; }
    [StructLayout(LayoutKind.Sequential)] struct Limits { public long ProcessTime, JobTime; public uint Flags; public nuint Min, Max; public uint Active; public nuint Affinity; public uint Priority, Scheduling; public ulong R1, R2, R3, R4, R5, R6; public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob; }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateJobObject(nint sec, string? name);
    [DllImport("kernel32")] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32")] static extern bool SetInformationJobObject(nint job, int what, in Limits l, int size);
    [DllImport("kernel32")] static extern bool QueryInformationJobObject(nint job, int what, out Accounting a, int size, nint got);
    [DllImport("kernel32")] static extern bool TerminateJobObject(nint job, uint code);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    nint job = CreateJobObject(0, null);
    public ProcessTree() { var l = new Limits { Flags = 0x2000 /* end with the last handle */ }; SetInformationJobObject(job, 9, l, Marshal.SizeOf<Limits>()); }
    public void Add(Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch (InvalidOperationException) { } }
    public (int Running, long Cpu) Look() => QueryInformationJobObject(job, 1, out var a, Marshal.SizeOf<Accounting>(), 0) ? ((int)a.Active, a.User + a.Kernel) : (0, 0);
    public void Kill() => TerminateJobObject(job, 1);
    /// <summary>Lets whatever still runs carry on by itself.</summary>
    public void Release() { var l = new Limits(); SetInformationJobObject(job, 9, l, Marshal.SizeOf<Limits>()); }
    public void Dispose() { if (job != 0) CloseHandle(job); job = 0; }
}
