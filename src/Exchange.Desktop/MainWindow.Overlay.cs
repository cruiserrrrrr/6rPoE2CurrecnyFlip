using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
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
    private double compactWidth = 448, compactHeight = 692;
    private double? settingsLeft, settingsTop;
    private SettingsWindow? settingsWindow;
    internal SettingsWindow? GlobalSettingsWindow => settingsWindow;
    private bool routeFiltersOpen;
    private readonly DispatcherTimer preferenceTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string OverlayPath => Path.Combine(Path.GetDirectoryName(workspacePath)!, "overlay.json");
    private sealed record OverlayPreferences(double Left, double Top, double Width, double Height, double Opacity, bool Collapsed, double? SettingsLeft = null, double? SettingsTop = null);

    private void InitializeOverlay(bool diagnostics)
    {
        diagnosticMode = diagnostics;
        SetEditor(new BookEditor());
        OverlayBody.Children.Remove(GlobalSettingsContent);
        GlobalSettingsContent.Visibility = Visibility.Visible;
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
        RouteContentScroll.SizeChanged += (_, _) => FitRouteList();
        preferenceTimer.Tick += (_, _) => { preferenceTimer.Stop(); SaveOverlayPreferences(); };
        Closed += (_, _) => { preferenceTimer.Stop(); SaveOverlayPreferences(); settingsWindow?.DisposeWindow(); overlay?.Dispose(); tray?.Dispose(); };
    }

    private void SetEditor(BookEditor value)
    {
        editor = value;
        ReviewHost.Content = value;
        value.Confirmed += async (_, _) =>
        {
            if (captureBusy || updateRestarting) { Loc.Text(value.ErrorLabel, () => L10n.Get("Shell.WaitForCapture")); return; }
            if (value.Result is not { } book) return;
            value.ConfirmButton.IsEnabled = false;
            try
            {
                if (await AcceptBookAsync(value, book) && ReferenceEquals(editor, value))
                {
                    Loc.Set(ReviewTab, HeaderedContentControl.HeaderProperty, () => L10n.Get("Shell.Review"));
                    OverlayTabs.SelectedItem = activeScan is null ? RoutesTab : DiscoveryTab;
                    SetEditor(new BookEditor());
                }
            }
            finally { value.ConfirmButton.IsEnabled = true; }
        };
    }

    internal void HideOverlay() { SetSettingsOpen(false); if (overlay is null) Hide(); else overlay.Hide(); }

    private void OpenFromTray(bool settings)
    {
        if (!Exchange.Desktop.Capture.GameWindow.BringToFront())
        {
            tray?.Notify(L10n.Get("Shell.LaunchGame"));
            return;
        }
        if (settings) SetSettingsOpen(true); else ShowOverlay();
    }

    private void ShowOverlay()
    {
        SetSettingsOpen(false);
        SetRouteFiltersOpen(false);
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

    private void SetOverlayStatus(Func<string> shortText, Func<string> detail)
    {
        Loc.Text(CompactStatus, shortText);
        Loc.Text(StatusLabel, detail);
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
        BeginAnimation(HeightProperty, null);
        BeginAnimation(WidthProperty, null);
        var fromHeight = Height;
        var fromWidth = Width;
        if (value) { compactWidth = Width; compactHeight = Height; }
        collapsed = value;
        MinHeight = 34; MinWidth = 124;
        Height = value ? 34 : compactHeight;
        Width = value ? 124 : compactWidth;
        OverlayBody.Visibility = StatusBar.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        ResizeGrip.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        Loc.Set(CollapseButton, ToolTipProperty, () => L10n.Get(collapsed ? "Shell.ExpandPanel" : "Shell.CollapsePanel"));
        Loc.Set(CollapseButton, System.Windows.Automation.AutomationProperties.NameProperty, () => L10n.Get(collapsed ? "Shell.ExpandPanel" : "Shell.CollapsePanel"));
        CollapseGlyph.Data = System.Windows.Media.Geometry.Parse(value ? "M 1,6 H 11 M 6,1 V 11" : "M 1,6 H 11");
        void Finish()
        {
            if (collapsed != value) return;
            MinHeight = value ? 34 : 520;
            MinWidth = value ? 124 : 448;
            overlay?.KeepOnScreen();
            QueuePreferences();
        }
        if (!InterfaceMotion.Enabled || !IsLoaded) { Finish(); return; }
        foreach (var (property, from, to) in new[] { (HeightProperty, fromHeight, Height), (WidthProperty, fromWidth, Width) })
        {
            var resize = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            if (property == HeightProperty) resize.Completed += (_, _) => Finish();
            BeginAnimation(property, resize, HandoffBehavior.SnapshotAndReplace);
        }
        if (!value) InterfaceMotion.FadeIn(OverlayBody);
    }

    private void FitRouteList()
    {
        // One outer viewport keeps the selected route and its instructions
        // reachable at compact sizes. Only a long result list needs its own
        // scrolling; a single card takes exactly the space it needs.
        ResultsGrid.MaxHeight = Math.Max(160, RouteContentScroll.ActualHeight * .55);
    }

    internal void SetRouteFiltersOpen(bool value)
    {
        if (value && collapsed) SetCollapsed(false);
        routeFiltersOpen = value;
        SettingsPane.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        OverlayTabs.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        InterfaceMotion.FadeIn(value ? SettingsPane : OverlayTabs);
        if (!value && searchDirty && document is not null) _ = RunSearch(automatic: true);
    }

    internal void SetSettingsOpen(bool value)
    {
        if (!value)
        {
            settingsOpen = false;
            settingsWindow?.HidePanel();
            return;
        }
        if (settingsWindow is null)
        {
            var anchor = priceCheck?.IsVisible == true ? (Window)priceCheck : this;
            settingsWindow = new SettingsWindow
            {
                Left = settingsLeft ?? anchor.Left + 48,
                Top = settingsTop ?? anchor.Top + 24,
                PanelOpacity = OpacitySlider.Value
            };
            settingsWindow.ContentHost.Content = GlobalSettingsContent;
            settingsWindow.Dismissed += () => { settingsOpen = false; QueuePreferences(); };
            settingsWindow.LocationChanged += (_, _) => QueuePreferences();
        }
        settingsOpen = true;
        settingsWindow.Present();
    }

    internal void SelectSettingsTab(string key)
    {
        GlobalSettingsContent.SelectedItem = key switch
        {
            "updates" => UpdatesSettingsTab,
            "overlay" => OverlaySettingsTab,
            "keys" => KeysSettingsTab,
            "data" => DataSettingsTab,
            _ => GeneralSettingsTab
        };
    }

    private void CollapseClick(object sender, RoutedEventArgs e) => SetCollapsed(!collapsed);
    private void SettingsClick(object sender, RoutedEventArgs e) => SetSettingsOpen(!settingsOpen);
    private void RouteFiltersClick(object sender, RoutedEventArgs e) => SetRouteFiltersOpen(!routeFiltersOpen);
    private void ReturnGameClick(object sender, RoutedEventArgs e) { HideOverlay(); Exchange.Desktop.Capture.GameWindow.BringToFront(); }
    private void ExitClick(object sender, RoutedEventArgs e) => Close();
    private void OverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || CalibrationHost.Visibility == Visibility.Visible) return;
        if (settingsOpen) SetSettingsOpen(false); else if (routeFiltersOpen) SetRouteFiltersOpen(false); else SetCollapsed(true);
        e.Handled = true;
    }
    private void OverlayOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!moving) Opacity = e.NewValue;
        if (priceCheck is not null) priceCheck.Opacity = e.NewValue;
        if (settingsWindow is not null) { settingsWindow.PanelOpacity = e.NewValue; settingsWindow.Opacity = e.NewValue; }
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
            settingsLeft = value.SettingsLeft is { } sx && double.IsFinite(sx) ? sx : null;
            settingsTop = value.SettingsTop is { } sy && double.IsFinite(sy) ? sy : null;
            OpacitySlider.Value = Math.Clamp(value.Opacity, .55, 1);
            SetCollapsed(value.Collapsed);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { Loc.Text(StatusLabel, () => L10n.Get("Shell.PositionReset") + LocalizedError.Message(ex)); }
    }
    private void SaveOverlayPreferences()
    {
        if (!overlayLoaded || diagnosticMode) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OverlayPath)!);
            var value = new OverlayPreferences(Left, Top, collapsed ? compactWidth : Width,
                collapsed ? compactHeight : Height, OpacitySlider.Value, collapsed,
                settingsWindow?.Left ?? settingsLeft, settingsWindow?.Top ?? settingsTop);
            File.WriteAllText(OverlayPath + ".tmp", JsonSerializer.Serialize(value));
            File.Move(OverlayPath + ".tmp", OverlayPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Loc.Text(StatusLabel, () => L10n.Get("Shell.PositionSaveFailed") + LocalizedError.Message(ex)); }
    }
}
