using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace PeekLab.Panel.Windows;

/// <summary>The window of Windows for choosing a folder.</summary>
internal static class FolderDialog
{
    [SupportedOSPlatform("windows")]
    public static Task<string?> Ask(string title)
    {
        var result = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            try { result.SetResult(Show(title)); } catch (Exception e) { result.SetException(e); }
        }) { IsBackground = true };
        // Windows of the shell need this.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static string? Show(string title)
    {
        const uint onlyFolders = 0x1, newStyle = 0x40, noNewFolder = 0x200;
        // PeekLab has no window of its own, so this one would open behind the browser.
        Callback toFront = (window, message, _, _) =>
        {
            const uint keepSizeAndPlace = 0x3;
            if (message == 1) { SetWindowPos(window, -1, 0, 0, 0, 0, keepSizeAndPlace); SetForegroundWindow(window); }
            return 0;
        };
        var info = new BrowseInfo { Title = title, Flags = onlyFolders | newStyle | noNewFolder, Callback = toFront, Name = Marshal.AllocHGlobal(1040) };
        try
        {
            var item = SHBrowseForFolder(ref info);
            if (item == 0) return null;
            var path = new StringBuilder(1024);
            var found = SHGetPathFromIDListEx(item, path, path.Capacity, 0);
            Marshal.FreeCoTaskMem(item);
            return found ? path.ToString() : null;
        }
        finally { Marshal.FreeHGlobal(info.Name); GC.KeepAlive(toFront); }
    }

    private delegate int Callback(nint window, uint message, nint a, nint b);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public nint Owner, Root, Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Title;
        public uint Flags;
        public Callback Callback;
        public nint Data;
        public int Image;
    }

    [DllImport("shell32.dll", EntryPoint = "SHBrowseForFolderW", CharSet = CharSet.Unicode)] private static extern nint SHBrowseForFolder(ref BrowseInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool SHGetPathFromIDListEx(nint item, StringBuilder path, int size, int options);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}
