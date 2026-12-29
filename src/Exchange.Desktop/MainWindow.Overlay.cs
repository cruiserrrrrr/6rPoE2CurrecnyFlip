using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media.Animation;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private OverlayWindowController? overlay;
    private TrayIcon? tray;
    private BookEditor editor = null!;
    private bool diagnosticMode;
    private bool collapsed;
    private bool settingsOpen;
    private bool moving;
    private bool overlayLoaded;
    private double compactWidth = 504, compactHeight = 692;
    private double compactLeft, compactTop;
    private readonly DispatcherTimer preferenceTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string OverlayPath => Path.Combine(Path.GetDirectoryName(workspacePath)!, "overlay.json");
    private sealed record OverlayPreferences(double Left, double Top, double Width, double Height, double Opacity, bool Collapsed);

    private void InitializeOverlay(bool diagnostics)
    {
        diagnosticMode = diagnostics;
        SetEditor(new BookEditor());
        SourceInitialized += (_, _) =>
        {
            try
            {
                overlay = new OverlayWindowController(this);
                if (!diagnosticMode) tray = new TrayIcon(this, () => OpenFromTray(false), () => OpenFromTray(true), () => Application.Current.Shutdown());
            }
            catch (Exception ex) { Error(ex); }
        };
        Loaded += (_, _) =>
        {
            if (!diagnosticMode) LoadOverlayPreferences();
            overlay?.KeepOnScreen();
            overlayLoaded = true;
        };
        LocationChanged += (_, _) => QueuePreferences();
        SizeChanged += (_, _) => QueuePreferences();
        preferenceTimer.Tick += (_, _) => { preferenceTimer.Stop(); SaveOverlayPreferences(); };
        Closed += (_, _) => { preferenceTimer.Stop(); SaveOverlayPreferences(); overlay?.Dispose(); tray?.Dispose(); };
    }

    private void SetEditor(BookEditor value)
    {
        editor = value;
        ReviewHost.Content = value;
        value.Confirmed += async (_, _) =>
        {
            if (captureBusy || updateRestarting) { value.ErrorLabel.Text = "Дождись завершения текущего снимка"; return; }
            if (value.Result is not { } book) return;
            value.ConfirmButton.IsEnabled = false;
            try
            {
                if (await AcceptBookAsync(value, book) && ReferenceEquals(editor, value))
                {
                    ReviewTab.Header = "Проверка";
                    OverlayTabs.SelectedItem = activeScan is null ? RoutesTab : DiscoveryTab;
                    SetEditor(new BookEditor());
                }
            }
            finally { value.ConfirmButton.IsEnabled = true; }
        };
    }

    internal void HideOverlay() { if (overlay is null) Hide(); else overlay.Hide(); }

    private void OpenFromTray(bool settings)
    {
        SetSettingsOpen(settings);
        if (Exchange.Desktop.Capture.GameWindow.BringToFront()) ShowOverlay();
        else tray?.Notify("Запусти Path of Exile 2. Панель появится поверх игры.");
    }

    private void ShowOverlay()
    {
        priceCheck?.HidePanel();
        overlay?.ShowWithoutActivation();
        if (overlay is null) Show();
    }

    internal T WithOverlayHidden<T>(Func<T> capture)
    {
        try
        {
            HideOverlay();
            priceCheck?.HidePanel();
            OverlayWindowController.FlushHiddenWindow();
            return capture();
        }
        finally { ShowOverlay(); }
    }

    private void SetOverlayStatus(string shortText, string detail)
    {
        CompactStatus.Text = shortText;
        StatusLabel.Text = detail;
    }

    private void DragOverlay(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        moving = true;
        Opacity = 0.55;
        try { DragMove(); }
        catch (InvalidOperationException) { }
        finally
        {
            moving = false;
            Opacity = OpacitySlider.Value;
            overlay?.KeepOnScreen();
            QueuePreferences();
        }
    }

    private void ResizeOverlay(object sender, DragDeltaEventArgs e)
    {
        if (collapsed) return;
        BeginAnimation(HeightProperty, null);
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
        overlay?.KeepOnScreen();
    }

    internal void SetCollapsed(bool value)
    {
        if (collapsed == value) return;
        if (settingsOpen) SetSettingsOpen(false);
        var fromHeight = Height;
        if (value)
        {
            compactWidth = Width;
            compactHeight = (double)GetAnimationBaseValue(HeightProperty);
        }
        collapsed = value;
        BeginAnimation(HeightProperty, null);
        MinHeight = 50;
        Height = value ? 50 : compactHeight;
        OverlayBody.Visibility = StatusBar.Visibility = Visibility.Visible;
        ResizeGrip.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        CollapseButton.ToolTip = value ? "Развернуть панель" : "Свернуть панель";
        void Finish()
        {
            if (collapsed != value) return;
            OverlayBody.Visibility = StatusBar.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            MinHeight = value ? 50 : 520;
            OverlayBody.BeginAnimation(OpacityProperty, null);
            StatusBar.BeginAnimation(OpacityProperty, null);
            OverlayBody.Opacity = StatusBar.Opacity = 1;
            overlay?.KeepOnScreen();
            QueuePreferences();
        }
        if (!InterfaceMotion.Enabled || !IsLoaded) { Finish(); return; }
        var resize = new DoubleAnimation(fromHeight, Height, TimeSpan.FromMilliseconds(200))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        resize.Completed += (_, _) => Finish();
        BeginAnimation(HeightProperty, resize, HandoffBehavior.SnapshotAndReplace);
        foreach (var element in new UIElement[] { OverlayBody, StatusBar })
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(value ? 1 : 0, value ? 0 : 1, TimeSpan.FromMilliseconds(160))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    internal void SetSettingsOpen(bool value)
    {
        if (settingsOpen == value) return;
        if (collapsed) SetCollapsed(false);
        BeginAnimation(HeightProperty, null);
        OverlayBody.BeginAnimation(OpacityProperty, null);
        StatusBar.BeginAnimation(OpacityProperty, null);
        OverlayBody.Visibility = StatusBar.Visibility = Visibility.Visible;
        OverlayBody.Opacity = StatusBar.Opacity = 1;
        MinHeight = 520;
        if (value)
        {
            compactWidth = Width; compactHeight = Height;
            compactLeft = Left; compactTop = Top;
        }
        settingsOpen = value;
        SettingsPane.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        InterfaceMotion.FadeIn(value ? SettingsPane : OverlayTabs);
        OverlayTabs.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        MinWidth = value ? 720 : 448;
        Width = value ? 840 : compactWidth;
        Height = value ? Math.Max(720, compactHeight) : compactHeight;
        if (!value) { Left = compactLeft; Top = compactTop; }
        overlay?.KeepOnScreen();
        if (!value && searchDirty && document is not null) _ = RunSearch(automatic: true);
    }

    private void CollapseClick(object sender, RoutedEventArgs e) => SetCollapsed(!collapsed);
    private void SettingsClick(object sender, RoutedEventArgs e) => SetSettingsOpen(!settingsOpen);
    private void ExitClick(object sender, RoutedEventArgs e) => Close();
    private void OverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || CalibrationHost.Visibility == Visibility.Visible) return;
        if (settingsOpen) SetSettingsOpen(false); else SetCollapsed(true);
        e.Handled = true;
    }
    private void OverlayOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!moving) Opacity = e.NewValue;
        QueuePreferences();
    }
    private void QueuePreferences()
    {
        if (!overlayLoaded || diagnosticMode) return;
        preferenceTimer.Stop(); preferenceTimer.Start();
    }
    private void LoadOverlayPreferences()
    {
        try
        {
            if (!File.Exists(OverlayPath))
            {
                Left = Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width - 32);
                Top = SystemParameters.WorkArea.Top + 48;
                return;
            }
            var value = JsonSerializer.Deserialize<OverlayPreferences>(File.ReadAllText(OverlayPath));
            if (value is null || !new[] { value.Left, value.Top, value.Width, value.Height, value.Opacity }.All(double.IsFinite)) return;
            Width = compactWidth = Math.Clamp(value.Width, 448, 1200);
            Height = compactHeight = Math.Clamp(value.Height, 520, 1400);
            Left = value.Left; Top = value.Top;
            OpacitySlider.Value = Math.Clamp(value.Opacity, .55, 1);
            SetCollapsed(value.Collapsed);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { StatusLabel.Text = "Положение панели сброшено: " + ex.Message; }
    }
    private void SaveOverlayPreferences()
    {
        if (!overlayLoaded || diagnosticMode) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OverlayPath)!);
            var value = new OverlayPreferences(settingsOpen ? compactLeft : Left, settingsOpen ? compactTop : Top, settingsOpen || collapsed ? compactWidth : Width,
                settingsOpen || collapsed ? compactHeight : Height, OpacitySlider.Value, collapsed);
            File.WriteAllText(OverlayPath + ".tmp", JsonSerializer.Serialize(value));
            File.Move(OverlayPath + ".tmp", OverlayPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { StatusLabel.Text = "Не удалось сохранить положение панели: " + ex.Message; }
    }
}
