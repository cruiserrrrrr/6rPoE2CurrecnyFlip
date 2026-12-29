using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Exchange.Desktop.Capture;

namespace Exchange.Desktop;

// A normal, bounded desktop overlay: only its rectangle accepts input. Showing
// OCR progress never calls Activate/SetForegroundWindow and never sends game input.
internal sealed class OverlayWindowController : IDisposable
{
    private readonly Window window;
    private readonly IntPtr handle;
    private readonly WinEventCallback callback;
    private IntPtr hook;
    private bool disposed;

    public OverlayWindowController(Window window)
    {
        this.window = window;
        handle = new WindowInteropHelper(window).Handle;
        callback = (_, _, _, _, _, _, _) => window.Dispatcher.BeginInvoke(() => Refresh());
        hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        Refresh();
    }

    internal void Refresh()
    {
        if (disposed) return;
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var process);
        window.Topmost = GameWindow.IsGame(foreground) || process == Environment.ProcessId;
    }

    internal void ShowWithoutActivation()
    {
        window.ShowActivated = false;
        window.Show();
        // Restoring WindowState via WPF can activate the window. Native
        // SW_SHOWNOACTIVATE also restores a minimized panel without taking input.
        _ = ShowWindow(handle, 4);
        Refresh();
    }

    internal static void FlushHiddenWindow() => _ = DwmFlush();

    internal void KeepOnScreen()
    {
        if (!GetWindowRect(handle, out var rect)) return;
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var work = info.Work;
        var width = Math.Min(rect.Right - rect.Left, work.Right - work.Left);
        var height = Math.Min(rect.Bottom - rect.Top, work.Bottom - work.Top);
        var left = Math.Clamp(rect.Left, work.Left, work.Right - width);
        var top = Math.Clamp(rect.Top, work.Top, work.Bottom - height);
        // SWP_NOZORDER | SWP_NOACTIVATE: do not steal the game focus while clamping.
        _ = SetWindowPos(handle, IntPtr.Zero, left, top, width, height, 0x14);
    }

    public void Dispose()
    {
        disposed = true;
        if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
        GC.KeepAlive(callback);
    }

    private delegate void WinEventCallback(IntPtr hook, uint type, IntPtr hwnd, int objectId, int childId, uint threadId, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr handle, ref MonitorInfo info);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
