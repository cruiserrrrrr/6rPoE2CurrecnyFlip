using Exchange.Core.Localization;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop.Capture;

internal static class ItemClipboard
{
    public static Task<string> CopyHoveredAsync(CancellationToken token) => ItemCopyOperation.ReadOnceAsync(new WindowsPlatform(), token);

    // Only the game-window predicate is substituted by native diagnostics. Input,
    // clipboard locking, sequence checking and the single text read stay native.
    internal static Task<string> CopyDiagnosticAsync(nint game, CancellationToken token) =>
        ItemCopyOperation.ReadOnceAsync(new WindowsPlatform(w => w == game), token);

    private sealed class WindowsPlatform(Func<nint, bool>? game = null) : IItemCopyPlatform
    {
        public nint ForegroundWindow => GetForegroundWindow();
        public bool IsGame(nint window) => game?.Invoke(window) ?? GameWindow.IsGame(window);
        public uint ClipboardSequence => GetClipboardSequenceNumber();
        public bool TryOpenClipboard() => OpenClipboard(IntPtr.Zero);
        public bool HasUnicodeText => IsClipboardFormatAvailable(13);
        public void CloseClipboard() => ItemClipboard.CloseClipboard();
        public void SendCopy()
        {
            var keys = ItemCopyGesture.Create(Held(0x11), Held(0x12), Held(0xA0), Held(0xA1));
            var sent = SendKeys(keys);
            if (sent == keys.Count) return;
            var error = Marshal.GetLastWin32Error();
            var cleanup = ItemCopyGesture.ReleasePending(keys, (int)sent);
            if (cleanup.Count > 0) _ = SendKeys(cleanup);
            throw LocalizedError.Create(text => new Win32Exception(error, text), "Shell.ItemCopyRejected");
        }
        public string ReadUnicodeText()
        {
            var data = GetClipboardData(13);
            var length = (long)GlobalSize(data);
            if (data == IntPtr.Zero || length < 2 || length > 200_002) throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.InvalidItemSize");
            var memory = GlobalLock(data);
            if (memory == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var chars = new char[length / 2]; Marshal.Copy(memory, chars, 0, chars.Length);
                var end = Array.IndexOf(chars, '\0');
                if (end < 0 || end > 100_000) throw LocalizedError.Create(text => new InvalidDataException(text), "Shell.InvalidItemText");
                return new string(chars, 0, end);
            }
            finally { _ = GlobalUnlock(data); }
        }
    }

    internal static bool Held(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
    internal static uint SendKeys(IReadOnlyList<CopyKey> keys)
    {
        var native = keys.Select(k => new NativeInput { Type = 1, Data = new() { Keyboard = new() { VirtualKey = k.Code, Flags = k.Up ? 2u : 0u } } }).ToArray();
        return SendInput((uint)native.Length, native, Marshal.SizeOf<NativeInput>());
    }
    [StructLayout(LayoutKind.Sequential)] internal struct NativeInput { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputData { [FieldOffset(0)] public KeyboardInput Keyboard; [FieldOffset(0)] public MouseInput Mouse; }
    [StructLayout(LayoutKind.Sequential)] internal struct KeyboardInput { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseInput { public int X, Y; public uint MouseData, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr data);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr data);
}
