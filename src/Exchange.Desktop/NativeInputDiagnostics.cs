using Exchange.Core;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

internal static class NativeInputDiagnostics
{
    internal static async Task CheckAsync(Window receiver, Window game)
    {
        var handle = new WindowInteropHelper(game).Handle;
        var raw = File.ReadAllText("tests/Fixtures/items/ring.txt");
        foreach (var (chord, heldKeys) in new (HotkeyChord, ushort[])[]
        {
            (new(2, 0x44), [0xA2]), (new(2, 0x44), [0xA3]),
            (new(6, 0x51), [0xA2, 0xA0]), (new(5, 0x77), [0xA4, 0xA1]), (new(0, 0x78), [])
        })
        {
            game.Activate(); await Task.Delay(150);
            var completed = new TaskCompletionSource<string>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var copies = 0;
            void Copy(object sender, KeyEventArgs e)
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key != Key.C || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
                try
                {
                    copies++;
                    WriteOwnerlessClipboard(raw);
                    e.Handled = true;
                }
                catch (Exception ex) { completed.TrySetException(ex); }
            }
            game.PreviewKeyDown += Copy;
            try
            {
                using var hotkeys = new GlobalHotKey(receiver, () => { }, message => completed.TrySetException(new InvalidOperationException(message)),
                    async () =>
                    {
                        try { completed.TrySetResult(await ItemClipboard.CopyDiagnosticAsync(handle, timeout.Token)); }
                        catch (Exception ex) { completed.TrySetException(ex); }
                    }, w => w == handle, HotkeyBindings.Default with { Item = chord });
                var input = heldKeys.Select(k => new CopyKey(k)).Concat(new[] { new CopyKey((ushort)chord.Key), new CopyKey((ushort)chord.Key, true) }).ToArray();
                if (ItemClipboard.SendKeys(input) != input.Length)
                    throw new InvalidOperationException("Native test could not inject " + chord.Display);
                var text = await completed.Task.WaitAsync(timeout.Token);
                if (text != raw || copies != 1 || heldKeys.Any(k => !ItemClipboard.Held(k)) || OverlayWindowController.GetForegroundWindow() != handle)
                    throw new InvalidOperationException($"Held modifier test failed: chord={chord.Display}, copies={copies}.");
                if (ItemTextParser.Parse(text).Name != "Phoenix Grasp") throw new InvalidOperationException("Native clipboard text did not parse.");
            }
            finally
            {
                _ = ItemClipboard.SendKeys(heldKeys.Select(k => new CopyKey(k, true)).Concat(new[] { new CopyKey((ushort)chord.Key, true), new CopyKey(0x43, true), new CopyKey(0x12, true), new CopyKey(0x11, true) }).ToArray());
                game.PreviewKeyDown -= Copy;
            }
        }
    }

    internal static async Task CheckRebindingAsync(Window receiver, Window game)
    {
        var gameHandle = new WindowInteropHelper(game).Handle;
        var receiverHandle = new WindowInteropHelper(receiver).Handle;
        game.Activate(); await Task.Delay(200);
        var captures = 0; var items = 0;
        using var hotkeys = new GlobalHotKey(receiver, () => captures++, message => throw new InvalidOperationException(message),
            () => items++, w => w == gameHandle);
        var custom = new HotkeyBindings(new(0, 0x75), new(6, 0x51));
        if (!hotkeys.TryApply(custom, out var error)) throw new InvalidOperationException(error!.Text);
        await Gesture(HotkeyBindings.Default.Item);
        await Gesture(HotkeyBindings.Default.Capture);
        if (captures != 0 || items != 0) throw new InvalidOperationException("Old shortcuts remained registered.");
        await Gesture(custom.Item);
        foreach (var chord in custom.CaptureGestures) await Gesture(chord);
        if (captures != 2 || items != 1) throw new InvalidOperationException("Custom hotkeys or capture with Alt did not fire.");

        // A different native owner represents a conflicting application.
        const int conflictId = 0x6F11;
        var conflict = new HotkeyChord(3, 0x7A);
        if (!RegisterHotKey(gameHandle, conflictId, conflict.Modifiers | 0x4000, conflict.Key))
            throw new InvalidOperationException("Could not reserve diagnostic conflict.");
        try
        {
            if (hotkeys.TryApply(custom with { Item = conflict }, out error) || error?.Key != "Shell.HotkeyBusy" || hotkeys.Bindings != custom)
                throw new InvalidOperationException("Conflicting hotkey replaced working settings.");
            await Gesture(custom.Item);
            if (items != 2) throw new InvalidOperationException("Conflict rollback lost previous shortcut.");
        }
        finally { UnregisterHotKey(gameHandle, conflictId); }
        receiver.Activate(); await Task.Delay(200);
        if (!RegisterHotKey(receiverHandle, conflictId, custom.Item.Modifiers | 0x4000, custom.Item.Key))
            throw new InvalidOperationException("Shortcut is still globally reserved outside the game.");
        UnregisterHotKey(receiverHandle, conflictId);
        game.Activate(); await Task.Delay(200);
        if (!hotkeys.TryApply(HotkeyBindings.Default, out error)) throw new InvalidOperationException(error!.Text);
        await Gesture(custom.Item); await Gesture(HotkeyBindings.Default.Item);
        if (items != 3) throw new InvalidOperationException("Reset did not replace custom shortcut with default.");
    }

    internal static async Task Gesture(HotkeyChord chord)
    {
        var keys = new List<CopyKey>();
        if ((chord.Modifiers & HotkeyChord.Control) != 0) keys.Add(new(0xA2));
        if ((chord.Modifiers & HotkeyChord.Alt) != 0) keys.Add(new(0xA4));
        if ((chord.Modifiers & HotkeyChord.Shift) != 0) keys.Add(new(0xA0));
        keys.Add(new((ushort)chord.Key));
        try
        {
            if (ItemClipboard.SendKeys(keys) != keys.Count) throw new InvalidOperationException("Hotkey injection failed.");
            await Task.Delay(100); // Callback must fire while modifiers are still held.
        }
        finally { _ = ItemClipboard.SendKeys(keys.AsEnumerable().Reverse().Select(k => k with { Up = true }).ToArray()); }
        await Task.Delay(100);
    }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    internal static string LastGameClickEvidence { get; private set; } = "No game click injected.";

    internal static async Task ClickGameAsync(Window game)
    {
        var handle = new WindowInteropHelper(game).Handle;
        if (!GetClientRect(handle, out var client) || client.Right <= 48 || client.Bottom <= 48)
            throw new InvalidOperationException("The diagnostic game has no usable native client area.");
        var origin = new ScreenPoint();
        if (!ClientToScreen(handle, ref origin))
            throw new InvalidOperationException("Could not locate the native game client area.");
        // Window.ActualHeight includes nonclient chrome, and PointToScreen from a
        // Window is not a client-area origin. Start in the true client centre and
        // only inject after both hit testing and the physical cursor agree.
        var rows = new[] { client.Bottom / 2, client.Bottom * 3 / 4, client.Bottom / 4, 24, client.Bottom - 24 };
        var columns = new[] { client.Right * 4 / 5, client.Right / 5, client.Right / 2, client.Right - 24, 24 };
        foreach (var y in rows)
        foreach (var x in columns)
        {
            var point = new ScreenPoint { X = origin.X + x, Y = origin.Y + y };
            if (!IsGameClientPoint(handle, point)) continue;
            if (!SetCursorPos(point.X, point.Y)) throw new InvalidOperationException("Could not position test cursor.");
            await Task.Delay(100);
            if (!GetCursorPos(out var cursor) || cursor.X != point.X || cursor.Y != point.Y || !IsGameClientPoint(handle, cursor)) continue;
            var target = GetAncestor(WindowFromPoint(cursor), 2);
            LastGameClickEvidence = $"game=0x{handle.ToInt64():X}, point=({cursor.X},{cursor.Y}), client=({origin.X},{origin.Y},{client.Right},{client.Bottom}), target=0x{target.ToInt64():X}, hit=HTCLIENT, capture=0x{GetCapture().ToInt64():X}";
            InjectClick(); // No await between the final native hit test and injection.
            await Task.Delay(100);
            LastGameClickEvidence += $", foregroundAfter=0x{OverlayWindowController.GetForegroundWindow().ToInt64():X}";
            return;
        }
        throw new InvalidOperationException("No exposed native game client area for the dismissal check. " + LastGameClickEvidence);
    }

    private static bool IsGameClientPoint(IntPtr handle, ScreenPoint point)
    {
        if (GetAncestor(WindowFromPoint(point), 2) != handle) return false;
        var clientPoint = point;
        if (!ScreenToClient(handle, ref clientPoint) || !GetClientRect(handle, out var client) ||
            clientPoint.X < 0 || clientPoint.Y < 0 || clientPoint.X >= client.Right || clientPoint.Y >= client.Bottom) return false;
        var coordinates = unchecked((int)((ushort)point.X | ((uint)(ushort)point.Y << 16)));
        return SendMessage(handle, 0x84, IntPtr.Zero, new IntPtr(coordinates)).ToInt64() == 1; // WM_NCHITTEST, HTCLIENT
    }

    internal static async Task ClickAsync(Point position)
    {
        if (!SetCursorPos((int)position.X, (int)position.Y)) throw new InvalidOperationException("Could not position test cursor.");
        await Task.Delay(100);
        InjectClick();
        await Task.Delay(100);
    }

    private static void InjectClick()
    {
        var input = new[] { new MouseInput { Type = 0, Flags = 2 }, new MouseInput { Type = 0, Flags = 4 } };
        if (SendInput(2, input, Marshal.SizeOf<MouseInput>()) != 2) throw new InvalidOperationException("Could not inject test click.");
    }
    [StructLayout(LayoutKind.Explicit, Size=40)] private struct MouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(20)] public uint Flags;
    }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, MouseInput[] input, int size);
    [StructLayout(LayoutKind.Sequential)] private struct ScreenPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(ScreenPoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(IntPtr window, ref ScreenPoint point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ScreenToClient(IntPtr window, ref ScreenPoint point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out ScreenPoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private static void WriteOwnerlessClipboard(string text)
    {
        // Destroying the owner retains copied data in Windows. This reproduces
        // the valid clipboard state that the previous PID check rejected.
        using (var owner = new HwndSource(new HwndSourceParameters("Clipboard test owner") { WindowStyle = 0, Width = 1, Height = 1 }))
        {
            if (!OpenClipboard(owner.Handle)) throw new InvalidOperationException("Test clipboard is locked.");
            IntPtr allocation = IntPtr.Zero;
            try
            {
                if (!EmptyClipboard()) throw new InvalidOperationException("Could not empty test clipboard.");
                var chars = (text + '\0').ToCharArray();
                allocation = GlobalAlloc(2, (UIntPtr)(chars.Length * 2));
                var memory = GlobalLock(allocation);
                if (memory == IntPtr.Zero) throw new InvalidOperationException("Test clipboard allocation failed.");
                try { Marshal.Copy(chars, 0, memory, chars.Length); }
                finally { GlobalUnlock(allocation); }
                if (SetClipboardData(13, allocation) == IntPtr.Zero) throw new InvalidOperationException("Could not set test clipboard.");
                allocation = IntPtr.Zero;
            }
            finally { CloseClipboard(); if (allocation != IntPtr.Zero) GlobalFree(allocation); }
        }
        if (GetClipboardOwner() != IntPtr.Zero) throw new InvalidOperationException("Test clipboard still has an owner.");
    }
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
