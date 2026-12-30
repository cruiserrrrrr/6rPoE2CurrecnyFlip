using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Exchange.Core;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;

namespace Exchange.Desktop.Capture;

public sealed class HotkeyButton : Button
{
    internal bool IsRecording { get; private set; }
    internal HotkeyChord Chord { get; private set; } = HotkeyBindings.Default.Item;
    internal event Action<HotkeyChord>? Recorded;

    public HotkeyButton()
    {
        MinWidth = 160;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Cancel(); };
        Loc.Content(this, () => IsRecording ? L10n.Get("Shell.HotkeyRecording") : Chord.Display);
    }

    internal void SetChord(HotkeyChord chord) { Chord = chord; Cancel(); }
    internal void Cancel()
    {
        IsRecording = false;
        Loc.Content(this, () => Chord.Display);
    }
    protected override void OnClick()
    {
        base.OnClick();
        IsRecording = true;
        Focus(); Keyboard.Focus(this);
        Loc.Content(this, () => L10n.Get("Shell.HotkeyRecording"));
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { Cancel(); base.OnLostKeyboardFocus(e); }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!IsRecording) { base.OnPreviewKeyDown(e); return; }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) { Cancel(); return; }
        e.Handled = true;
        if (key == Key.Escape) { Cancel(); return; }
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = Keyboard.Modifiers;
        uint nativeModifiers = 0;
        if ((modifiers & ModifierKeys.Control) != 0) nativeModifiers |= HotkeyChord.Control;
        if ((modifiers & ModifierKeys.Alt) != 0) nativeModifiers |= HotkeyChord.Alt;
        if ((modifiers & ModifierKeys.Shift) != 0) nativeModifiers |= HotkeyChord.Shift;
        if ((modifiers & ModifierKeys.Windows) != 0) nativeModifiers |= 8;
        Submit(new(nativeModifiers, (uint)KeyInterop.VirtualKeyFromKey(key)));
    }
    internal void Submit(HotkeyChord chord) { Cancel(); Recorded?.Invoke(chord); }
}
