using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Exchange.Desktop;

internal static class WindowAppearance
{
    public static void ApplyDarkTitleBar(Window window)
    {
        var enabled = 1;
        // Unsupported Windows themes may ignore this; keep native window controls.
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref enabled, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}
