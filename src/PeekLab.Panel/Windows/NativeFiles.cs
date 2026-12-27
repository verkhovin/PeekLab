using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PeekLab.Panel.Windows;

/// <summary>Two names for one file, which .NET cannot make by itself.</summary>
internal static class NativeFiles
{
    public static void HardLink(string name, string file)
    {
        if (!CreateHardLink(name, file, 0)) throw new IOException($"{Path.GetFileName(file)} could not be shared: {new Win32Exception().Message}", Marshal.GetHRForLastWin32Error());
    }

    /// <summary>Whether two names lead to one file.</summary>
    public static bool IsSameFile(string a, string b) => Id(a) == Id(b);

    private static (uint, uint, uint) Id(string path)
    {
        using var handle = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(handle, out var info)) throw new IOException(new Win32Exception().Message, Marshal.GetHRForLastWin32Error());
        return (info.Volume, info.IndexHigh, info.IndexLow);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string name, string file, nint security);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation info);
}
