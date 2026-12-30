using Exchange.Core.Localization;
using System.Diagnostics;

namespace Exchange.Infrastructure.Items;

public readonly record struct CopyKey(ushort Code, bool Up = false);

public static class ItemCopyGesture
{
    // Borrow physically held modifiers without injecting their release. One C
    // press is one copy action, including when Ctrl+D is still physically held.
    public static IReadOnlyList<CopyKey> Create(bool controlHeld, bool altHeld, bool leftShiftHeld = false, bool rightShiftHeld = false)
    {
        var keys = new List<CopyKey>();
        // Shift changes the game copy command. Temporarily release only the held
        // Shift keys in the same input batch, then restore their exact sides.
        if (leftShiftHeld) keys.Add(new(0xA0, true));
        if (rightShiftHeld) keys.Add(new(0xA1, true));
        if (!controlHeld) keys.Add(new(0x11));
        if (!altHeld) keys.Add(new(0x12));
        keys.Add(new(0x43)); keys.Add(new(0x43, true));
        if (!altHeld) keys.Add(new(0x12, true));
        if (!controlHeld) keys.Add(new(0x11, true));
        if (leftShiftHeld) keys.Add(new(0xA0));
        if (rightShiftHeld) keys.Add(new(0xA1));
        return keys;
    }

    public static IReadOnlyList<CopyKey> ReleasePending(IReadOnlyList<CopyKey> keys, int inserted)
    {
        var initial = keys.GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First().Up);
        var current = new Dictionary<ushort, bool>(initial);
        foreach (var key in keys.Take(Math.Clamp(inserted, 0, keys.Count))) current[key.Code] = !key.Up;
        return initial.Reverse().Where(k => current[k.Key] != k.Value).Select(k => new CopyKey(k.Key, !k.Value)).ToArray();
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
        if (game == 0 || !platform.IsGame(game)) throw LocalizedError.Create(text => new InvalidOperationException(text), "Engine.HoverItem");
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
        throw LocalizedError.Create(text => new InvalidOperationException(text), "Engine.ItemNotCopied");

        void CheckFocus()
        {
            token.ThrowIfCancellationRequested();
            if (platform.ForegroundWindow != game) throw LocalizedError.Create(text => new InvalidOperationException(text), "Engine.CopyFocusLost");
        }
    }

    private static void ValidateItemText(string text)
    {
        if (text.Length is < 20 or > 100_000 || text.Contains('\0') || !text.StartsWith("Item Class: ", StringComparison.Ordinal) ||
            !text.Replace("\r", "").Split('\n').Any(l => l.StartsWith("Rarity: ", StringComparison.Ordinal)))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Engine.CopiedNotItem");
    }
}
