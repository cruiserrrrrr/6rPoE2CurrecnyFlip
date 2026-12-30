using System.IO;
using System.Windows;
using Exchange.Core;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private ApplicationPreferences applicationPreferences = new();
    internal HotkeyBindings CurrentHotkeys => applicationPreferences.Bindings;

    private void InitializeHotkeys()
    {
        applicationPreferences = diagnosticMode ? new() : ApplicationPreferences.Load();
        ItemHotkey.Recorded += chord => ApplyHotkeys(CurrentHotkeys with { Item = chord });
        CaptureHotkey.Recorded += chord => ApplyHotkeys(CurrentHotkeys with { Capture = chord });
        RefreshHotkeys();
    }

    private void RefreshHotkeys()
    {
        ItemHotkey.SetChord(CurrentHotkeys.Item);
        CaptureHotkey.SetChord(CurrentHotkeys.Capture);
        L10n.SetHotkeyLabels(CurrentHotkeys.Capture.Display, CurrentHotkeys.Item.Display);
        tray?.RefreshLanguage();
    }

    internal bool ApplyHotkeys(HotkeyBindings next)
    {
        LocalizedMessage? error = next.ValidationKey is { } key ? new(key) : null;
        if (error is null && hotkey is not null) hotkey.TryApply(next, out error);
        if (error is not null)
        {
            HotkeyStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Warning");
            Loc.Text(HotkeyStatus, () => error.Text);
            RefreshHotkeys();
            return false;
        }
        var previous = applicationPreferences;
        var updated = previous with { Hotkeys = next, Language = L10n.Language };
        try
        {
            if (!diagnosticMode) updated.Save();
            applicationPreferences = updated;
            RefreshHotkeys();
            HotkeyStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Accent");
            Loc.Text(HotkeyStatus, () => L10n.Get("Shell.HotkeySaved"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hotkey?.TryApply(previous.Bindings, out _);
            RefreshHotkeys();
            HotkeyStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Warning");
            Loc.Text(HotkeyStatus, () => L10n.Get("Shell.HotkeySaveFailed", LocalizedError.Message(ex)));
            return false;
        }
    }

    private void ResetHotkeysClick(object sender, RoutedEventArgs e) => ApplyHotkeys(HotkeyBindings.Default);
}
