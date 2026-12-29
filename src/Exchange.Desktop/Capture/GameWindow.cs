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
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
