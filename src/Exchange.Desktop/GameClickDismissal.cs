using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;

namespace Exchange.Desktop;

// A nonactivating overlay can leave the game focused throughout its lifetime.
// Observe button-downs instead of relying on Window.Deactivated. Never eat input.
internal sealed class GameClickDismissal : IDisposable
{
    private readonly Window window;
    private readonly Action dismiss;
    private readonly MouseCallback callback;
    private IntPtr hook;
    private long visibilityVersion;
    public GameClickDismissal(Window window, Action dismiss)
    {
        this.window = window; this.dismiss = dismiss; callback = OnMouse;
        window.IsVisibleChanged += VisibilityChanged;
        hook = SetWindowsHookEx(14, callback, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => visibilityVersion++;
    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message.ToInt64() is 0x201 or 0x204 or 0x207 or 0x20B && window.IsVisible)
        {
            var point = Marshal.PtrToStructure<MouseData>(data).Point;
            var target = GetAncestor(WindowFromPoint(point), 2);
            if (OverlayWindowController.GamePredicate(target))
            {
                var version = visibilityVersion;
                window.Dispatcher.BeginInvoke(() => { if (hook != IntPtr.Zero && window.IsVisible && version == visibilityVersion) dismiss(); });
            }
        }
        return CallNextHookEx(hook, code, message, data);
    }
    public void Dispose()
    {
        window.IsVisibleChanged -= VisibilityChanged;
        if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        GC.KeepAlive(callback);
    }
    private delegate IntPtr MouseCallback(int code, IntPtr message, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseData { public Point Point; public uint Mouse, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int type, MouseCallback callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
