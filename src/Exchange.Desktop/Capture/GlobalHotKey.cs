using Exchange.Core;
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
    private readonly WinEventCallback foregroundChanged;
    private readonly Action<string> warning;
    private readonly Dictionary<int, HotkeyChord> registered = new();
    private const int CaptureId = 0x6F01, ItemId = 0x6F02, CaptureAltId = 0x6F03;
    private IntPtr eventHook;
    private bool disposed;
    internal HotkeyBindings Bindings { get; private set; }
    internal LocalizedMessage? Warning { get; private set; }

    public GlobalHotKey(Window window, Action pressed, Action<string> warning, Action? itemPressed = null,
        Func<nint, bool>? isGame = null, HotkeyBindings? bindings = null)
    {
        this.pressed = pressed;
        this.itemPressed = itemPressed;
        this.isGame = isGame ?? GameWindow.IsGame;
        this.warning = warning;
        Bindings = bindings ?? HotkeyBindings.Default;
        source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!;
        foregroundChanged = (_, _, _, _, _, _, _) => source.Dispatcher.BeginInvoke(UpdateRegistration);
        eventHook = SetWinEventHook(3, 3, IntPtr.Zero, foregroundChanged, 0, 0, 0);
        if (eventHook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        source.AddHook(HandleMessage);
        UpdateRegistration();
    }

    // Probe while the settings window is focused, too. Never save a conflicting
    // shortcut; restore the entire old set if any of the new registrations fail.
    internal bool TryApply(HotkeyBindings next, out LocalizedMessage? error)
    {
        error = next.ValidationKey is { } key ? new(key) : null;
        if (error is not null) return false;
        var previous = Bindings;
        Unregister(); Bindings = next;
        error = RegisterAll();
        if (error is not null)
        {
            Unregister(); Bindings = previous;
            UpdateRegistration();
            return false;
        }
        Warning = null;
        if (!isGame(GetForegroundWindow())) Unregister();
        return true;
    }

    private IEnumerable<(int Id, HotkeyChord Chord)> Gestures()
    {
        yield return (CaptureId, Bindings.Capture);
        if ((Bindings.Capture.Modifiers & HotkeyChord.Alt) == 0)
            yield return (CaptureAltId, Bindings.Capture with { Modifiers = Bindings.Capture.Modifiers | HotkeyChord.Alt });
        if (itemPressed is not null) yield return (ItemId, Bindings.Item);
    }

    private LocalizedMessage? RegisterAll()
    {
        LocalizedMessage? error = null;
        foreach (var (id, chord) in Gestures())
        {
            if (registered.ContainsKey(id)) continue;
            if (RegisterHotKey(source.Handle, id, chord.Modifiers | 0x4000, chord.Key)) registered.Add(id, chord);
            else error ??= new("Shell.HotkeyBusy", chord.Display);
        }
        return error;
    }

    private void UpdateRegistration()
    {
        if (disposed) return;
        if (!isGame(GetForegroundWindow())) { Unregister(); return; }
        Warning = RegisterAll();
        if (Warning is not null) warning(Warning.Text);
    }
    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0312 || !registered.TryGetValue(wParam.ToInt32(), out var chord)) return IntPtr.Zero;
        // Ignore queued notifications from an old binding or a lost game focus.
        var value = unchecked((uint)lParam.ToInt64());
        if ((value & 0xF) != chord.Modifiers || (value >> 16) != chord.Key) return IntPtr.Zero;
        handled = true;
        if (isGame(GetForegroundWindow()))
        {
            if (wParam.ToInt32() == ItemId) itemPressed?.Invoke(); else pressed();
        }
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
        foreach (var id in registered.Keys) UnregisterHotKey(source.Handle, id);
        registered.Clear();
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
