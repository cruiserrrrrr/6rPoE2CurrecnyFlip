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
        foreach (ushort control in new ushort[] { 0xA2, 0xA3 })
        {
            game.Activate(); await Task.Delay(150);
            var completed = new TaskCompletionSource<string>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var copies = 0;
            void Copy(object sender, KeyEventArgs e)
            {
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                if (key != Key.C || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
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
                    }, w => w == handle);
                if (ItemClipboard.SendKeys([new(control), new(0x44), new(0x44, true)]) != 3)
                    throw new InvalidOperationException("Native test could not inject Ctrl+D.");
                var text = await completed.Task.WaitAsync(timeout.Token);
                if (text != raw || copies != 1 || !ItemClipboard.Held(control) || OverlayWindowController.GetForegroundWindow() != handle)
                    throw new InvalidOperationException($"Held Ctrl test failed: Ctrl={control}, copies={copies}, held={ItemClipboard.Held(control)}.");
                if (ItemTextParser.Parse(text).Name != "Phoenix Grasp") throw new InvalidOperationException("Native clipboard text did not parse.");
            }
            finally
            {
                _ = ItemClipboard.SendKeys([new(control, true), new(0x44, true), new(0x43, true), new(0x12, true)]);
                game.PreviewKeyDown -= Copy;
            }
        }
    }

    internal static async Task ClickAsync(Point position)
    {
        if (!SetCursorPos((int)position.X, (int)position.Y)) throw new InvalidOperationException("Could not position test cursor.");
        await Task.Delay(100);
        var input = new[] { new MouseInput { Type = 0, Flags = 2 }, new MouseInput { Type = 0, Flags = 4 } };
        if (SendInput(2, input, Marshal.SizeOf<MouseInput>()) != 2) throw new InvalidOperationException("Could not inject test click.");
        await Task.Delay(100);
    }
    [StructLayout(LayoutKind.Explicit, Size=40)] private struct MouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(20)] public uint Flags;
    }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, MouseInput[] input, int size);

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
