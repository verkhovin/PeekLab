using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PeekLab.Panel.Windows;

/// <summary>
/// Where a running program is. .NET can say it too, but opens the program with the right to read its memory.
/// PeekLab must never ask for that, because the program can be the game that the user plays.
/// </summary>
internal static class ProgramPath
{
    private const uint OnlyBasicInformation = 0x1000;

    public static string Of(int processId)
    {
        using var process = OpenProcess(OnlyBasicInformation, false, processId);
        if (process.IsInvalid) throw new Win32Exception();
        var path = new char[32768];
        var length = path.Length;
        if (!QueryFullProcessImageName(process, 0, path, ref length)) throw new Win32Exception();
        return new(path, 0, length);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref int length);
}
