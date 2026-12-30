using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Exchange.Core;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure;
using Microsoft.Win32;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private bool captureBusy;
    private bool forceCalibration;
    private string ProfilePath => Path.Combine(Path.GetDirectoryName(workspacePath)!, "capture-profile.json");

    private async Task CaptureGameAsync()
    {
        if (captureBusy || itemBusy || updateRestarting) return;
        captureBusy = true;
        try
        {
            // Hide only our overlay, without activating anything else. BitBlt reads
            // the composed screen, so even a translucent panel would corrupt OCR.
            var frame = WithOverlayHidden(WindowCapture.OnceFromForegroundGame);
            SetOverlayStatus("Сканирую…", "Снимок принят · ищу пару и строки стакана…");
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            await ProcessFrameAsync(frame, saveDiagnostics: true);
        }
        catch (Exception ex) { Error(ex); }
        finally { captureBusy = false; }
    }

    private async void ImageOcrClick(object sender, RoutedEventArgs e)
    {
        if (captureBusy || itemBusy || updateRestarting) return;
        var picker = new OpenFileDialog { Filter = "Изображения (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg" };
        if (picker.ShowDialog(this) != true) return;
        captureBusy = true;
        try
        {
            if (new FileInfo(picker.FileName).Length > 30_000_000) throw new InvalidDataException("Изображение больше 30 МБ.");
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(picker.FileName); image.EndInit(); image.Freeze();
            if ((long)image.PixelWidth * image.PixelHeight > 40_000_000) throw new InvalidDataException("Изображение слишком большое.");
            SetSettingsOpen(false);
            SetOverlayStatus("Сканирую…", "Читаю сохранённый снимок…");
            // Preserve a file's timestamp rather than silently making an old screenshot fresh.
            await ProcessFrameAsync(new(image, File.GetLastWriteTimeUtc(picker.FileName)), saveDiagnostics: true);
        }
        catch (Exception ex) { Error(ex); }
        finally { captureBusy = false; }
    }

    private void ResetCalibrationClick(object sender, RoutedEventArgs e)
    {
        forceCalibration = true;
        StatusLabel.Text = "На следующем Alt+V или импорте PNG заново выделишь три области.";
    }

    private async Task ProcessFrameAsync(CapturedFrame frame, bool saveDiagnostics)
    {
        string? savedStem = null;
        if (saveDiagnostics)
        {
            var folder = Path.Combine(Path.GetDirectoryName(workspacePath)!, "captures");
            Directory.CreateDirectory(folder);
            savedStem = Path.Combine(folder, "capture-" + frame.CapturedAt.ToUnixTimeMilliseconds() + "-" + Guid.NewGuid().ToString("N")[..8]);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(frame.Image));
            using var stream = File.Create(savedStem + ".png");
            encoder.Save(stream);
        }
        CaptureProfile? profile = null;
        if (!forceCalibration && File.Exists(ProfilePath))
        {
            try { profile = JsonSerializer.Deserialize<CaptureProfile>(await File.ReadAllTextAsync(ProfilePath)); }
            catch (JsonException) { }
        }
        ExchangeRead? read = null;
        if (!forceCalibration)
        {
            StatusLabel.Text = "Ищу валюты и стакан на снимке…";
            read = await AutomaticExchangeReader.TryReadAsync(frame.Image);
            if (read is null && profile is { Manual: true } && profile.Fits(frame.Image.PixelWidth, frame.Image.PixelHeight))
                read = await AutomaticExchangeReader.ReadProfileAsync(frame.Image, profile);
            if (read is null)
                throw new InvalidOperationException("Не удалось уверенно прочитать валюты и стакан. Удерживай Alt над курсом и повтори Alt+V. Ручная «Калибровка» нужна только если автопоиск не сработал.");
        }
        else
        {
            var selected = await CalibrateInOverlayAsync(frame.Image);
            if (selected is null) { SetOverlayStatus("Отменено", "Калибровка отменена · стакан не добавлен"); return; }
            profile = selected;
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath)!);
            await File.WriteAllTextAsync(ProfilePath, JsonSerializer.Serialize(profile));
            forceCalibration = false;
            read = await AutomaticExchangeReader.ReadProfileAsync(frame.Image, profile);
        }
        var have = read.Have;
        var want = read.Want;
        var table = read.Table;
        if (savedStem is not null)
        {
            await File.WriteAllTextAsync(savedStem + ".txt", $"I Have: {have}\nI Want: {want}\n{table}");
            await File.WriteAllTextAsync(savedStem + ".json", JsonSerializer.Serialize(new
            {
                Version = typeof(App).Assembly.GetName().Version?.ToString(3),
                read.Note, read.Profile, read.Words, read.Attempts, read.CurrencyAttempts
            }));
        }
        SetSettingsOpen(false);
        SetCollapsed(false);
        ShowOverlay();
        var review = new BookEditor();
        review.ApplyOcr(have, want, table, frame.CapturedAt, frame.Image, read.Note, read.Profile);
        if (!string.IsNullOrEmpty(activeScanLeague) && activeScan is not null) review.League.Text = activeScanLeague;
        else if (document is not null) review.League.Text = document.League;
        else if (!string.IsNullOrEmpty(HistoryLeague)) review.League.Text = HistoryLeague;
        SetEditor(review);
        ReviewTab.Header = "Проверка •";
        OverlayTabs.SelectedItem = ReviewTab;
        SetOverlayStatus("Проверь пару", "Снимок распознан · проверь данные и подтверди пару");
    }

    private async Task<CaptureProfile?> CalibrateInOverlayAsync(BitmapSource image)
    {
        SetSettingsOpen(false);
        ShowOverlay();
        SetRouteFiltersOpen(true);
        var completion = new TaskCompletionSource<CaptureProfile?>();
        var calibration = new CalibrationView(image);
        calibration.Completed += (_, _) => completion.TrySetResult(calibration.Profile);
        CalibrationHost.Content = calibration;
        CalibrationHost.Visibility = Visibility.Visible;
        SettingsPane.Visibility = Visibility.Collapsed;
        SettingsButton.IsEnabled = CollapseButton.IsEnabled = false;
        try { return await completion.Task; }
        finally
        {
            CalibrationHost.Content = null;
            CalibrationHost.Visibility = Visibility.Collapsed;
            SettingsButton.IsEnabled = CollapseButton.IsEnabled = true;
            SetRouteFiltersOpen(false);
        }
    }
}
