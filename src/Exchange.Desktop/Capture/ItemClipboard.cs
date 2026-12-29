using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace Exchange.Desktop.Capture;

internal static class ItemClipboard
{
    // One manually invoked copy action. We watch only the sequence counter while
    // waiting, then read the new text once. No clipboard history or restoration.
    public static async Task<string> CopyHoveredAsync(CancellationToken token)
    {
        var game = GetForegroundWindow();
        if (!GameWindow.IsGame(game)) throw new InvalidOperationException("Наведи курсор на предмет в Path of Exile 2 и нажми Ctrl+D.");
        GetWindowThreadProcessId(game, out var process);
        var until = DateTime.UtcNow.AddSeconds(3);
        while (new[] { 0x11, 0x12, 0x10, 0x44, 0x5B, 0x5C }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0))
        {
            token.ThrowIfCancellationRequested();
            if (GetForegroundWindow() != game) throw new InvalidOperationException("Копирование отменено: игра потеряла фокус.");
            if (DateTime.UtcNow >= until) throw new InvalidOperationException("Отпусти клавиши после Ctrl+D и попробуй снова.");
            await Task.Delay(15, token);
        }
        if (GetForegroundWindow() != game) throw new InvalidOperationException("Копирование отменено: игра потеряла фокус.");
        var sequence = GetClipboardSequenceNumber();
        var inputs = CopyInputs();
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeInput>()) != inputs.Length)
        {
            // Release our modifiers on a partial native failure; never repeat the copy.
            _ = SendInput(3, [Key(0x43, true), Key(0x12, true), Key(0x11, true)], Marshal.SizeOf<NativeInput>());
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Игра не приняла команду копирования предмета.");
        }
        until = DateTime.UtcNow.AddSeconds(2);
        while (GetClipboardSequenceNumber() == sequence || !OpenClipboard(IntPtr.Zero))
        {
            token.ThrowIfCancellationRequested();
            if (GetForegroundWindow() != game) throw new InvalidOperationException("Копирование отменено: игра потеряла фокус.");
            if (DateTime.UtcNow >= until) throw new InvalidOperationException("Предмет не скопирован. Наведи курсор на предмет, а не на его подсказку, и нажми Ctrl+D.");
            await Task.Delay(20, token);
        }
        try
        {
            token.ThrowIfCancellationRequested();
            GetWindowThreadProcessId(GetClipboardOwner(), out var owner);
            if (GetForegroundWindow() != game || owner != process || GetClipboardSequenceNumber() == sequence)
                throw new InvalidOperationException("Буфер изменило другое окно. Повтори Ctrl+D над предметом в игре.");
            if (!IsClipboardFormatAvailable(13)) throw new InvalidDataException("Игра не скопировала текст предмета.");
            var data = GetClipboardData(13);
            var length = (long)GlobalSize(data);
            if (data == IntPtr.Zero || length < 2 || length > 200_002) throw new InvalidDataException("Неверный размер текста предмета.");
            var memory = GlobalLock(data);
            if (memory == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var chars = new char[length / 2]; Marshal.Copy(memory, chars, 0, chars.Length);
                var end = Array.IndexOf(chars, '\0');
                if (end < 0 || end > 100_000) throw new InvalidDataException("Неверный текст предмета.");
                return new string(chars, 0, end);
            }
            finally { _ = GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    internal static NativeInput[] CopyInputs() => [Key(0x11), Key(0x12), Key(0x43), Key(0x43, true), Key(0x12, true), Key(0x11, true)];
    private static NativeInput Key(ushort code, bool up = false) => new() { Type = 1, Data = new() { Keyboard = new() { VirtualKey = code, Flags = up ? 2u : 0u } } };
    [StructLayout(LayoutKind.Sequential)] internal struct NativeInput { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputData { [FieldOffset(0)] public KeyboardInput Keyboard; [FieldOffset(0)] public MouseInput Mouse; }
    [StructLayout(LayoutKind.Sequential)] internal struct KeyboardInput { public ushort VirtualKey, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseInput { public int X, Y; public uint MouseData, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr data);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr data);
}
