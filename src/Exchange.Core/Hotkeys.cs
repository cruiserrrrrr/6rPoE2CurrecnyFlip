namespace Exchange.Core;

// Windows virtual keys and MOD_* bits are persisted, independently of UI language.
public sealed record HotkeyChord(uint Modifiers, uint Key)
{
    public const uint Alt = 1, Control = 2, Shift = 4;
    public bool IsValid => (Modifiers & ~7u) == 0 &&
        (Key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0x70 and <= 0x87 or 0x20 or >= 0x21 and <= 0x28 or 0x2D or 0x2E) &&
        (Modifiers != 0 || Key is >= 0x70 and <= 0x87) &&
        Key != 0x7B && // F12 is reserved by Windows for the debugger.
        !(Key == 0x73 && (Modifiers & Alt) != 0) &&
        !(Key == 0x2E && (Modifiers & (Alt | Control)) == (Alt | Control)) &&
        !(Key == 0x43 && (Modifiers & Control) != 0); // Keep the game's copy gesture available.

    public string Display => string.Join("+", new[]
    {
        (Modifiers & Control) != 0 ? "Ctrl" : null,
        (Modifiers & Alt) != 0 ? "Alt" : null,
        (Modifiers & Shift) != 0 ? "Shift" : null,
        KeyName
    }.Where(s => s is not null));

    private string KeyName => Key switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)Key).ToString(),
        >= 0x70 and <= 0x87 => "F" + (Key - 0x6F),
        >= 0x60 and <= 0x69 => "Num " + (Key - 0x60),
        0x6A => "Num *", 0x6B => "Num +", 0x6C => "Num Separator", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /",
        0x20 => "Space", 0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home",
        0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down", 0x2D => "Insert", 0x2E => "Delete",
        _ => "?"
    };
}

public sealed record HotkeyBindings(HotkeyChord Capture, HotkeyChord Item)
{
    public static HotkeyBindings Default { get; } = new(new(HotkeyChord.Alt, 0x56), new(HotkeyChord.Control, 0x44));
    // Holding Alt is necessary to expose both sides of an order book. Accept it
    // in addition to the chosen shortcut, including when a function key is used.
    public IEnumerable<HotkeyChord> CaptureGestures => new[] { Capture, Capture with { Modifiers = Capture.Modifiers | HotkeyChord.Alt } }.Distinct();
    public string? ValidationKey => !Item.IsValid || CaptureGestures.Any(c => !c.IsValid) ? "Shell.HotkeyInvalid" :
        CaptureGestures.Contains(Item) ? "Shell.HotkeyDuplicate" : null;
}
