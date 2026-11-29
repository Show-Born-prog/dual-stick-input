using System.Runtime.InteropServices;
using DualStick.Runtime;

namespace DualStick.Windows;

internal static class Native
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);

    internal static void RequestRoundedCorners(nint hwnd)
    {
        const int dwmWindowCornerPreference = 33, dwmRound = 2;
        _ = DwmSetWindowAttribute(hwnd, dwmWindowCornerPreference, dwmRound, sizeof(int));
    }

    [StructLayout(LayoutKind.Explicit, Size=40)] internal struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public nuint Extra;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct GuiInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, Menu, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Message
    {
        public nint Window; public uint Id; public nuint WParam; public nint LParam;
        public uint Time; public int X, Y; public uint Private;
    }
    internal delegate void WinEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll", SetLastError=true)] internal static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ScreenToClient(nint hwnd, ref System.Drawing.Point point);
    [DllImport("user32.dll", EntryPoint="SendMessageW")] internal static extern nint SendMessage(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", SetLastError=true)] internal static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] internal static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out uint value, uint flags);
    internal static KeyRepeatSettings GetKeyboardRepeatSettings()
    {
        const uint getKeyboardSpeed=0x000A, getKeyboardDelay=0x0016;
        if(!SystemParametersInfo(getKeyboardDelay,0,out var delay,0) || !SystemParametersInfo(getKeyboardSpeed,0,out var speed,0))
            return new(500,50);
        delay=Math.Min(delay,3);speed=Math.Min(speed,31);
        var delayMs=250L*(delay+1);
        var repeatsPerSecond=2.5+(27.5*speed/31.0);
        return new(delayMs,(long)Math.Round(1000/repeatsPerSecond));
    }
    internal static void PumpMessages()
    {
        while (PeekMessage(out var message, 0, 0, 0, 1)) { TranslateMessage(ref message); DispatchMessage(ref message); }
    }
}

internal sealed class WindowsKeyboard : IKeyboardBackend
{
    public bool IsPhysicallyDown(ushort key) => (Native.GetAsyncKeyState(key) & 0x8000) != 0;
    public SendAttempt Send(IReadOnlyList<KeyEvent> events)
    {
        var inputs = events.Select(e => new Native.Input
        {
            Type=1, Vk=e.Key.Unicode is null ? e.Key.VirtualKey : (ushort)0,
            Scan=e.Key.Unicode is { } character ? (ushort)character : (ushort)0,
            Flags=(e.Up ? 2u : 0) | (e.Key.Extended ? 1u : 0) | (e.Key.Unicode is null ? 0u : 4u)
        }).ToArray();
        var inserted = Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.Input>());
        return new((int)inserted, inserted == inputs.Length ? 0 : Marshal.GetLastWin32Error());
    }
}

internal sealed class FocusMonitor : IDisposable
{
    private readonly Native.WinEvent callback;
    private readonly nint foregroundHook, focusHook, desktopHook;
    private long revision;
    private (nint, int, int) lastObject;
    public FocusMonitor()
    {
        callback = OnEvent;
        foregroundHook = Native.SetWinEventHook(3,3,0,callback,0,0,0);
        focusHook = Native.SetWinEventHook(0x8005,0x8005,0,callback,0,0,0);
        desktopHook = Native.SetWinEventHook(0x20,0x20,0,callback,0,0,0);
        if (foregroundHook == 0 || focusHook == 0 || desktopHook == 0)
        { Dispose(); throw new InvalidOperationException("フォーカス監視を開始できません。出力は停止します。"); }
    }
    private void OnEvent(nint hook, uint type, nint hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (type != 0x8005) { revision++; lastObject = default; return; }
        // Ignore IME candidate popups outside the current foreground root, but observe browser field focus.
        if (hwnd != 0 && Native.GetAncestor(hwnd, 2) == Native.GetForegroundWindow()
            && lastObject != (hwnd,objectId,childId))
        { lastObject = (hwnd,objectId,childId); revision++; }
    }
    public FocusToken Read(bool allowSelf = false)
    {
        Native.PumpMessages();
        var window = Native.GetForegroundWindow();
        var thread = Native.GetWindowThreadProcessId(window, out var process);
        if (window == 0 || (!allowSelf && process == Environment.ProcessId)) return default;
        var info = new Native.GuiInfo { Size=(uint)Marshal.SizeOf<Native.GuiInfo>() };
        if (!Native.GetGUIThreadInfo(thread, ref info) || info.Focus == 0) return default;
        return new(window,info.Focus,revision);
    }
    public void Dispose()
    {
        if (foregroundHook != 0) Native.UnhookWinEvent(foregroundHook);
        if (focusHook != 0) Native.UnhookWinEvent(focusHook);
        if (desktopHook != 0) Native.UnhookWinEvent(desktopHook);
        GC.KeepAlive(callback);
    }
}
