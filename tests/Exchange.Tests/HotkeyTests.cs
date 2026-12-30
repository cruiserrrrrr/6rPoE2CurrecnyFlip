using System.Text.Json;
using Exchange.Core;

namespace Exchange.Tests;

public sealed class HotkeyTests
{
    [Fact]
    public void DefaultsAndCustomBindingsRoundTrip()
    {
        Assert.Null(HotkeyBindings.Default.ValidationKey);
        Assert.Equal("Alt+V", HotkeyBindings.Default.Capture.Display);
        Assert.Equal("Ctrl+D", HotkeyBindings.Default.Item.Display);
        var custom = new HotkeyBindings(new(0, 0x75), new(6, 0x51));
        Assert.Null(custom.ValidationKey);
        Assert.Equal(custom, JsonSerializer.Deserialize<HotkeyBindings>(JsonSerializer.Serialize(custom)));
        Assert.Equal("Ctrl+Shift+Q", custom.Item.Display);
        Assert.Equal(new[] { new HotkeyChord(0, 0x75), new HotkeyChord(1, 0x75) }, custom.CaptureGestures);
    }

    [Theory]
    [InlineData(0, 0x41)] [InlineData(8, 0x41)] [InlineData(1, 0x73)]
    [InlineData(2, 0x1B)] [InlineData(0, 0x7B)] [InlineData(3, 0x2E)]
    [InlineData(2, 0x43)] [InlineData(3, 0x43)] [InlineData(4, 0x10)]
    public void UnsafeOrIncompleteGesturesAreRejected(uint modifiers, uint key) =>
        Assert.False(new HotkeyChord(modifiers, key).IsValid);

    [Fact]
    public void DuplicateIncludesCaptureWithAltHeld()
    {
        Assert.Equal("Shell.HotkeyDuplicate", new HotkeyBindings(new(2, 0x47), new(3, 0x47)).ValidationKey);
        Assert.Equal("Shell.HotkeyDuplicate", new HotkeyBindings(new(2, 0x47), new(2, 0x47)).ValidationKey);
        Assert.Equal("Shell.HotkeyInvalid", new HotkeyBindings(new(0, 0x73), HotkeyBindings.Default.Item).ValidationKey);
    }
}
