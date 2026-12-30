using Exchange.Infrastructure.Items;

namespace Exchange.Tests;

public sealed class ItemCopyTests
{
    private const string Item = "Item Class: Rings\nRarity: Rare\nPhoenix Grasp\nSapphire Ring\n--------\nItem Level: 79";

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void CopyPreservesHeldModifiers(bool control, bool alt)
    {
        var keys = ItemCopyGesture.Create(control, alt);
        Assert.Equal(1, keys.Count(k => k == new CopyKey(0x43)));
        Assert.Equal(1, keys.Count(k => k == new CopyKey(0x43, true)));
        Assert.Equal(control ? 0 : 2, keys.Count(k => k.Code == 0x11));
        Assert.Equal(alt ? 0 : 2, keys.Count(k => k.Code == 0x12));
        Assert.DoesNotContain(keys, k => k.Code == 0x44);
        for (var sent = 0; sent <= keys.Count; sent++)
        {
            var cleanup = ItemCopyGesture.ReleasePending(keys, sent);
            Assert.All(cleanup, k => Assert.True(k.Up));
            if (control) Assert.DoesNotContain(cleanup, k => k.Code == 0x11);
            if (alt) Assert.DoesNotContain(cleanup, k => k.Code == 0x12);
            var held = new HashSet<ushort>();
            foreach (var k in keys.Take(sent).Concat(cleanup)) if (k.Up) held.Remove(k.Code); else held.Add(k.Code);
            Assert.Empty(held);
        }
    }
    [Theory]
    [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void ShiftGesturesRestoreHeldKeysEvenOnPartialInput(bool left, bool right)
    {
        var initial = new HashSet<ushort>();
        if (left) initial.Add(0xA0);
        if (right) initial.Add(0xA1);
        var keys = ItemCopyGesture.Create(false, false, left, right);
        for (var sent = 0; sent <= keys.Count; sent++)
        {
            var held = new HashSet<ushort>(initial);
            foreach (var key in keys.Take(sent).Concat(ItemCopyGesture.ReleasePending(keys, sent)))
                if (key.Up) held.Remove(key.Code); else held.Add(key.Code);
            Assert.True(held.SetEquals(initial));
        }
        var duringCopy = new HashSet<ushort>(initial);
        foreach (var key in keys.TakeWhile(k => k.Code != 0x43))
            if (key.Up) duringCopy.Remove(key.Code); else duringCopy.Add(key.Code);
        Assert.DoesNotContain((ushort)0xA0, duringCopy); Assert.DoesNotContain((ushort)0xA1, duringCopy);
        Assert.Contains((ushort)0x11, duringCopy); Assert.Contains((ushort)0x12, duringCopy);
    }

    [Fact] public async Task FreshItemIsCopiedOnceAndReadOnce()
    {
        var platform = new Platform();
        Assert.Equal(Item, await ItemCopyOperation.ReadOnceAsync(platform, default));
        Assert.Equal(1, platform.Sends); Assert.Equal(1, platform.Reads); Assert.Equal(1, platform.Closes);
    }
    [Fact] public async Task UnchangedClipboardIsNeverRead()
    {
        var p = new Platform { ChangeOnCopy = false };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ItemCopyOperation.ReadOnceAsync(p, default, TimeSpan.FromMilliseconds(30)));
        Assert.Equal(1, p.Sends); Assert.Equal(0, p.Reads);
    }
    [Fact] public async Task BusyClipboardRetriesWithoutRepeatingInput()
    {
        var p = new Platform { Busy = 2 };
        Assert.Equal(Item, await ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(1, p.Sends); Assert.Equal(1, p.Reads); Assert.Equal(1, p.Closes);
    }
    [Fact] public async Task EmptyThenRenderedClipboardIsAccepted()
    {
        var p = new Platform { Empty = 1 };
        Assert.Equal(Item, await ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(1, p.Sends); Assert.Equal(1, p.Reads); Assert.Equal(2, p.Closes);
    }
    [Fact] public async Task FocusLossCancelsWithoutReading()
    {
        var p = new Platform { AfterCopy = p => p.ForegroundWindow = 2 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(0, p.Reads);
    }
    [Fact] public async Task FocusLossWhileReadingDiscardsTextAndClosesClipboard()
    {
        var p = new Platform { OnRead = p => p.ForegroundWindow = 2 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(1, p.Closes);
    }
    [Fact] public async Task NonItemTextIsRejectedAndClipboardClosed()
    {
        var p = new Platform { Text = "unrelated application text" };
        await Assert.ThrowsAsync<InvalidDataException>(() => ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(1, p.Closes);
    }
    [Fact] public async Task ReadFailureStillUnlocksClipboard()
    {
        var p = new Platform { OnRead = _ => throw new IOException("test") };
        await Assert.ThrowsAsync<IOException>(() => ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(1, p.Closes);
    }
    [Fact] public async Task CancellationBeforeCopySendsNoKeys()
    {
        var p = new Platform(); using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ItemCopyOperation.ReadOnceAsync(p, cancel.Token));
        Assert.Equal(0, p.Sends); Assert.Equal(0, p.Reads);
    }
    [Fact] public async Task RecopyingSameItemUsesFreshSequence()
    {
        var p = new Platform();
        Assert.Equal(await ItemCopyOperation.ReadOnceAsync(p, default), await ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(2, p.Sends); Assert.Equal(2, p.Reads);
    }
    [Fact] public async Task NonGameDoesNotCopy()
    {
        var p = new Platform { ForegroundWindow = 2 };
        await Assert.ThrowsAsync<InvalidOperationException>(() => ItemCopyOperation.ReadOnceAsync(p, default));
        Assert.Equal(0, p.Sends);
    }
    private sealed class Platform : IItemCopyPlatform
    {
        public nint ForegroundWindow { get; set; } = 1;
        public bool IsGame(nint window) => window == 1;
        public uint ClipboardSequence { get; set; } = 42;
        public bool ChangeOnCopy = true;
        public int Sends, Reads, Closes, Busy, Empty;
        public string Text = Item;
        public Action<Platform>? AfterCopy, OnRead;
        public void SendCopy() { Sends++; if (ChangeOnCopy) ClipboardSequence++; AfterCopy?.Invoke(this); }
        public bool TryOpenClipboard() => Busy-- <= 0;
        public bool HasUnicodeText => Empty-- <= 0;
        public string ReadUnicodeText() { Reads++; OnRead?.Invoke(this); return Text; }
        public void CloseClipboard() => Closes++;
    }
}
