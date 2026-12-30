using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace Exchange.Desktop;

public partial class SettingsWindow : Window
{
    private OverlayWindowController? overlay;
    private GameClickDismissal? dismissal;
    private bool disposing;
    internal event Action? Dismissed;
    internal double PanelOpacity { get; set; } = .96;

    public SettingsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            overlay = new(this);
            dismissal = new(this, HidePanel);
        };
        Closing += KeepWindow;
        Closed += (_, _) => { dismissal?.Dispose(); overlay?.Dispose(); };
    }

    internal void Present()
    {
        Opacity = PanelOpacity;
        ShowActivated = false;
        if (overlay is null) Show();
        overlay?.ShowWithoutActivation();
        overlay?.KeepOnScreen();
        InterfaceMotion.FadeIn(ContentHost);
    }

    internal void HidePanel()
    {
        if (overlay is null) Hide(); else overlay.Hide();
        Dismissed?.Invoke();
    }

    internal void DisposeWindow()
    {
        disposing = true;
        Close();
    }

    private void KeepWindow(object? sender, CancelEventArgs e)
    {
        if (disposing) return;
        e.Cancel = true;
        HidePanel();
    }

    private void DragSettings(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        Opacity = .55;
        try { DragMove(); }
        catch (InvalidOperationException) { }
        finally { Opacity = PanelOpacity; overlay?.KeepOnScreen(); }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => HidePanel();
    private void SettingsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.FocusedElement is Capture.HotkeyButton { IsRecording: true }) return;
        HidePanel(); e.Handled = true;
    }
}
