using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Exchange.Desktop.Capture;

namespace Exchange.Desktop;

// A bounded panel tied to the foreground game. Automatic hiding preserves the
// user's open panel; explicit hiding (capture, Esc, navigation) cancels it.
internal sealed class OverlayWindowController : IDisposable
{
    private static readonly HashSet<IntPtr> panels = [];
    internal static Func<IntPtr, bool> GamePredicate { get; set; } = GameWindow.IsGame;
    private readonly Window window;
    private readonly IntPtr handle;
    private readonly WinEventCallback callback;
    private readonly System.Windows.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IntPtr hook, game;
    private bool disposed, applying, requested = true;
    private NativeRect? lastGameRect;

    public OverlayWindowController(Window window)
    {
        this.window = window;
        handle = new WindowInteropHelper(window).Handle;
        panels.Add(handle);
        // TOOLWINDOW excludes the panel from both Alt+Tab and the taskbar.
        var style = GetWindowLongPtr(handle, -20).ToInt64();
        SetWindowLongPtr(handle, -20, (IntPtr)((style | 0x80) & ~0x40000L));
        window.ShowInTaskbar = false;
        callback = (_, _, _, _, _, _, _) => window.Dispatcher.BeginInvoke(Refresh);
        hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        window.IsVisibleChanged += VisibilityChanged;
        window.Loaded += WindowLoaded;
        timer.Tick += (_, _) => Refresh();
        timer.Start();
    }

    private void WindowLoaded(object sender, RoutedEventArgs e) => Refresh();

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (applying || disposed) return;
        requested = window.IsVisible;
        Refresh();
    }

    private static bool IsPanelOrOwnedWindow(IntPtr target)
    {
        // Includes value fields, combo popups and owned file dialogs, but not
        // arbitrary windows merely sharing the application's process.
        for (var i = 0; target != IntPtr.Zero && i < 16; i++, target = GetWindow(target, 4))
            if (panels.Contains(target) && IsWindowVisible(target)) return true;
        return false;
    }

    internal void Refresh()
    {
        if (disposed || applying) return;
        var foreground = GetForegroundWindow();
        if (GamePredicate(foreground))
        {
            if (game != foreground) lastGameRect = null;
            game = foreground;
        }
        var visible = requested && game != IntPtr.Zero && IsWindow(game) && IsWindowVisible(game) && !IsIconic(game)
            && (foreground == game || IsPanelOrOwnedWindow(foreground));
        applying = true;
        try
        {
            if (!visible)
            {
                if (window.IsVisible) window.Hide();
                window.Topmost = false;
                return;
            }
            window.Topmost = true;
            if (!window.IsVisible || window.WindowState == WindowState.Minimized)
            {
                window.ShowActivated = false;
                window.Show();
                _ = ShowWindow(handle, 4);
            }
            if (GetWindowRect(game, out var current))
            {
                if (lastGameRect is { } previous && (previous.Left != current.Left || previous.Top != current.Top) && GetWindowRect(handle, out var panel))
                    _ = SetWindowPos(handle, IntPtr.Zero, panel.Left + current.Left - previous.Left, panel.Top + current.Top - previous.Top, 0, 0, 0x15);
                lastGameRect = current;
            }
            KeepOnScreen();
        }
        finally { applying = false; }
    }

    internal void ShowWithoutActivation() { requested = true; Refresh(); }
    internal void Hide()
    {
        requested = false;
        applying = true;
        try { window.Hide(); window.Topmost = false; }
        finally { applying = false; }
    }

    internal static void FlushHiddenWindow() => _ = DwmFlush();

    internal void KeepOnScreen()
    {
        if (!GetWindowRect(handle, out var rect)) return;
        var monitor = MonitorFromWindow(game != IntPtr.Zero && IsWindowVisible(game) && !IsIconic(game) ? game : handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var work = info.Work;
        if (game != IntPtr.Zero && IsWindowVisible(game) && !IsIconic(game) && GetClientRect(game, out var client))
        {
            var origin = new NativePoint();
            if (ClientToScreen(game, ref origin))
            {
                work.Left = Math.Max(work.Left, origin.X); work.Top = Math.Max(work.Top, origin.Y);
                work.Right = Math.Min(work.Right, origin.X + client.Right); work.Bottom = Math.Min(work.Bottom, origin.Y + client.Bottom);
            }
        }
        if (work.Right <= work.Left || work.Bottom <= work.Top) return;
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
        timer.Stop(); window.IsVisibleChanged -= VisibilityChanged; window.Loaded -= WindowLoaded; panels.Remove(handle);
        if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
        GC.KeepAlive(callback);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] internal static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    private delegate void WinEventCallback(IntPtr hook, uint type, IntPtr hwnd, int objectId, int childId, uint threadId, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr handle, ref MonitorInfo info);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
