using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PeekLab.Panel.Windows;

/// <summary>Ends the CS2 server when PeekLab ends, also after a crash or from the Task Manager. The server has no window to close.</summary>
internal static class ProcessGroup
{
    // Windows closes this handle together with PeekLab, and that ends the programs in the group.
    private static readonly nint Group = Create();

    public static void Add(Process process)
    {
        if (Group != 0) AssignProcessToJobObject(Group, process.Handle);
    }

    /// <summary>Ends the programs in the group, and looks at no others.</summary>
    public static void End()
    {
        if (Group != 0) TerminateJobObject(Group, 1);
    }

    private static nint Create()
    {
        const int extendedLimits = 9;
        const uint endWithUs = 0x2000;
        if (!OperatingSystem.IsWindows()) return 0;
        var group = CreateJobObject(0, null);
        var limits = new Limits { Flags = endWithUs };
        SetInformationJobObject(group, extendedLimits, ref limits, Marshal.SizeOf<Limits>());
        return group;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode)] private static extern nint CreateJobObject(nint security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, int size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] private static extern bool TerminateJobObject(nint job, uint exitCode);
}
