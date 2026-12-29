using System.Diagnostics;

namespace Exchange.Infrastructure.Items;

public readonly record struct CopyKey(ushort Code, bool Up = false);

public static class ItemCopyGesture
{
    // Borrow physically held modifiers without injecting their release. One C
    // press is one copy action, including when Ctrl+D is still physically held.
    public static IReadOnlyList<CopyKey> Create(bool controlHeld, bool altHeld)
    {
        var keys = new List<CopyKey>();
        if (!controlHeld) keys.Add(new(0x11));
        if (!altHeld) keys.Add(new(0x12));
        keys.Add(new(0x43)); keys.Add(new(0x43, true));
        if (!altHeld) keys.Add(new(0x12, true));
        if (!controlHeld) keys.Add(new(0x11, true));
        return keys;
    }

    public static IReadOnlyList<CopyKey> ReleasePending(IReadOnlyList<CopyKey> keys, int inserted)
    {
        var down = new List<ushort>();
        foreach (var key in keys.Take(Math.Clamp(inserted, 0, keys.Count)))
            if (key.Up) down.Remove(key.Code); else down.Add(key.Code);
        return down.AsEnumerable().Reverse().Select(k => new CopyKey(k, true)).ToArray();
    }
}

public interface IItemCopyPlatform
{
    nint ForegroundWindow { get; }
    bool IsGame(nint window);
    uint ClipboardSequence { get; }
    void SendCopy();
    bool TryOpenClipboard();
    bool HasUnicodeText { get; }
    string ReadUnicodeText();
    void CloseClipboard();
}

public static class ItemCopyOperation
{
    public static async Task<string> ReadOnceAsync(IItemCopyPlatform platform, CancellationToken token, TimeSpan? timeout = null)
    {
        token.ThrowIfCancellationRequested();
        var game = platform.ForegroundWindow;
        if (game == 0 || !platform.IsGame(game)) throw new InvalidOperationException("Наведи курсор на предмет в Path of Exile 2 и нажми Ctrl+D.");
        var sequence = platform.ClipboardSequence;
        CheckFocus();
        platform.SendCopy();
        var elapsed = Stopwatch.StartNew();
        var limit = timeout ?? TimeSpan.FromSeconds(2);
        do
        {
            CheckFocus();
            if (platform.ClipboardSequence != sequence && platform.TryOpenClipboard())
                try
                {
                    CheckFocus();
                    if (platform.ClipboardSequence != sequence && platform.HasUnicodeText)
                    {
                        // Clipboard ownership is not reliable provenance: Windows may
                        // retain copied data after its owner window has gone away.
                        var text = platform.ReadUnicodeText();
                        CheckFocus();
                        ValidateItemText(text);
                        return text;
                    }
                }
                finally { platform.CloseClipboard(); }
            await Task.Delay(20, token);
        } while (elapsed.Elapsed < limit);
        throw new InvalidOperationException("Предмет не скопирован. Наведи курсор на сам предмет и нажми Ctrl+D. Старый текст буфера не используется.");

        void CheckFocus()
        {
            token.ThrowIfCancellationRequested();
            if (platform.ForegroundWindow != game) throw new InvalidOperationException("Копирование отменено: игра потеряла фокус. Повтори Ctrl+D в игре.");
        }
    }

    private static void ValidateItemText(string text)
    {
        if (text.Length is < 20 or > 100_000 || text.Contains('\0') || !text.StartsWith("Item Class: ", StringComparison.Ordinal) ||
            !text.Replace("\r", "").Split('\n').Any(l => l.StartsWith("Rarity: ", StringComparison.Ordinal)))
            throw new InvalidDataException("Скопирован не предмет PoE2. Наведи курсор на предмет в английском клиенте игры и нажми Ctrl+D.");
    }
}
