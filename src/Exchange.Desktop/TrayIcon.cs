using Exchange.Core.Localization;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Exchange.Desktop;

internal sealed class TrayIcon : IDisposable
{
    private const int Message = 0x8006;
    private readonly HwndSource source;
    private readonly Action show, settings, exit;
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private NotifyData data;
    private bool disposed;
    internal bool Added { get; private set; }

    internal TrayIcon(Window window, Action show, Action settings, Action exit)
    {
        this.show = show; this.settings = settings; this.exit = exit;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
        data = new() { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = source.Handle, Id = 1,
            Flags = 7, Callback = Message, Icon = CreateTrayIcon(), Tip = L10n.Get("Shell.TrayTip"),
            Info = "", InfoTitle = "" };
        source.AddHook(HandleMessage);
        Add();
    }

    private void Add()
    {
        if (disposed) return;
        data.Flags = 7;
        Added = Shell_NotifyIcon(0, ref data);
        data.Version = 4;
        if (Added) _ = Shell_NotifyIcon(4, ref data);
    }

    internal void RefreshLanguage()
    {
        if (disposed) return;
        data.Tip = L10n.Get("Shell.TrayTip");
        data.Flags = 4;
        _ = Shell_NotifyIcon(1, ref data);
    }

    internal void Notify(string message)
    {
        data.Flags = 0x10;
        data.InfoTitle = "6rFlip"; data.Info = message; data.InfoFlags = 1;
        _ = Shell_NotifyIcon(1, ref data);
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (disposed) return IntPtr.Zero;
        if ((uint)message == taskbarCreated) Add();
        if (message != Message) return IntPtr.Zero;
        var notification = (int)(lParam.ToInt64() & 0xffff);
        handled = true;
        if (notification is 0x400 or 0x401) show(); // NIN_SELECT / NIN_KEYSELECT
        if (notification == 0x7b) OpenMenu();
        return IntPtr.Zero;
    }

    private void OpenMenu()
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, 0, 1, L10n.Get("Shell.ShowOverGame"));
            AppendMenu(menu, 0, 2, L10n.Get("Shell.Settings"));
            AppendMenu(menu, 0x800, 0, "");
            AppendMenu(menu, 0, 3, L10n.Get("Shell.ExitTray"));
            GetCursorPos(out var point);
            SetForegroundWindow(source.Handle);
            var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, source.Handle, IntPtr.Zero);
            PostMessage(source.Handle, 0, IntPtr.Zero, IntPtr.Zero);
            if (command == 1) show();
            if (command == 2) settings();
            if (command == 3) exit();
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; source.RemoveHook(HandleMessage);
        _ = Shell_NotifyIcon(2, ref data); Added = false;
        _ = DestroyIcon(data.Icon);
    }

    private static IntPtr CreateTrayIcon()
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(16, 185, 129)), null, new Rect(0, 0, 32, 32), 7, 7);
            context.DrawText(new FormattedText("6r", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                21, new SolidColorBrush(Color.FromRgb(10, 14, 26)), 1), new Point(5, 1));
        }
        var bitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var pixels = new byte[32 * 32 * 4]; bitmap.CopyPixels(pixels, 32 * 4, 0);
        var icon = CreateIcon(IntPtr.Zero, 32, 32, 1, 32, new byte[128], pixels);
        if (icon == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return icon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size; public IntPtr Window; public uint Id, Flags, Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint action, ref NotifyData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CreateIcon(IntPtr instance, int width, int height, byte planes, byte bits, byte[] mask, byte[] color);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr owner, IntPtr rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
