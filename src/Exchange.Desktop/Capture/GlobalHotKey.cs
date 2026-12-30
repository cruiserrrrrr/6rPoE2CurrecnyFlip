using Exchange.Core.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Exchange.Desktop.Capture;

internal sealed class GlobalHotKey : IDisposable
{
    private readonly HwndSource source;
    private readonly Action pressed;
    private readonly Action? itemPressed;
    private readonly Func<nint, bool> isGame;
    private const int ItemId = 0x6F02;
    private bool itemRegistered;
    private const int Id = 0x6F01;
    private readonly WinEventCallback foregroundChanged;
    private readonly Action<string> warning;
    private IntPtr eventHook;
    private bool registered;
    private bool disposed;
    internal string? WarningKey { get; private set; }

    public GlobalHotKey(Window window, Action pressed, Action<string> warning, Action? itemPressed = null, Func<nint, bool>? isGame = null)
    {
        this.pressed = pressed;
        this.itemPressed = itemPressed;
        this.isGame = isGame ?? GameWindow.IsGame;
        this.warning = warning;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
        foregroundChanged = (_, _, _, _, _, _, _) => source.Dispatcher.BeginInvoke(UpdateRegistration);
        eventHook = SetWinEventHook(3, 3, IntPtr.Zero, foregroundChanged, 0, 0, 0);
        if (eventHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        source.AddHook(HandleMessage);
        UpdateRegistration();
    }

    private void Warn(string key) { WarningKey = key; warning(L10n.Get(key)); }

    private void UpdateRegistration()
    {
        if (disposed) return;
        var inGame = isGame(GetForegroundWindow());
        if (!inGame) { Unregister(); return; }
        if (itemPressed is not null && !itemRegistered)
        {
            itemRegistered = RegisterHotKey(source.Handle, ItemId, 0x4002, 0x44);
            if (!itemRegistered) Warn("Shell.ItemHotkeyBusy");
        }
        if (registered) return;
        // Alt is already held to expose both sides of the exchange tooltip.
        // VK_V also selects the physical М key in the Russian layout. Outside
        // the game this binding is removed; MOD_NOREPEAT prevents repeat scans.
        if (!RegisterHotKey(source.Handle, Id, 0x4001, 0x56))
        { Warn("Shell.CaptureHotkeyBusy"); return; }
        registered = true;
    }
    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0312 && wParam.ToInt32() == ItemId) { handled = true; if (isGame(GetForegroundWindow())) itemPressed?.Invoke(); }
        if (message == 0x0312 && wParam.ToInt32() == Id) { handled = true; pressed(); }
        return IntPtr.Zero;
    }
    public void Dispose()
    {
        disposed = true;
        if (eventHook != IntPtr.Zero) { UnhookWinEvent(eventHook); eventHook = IntPtr.Zero; }
        source.RemoveHook(HandleMessage);
        Unregister();
        GC.KeepAlive(foregroundChanged);
    }
    private void Unregister()
    {
        if (itemRegistered) { UnregisterHotKey(source.Handle, ItemId); itemRegistered = false; }
        if (!registered) return;
        UnregisterHotKey(source.Handle, Id);
        registered = false;
    }
    private delegate void WinEventCallback(IntPtr hook, uint type, IntPtr hwnd, int objectId, int childId, uint threadId, uint time);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
