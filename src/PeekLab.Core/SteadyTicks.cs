using System.Runtime.InteropServices;

namespace PeekLab.Core;

/// <summary>
/// Keeps the server on time. Windows lets a program without a window sleep in steps of 15 ms, also when it asks for shorter ones.
/// The server then misses every few ticks, and the game of the player keeps correcting the position, which feels like being pulled back.
/// </summary>
internal static class SteadyTicks
{
    private const int PowerThrottling = 4;
    private const uint ExecutionSpeed = 1, IgnoreTimerResolution = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(nint process, int kind, ref State state, int size);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);

    /// <summary>Returns false when Windows refuses, for example because it is too old to have this problem.</summary>
    public static bool Ask()
    {
        if (!OperatingSystem.IsWindows()) return true;
        timeBeginPeriod(1);
        // Named in the first mask and not set in the second means: never do this.
        var state = new State { Version = 1, ControlMask = ExecutionSpeed | IgnoreTimerResolution };
        return SetProcessInformation(GetCurrentProcess(), PowerThrottling, ref state, Marshal.SizeOf<State>());
    }
}
