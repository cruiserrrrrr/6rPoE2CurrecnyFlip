using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Exchange.Desktop.Capture;

internal static class GameWindow
{
    public static bool IsGame(IntPtr window)
    {
        // Process *name* metadata only; no module/file access or process memory read.
        // A browser tab titled "Path of Exile" must not enable capture or eat Alt+V.
        try
        {
            GetWindowThreadProcessId(window, out var processId);
            using var process = Process.GetProcessById(checked((int)processId));
            return process.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or OverflowException)
        { return false; }
    }
    public static IntPtr Find()
    {
        var foreground = GetForegroundWindow();
        if (IsGame(foreground)) return foreground;
        var found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && IsGame(window)) { found = window; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static bool BringToFront()
    {
        var game = Find();
        if (game == IntPtr.Zero) return false;
        if (IsIconic(game)) ShowWindow(game, 9);
        return SetForegroundWindow(game);
    }
    private delegate bool EnumWindowCallback(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
