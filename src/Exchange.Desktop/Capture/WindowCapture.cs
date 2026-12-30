using Exchange.Core.Localization;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Exchange.Desktop.Capture;

internal sealed record CapturedFrame(BitmapSource Image, DateTimeOffset CapturedAt);

internal static class WindowCapture
{
    public static CapturedFrame OnceFromForegroundGame()
    {
        var window = GetForegroundWindow();
        if (!GameWindow.IsGame(window))
            throw LocalizedError.Create(text => new InvalidOperationException(text), "Shell.SwitchToGame");
        if (!GetClientRect(window, out var rect) || rect.Right < 100 || rect.Bottom < 100 || (long)rect.Right * rect.Bottom > 40_000_000)
            throw LocalizedError.Create(text => new InvalidOperationException(text), "Shell.GameSizeFailed");
        var origin = new PointNative();
        if (!ClientToScreen(window, ref origin)) throw new Win32Exception();
        var now = DateTimeOffset.UtcNow;
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, rect.Right, rect.Bottom);
        if (screen == IntPtr.Zero || memory == IntPtr.Zero || bitmap == IntPtr.Zero)
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            throw LocalizedError.Create(text => new Win32Exception(Marshal.GetLastWin32Error(), text), "Shell.CaptureAllocationFailed");
        }
        var previous = SelectObject(memory, bitmap);
        try
        {
            // Exactly ONE screen read per invocation. No polling, PrintWindow fallback,
            // keystroke injection, game memory access or automatic retry.
            if (!BitBlt(memory, 0, 0, rect.Right, rect.Bottom, screen, origin.X, origin.Y, 0x40CC0020))
                throw LocalizedError.Create(text => new Win32Exception(Marshal.GetLastWin32Error(), text), "Shell.GameCaptureFailed");
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return new(image, now);
        }
        finally
        {
            SelectObject(memory, previous); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(IntPtr.Zero, screen);
        }
    }
    [StructLayout(LayoutKind.Sequential)] private struct RectNative { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PointNative { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(IntPtr hwnd, out RectNative rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(IntPtr hwnd, ref PointNative point);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
