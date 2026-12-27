using System.Runtime.InteropServices;

namespace PeekLab.Panel.Windows;

/// <summary>The icon by the clock. PeekLab has no window, so this shows that it runs, and can end it.</summary>
internal sealed class Tray(string title, Action open, Action repair, Action quit) : IDisposable
{
    private const uint OnIcon = 0x8001, Destroy = 0x2, LeftUp = 0x202, RightUp = 0x205, EndMessage = 0x8002;
    private const uint AddIcon = 0, ChangeIcon = 1, RemoveIcon = 2;
    private readonly ManualResetEventSlim _ready = new();
    private Handler? _handler;
    private Thread? _thread;
    private nint _window, _icon;
    private uint _taskbarStarted;

    /// <param name="tip">A message next to the icon, or null.</param>
    public void Show(string? tip)
    {
        _thread = new(() => Run(tip)) { IsBackground = true };
        _thread.Start();
        _ready.Wait();
    }

    private void Run(string? tip)
    {
        const uint sharedInfo = 0x10;
        var module = GetModuleHandle(null);
        _handler = Handle;
        var kind = new WindowClass { Handler = Marshal.GetFunctionPointerForDelegate(_handler), Module = module, Name = "PeekLabTray" };
        RegisterClass(ref kind);
        // Never visible. It only receives the clicks.
        _window = CreateWindowEx(0, kind.Name, title, 0, 0, 0, 0, 0, 0, 0, module, 0);
        // The compiler gives the icon of a program this number.
        _icon = LoadIcon(module, 32512);
        if (_icon == 0) _icon = LoadIcon(0, 32512);
        _taskbarStarted = RegisterWindowMessage("TaskbarCreated");
        Notify(AddIcon, 0);
        if (tip is not null) Notify(ChangeIcon, sharedInfo, tip);
        _ready.Set();
        while (GetMessage(out var message, 0, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    private void Notify(uint action, uint more, string tip = "")
    {
        const uint hasMessage = 1, hasIcon = 2, hasTitle = 4;
        var data = new IconData
        {
            Window = _window, Id = 1, Flags = hasMessage | hasIcon | hasTitle | more, Message = OnIcon, Icon = _icon,
            Title = title, Tip = tip, TipTitle = title,
        };
        data.Size = Marshal.SizeOf<IconData>();
        Shell_NotifyIcon(action, ref data);
    }

    private nint Handle(nint window, uint message, nint a, nint b)
    {
        if (message == _taskbarStarted && message != 0) Notify(AddIcon, 0);
        else if (message == OnIcon && (uint)b == LeftUp) Do(open);
        else if (message == OnIcon && (uint)b == RightUp) Menu();
        else if (message == EndMessage) { Notify(RemoveIcon, 0); DestroyWindow(window); return 0; }
        else if (message == Destroy) { PostQuitMessage(0); return 0; }
        return DefWindowProc(window, message, a, b);
    }

    private void Menu()
    {
        const uint text = 0, line = 0x800, returnChoice = 0x100, rightButton = 0x2;
        var menu = CreatePopupMenu();
        AppendMenu(menu, text, 1, "Open PeekLab");
        AppendMenu(menu, text, 2, "Repair the practice server");
        AppendMenu(menu, line, 0, null);
        AppendMenu(menu, text, 3, "Close PeekLab");
        SetMenuDefaultItem(menu, 1, 0);
        GetCursorPos(out var place);
        // Otherwise the menu stays open after a click somewhere else.
        SetForegroundWindow(_window);
        var choice = TrackPopupMenu(menu, returnChoice | rightButton, place.X, place.Y, 0, _window, 0);
        DestroyMenu(menu);
        if (choice == 1) Do(open);
        if (choice == 2) Do(repair);
        if (choice == 3) Do(quit);
    }

    // The icon must keep answering.
    private static void Do(Action action) => Task.Run(action);

    public void Dispose()
    {
        PostMessage(_window, EndMessage, 0, 0);
        _thread?.Join(TimeSpan.FromSeconds(1));
    }

    /// <summary>For problems before there is a page.</summary>
    public static void ShowProblem(string text)
    {
        const uint warning = 0x30, toFront = 0x10000;
        MessageBox(0, text, "PeekLab", warning | toFront);
    }

    private delegate nint Handler(nint window, uint message, nint a, nint b);

    [StructLayout(LayoutKind.Sequential)] private struct Place { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint A, B; public uint Time; public Place Place; public uint Private; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public nint Handler;
        public int ClassExtra, WindowExtra;
        public nint Module, Icon, Cursor, Background;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Menu;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Title;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Tip;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string TipTitle;
        public uint TipFlags;
        public Guid Guid;
        public nint TipIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint action, ref IconData data);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WindowClass kind);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint more, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint data);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, uint message, nint a, nint b);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint a, nint b);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "LoadIconW")] private static extern nint LoadIcon(nint module, nint number);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint number, string? text);
    [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(nint menu, uint item, uint byPlace);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int zero, nint window, nint area);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Place place);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)] private static extern int MessageBox(nint owner, string text, string title, uint kind);
}
