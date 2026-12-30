using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
using System.Windows;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

public partial class App : Application
{
    protected override void OnExit(ExitEventArgs e)
    {
        RapidCaptureReader.Stop();
        NumericOcr.Dispose();
        base.OnExit(e);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        L10n.SetLanguage(e.Args.Any(a => a.EndsWith("self-test", StringComparison.Ordinal)) ? "en" : ApplicationPreferences.Load().Language);
        if (e.Args.Length == 2 && e.Args[0] == "--apply-update")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await UpdateRunner.RunAsync(e.Args[1]));
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--update-probe")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await File.WriteAllTextAsync(e.Args[1], typeof(App).Assembly.GetName().Version!.ToString(3));
            Shutdown(0);
            return;
        }
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, args) =>
            {
                if (ReferenceEquals(sender, args.OriginalSource) && sender is Window window)
                    WindowAppearance.ApplyDarkTitleBar(window);
            }));
        if (e.Args.Length == 3 && e.Args[0] == "--ocr-matrix-self-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = await OcrScenarioDiagnostics.RunAsync(e.Args[1], e.Args[2]);
            Shutdown(exitCode);
            return;
        }
        if (e.Args.Length == 3 && e.Args[0] == "--ocr-fixtures-self-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = await OcrFixtureDiagnostics.RunAsync(e.Args[1], e.Args[2]);
            Shutdown(exitCode);
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--ui-self-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = await UiDiagnostics.RunAsync(e.Args[1]);
            Shutdown(exitCode);
            return;
        }
        if (e.Args.Length is >= 2 and <= 4 && e.Args[0] == "--ocr-self-test")
        {
            var output = Path.GetFullPath(e.Args[1]);
            var fixturePath = e.Args.Length >= 3 ? Path.GetFullPath(e.Args[2]) : null;
            var reversedPair = e.Args.Length == 4 && e.Args[3] == "full-reversed";
            var scrap601 = e.Args.Length == 4 && e.Args[3] == "full-scrap-601";
            var scrapPair = e.Args.Length == 4 && e.Args[3] is "full-scrap" or "full-scrap-601";
            var price1983 = e.Args.Length == 4 && e.Args[3] == "full-1983";
            var omenPair = e.Args.Length == 4 && e.Args[3] == "full-omen-light";
            var alloyPair = e.Args.Length == 4 && e.Args[3] == "full-alloy";
            var fullScreen = e.Args.Length == 4 && e.Args[3] is "full" or "full-reversed" or "full-1983" or "full-scrap" or "full-scrap-601" or "full-alloy" or "full-omen-light";
            WindowsOcr.DiagnosticDirectory = Path.Combine(Path.GetDirectoryName(output)!, "ocr-images", Path.GetFileNameWithoutExtension(output));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = 0;
            try
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1600, 900));
                    void Write(string text, double x, double y) => context.DrawText(new FormattedText(text,
                        CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Arial"), 26, Brushes.Black, 1), new Point(x, y));
                    Write("I Want", 180, 60); Write("I Have", 1300, 60);
                    Write("Divine Orb", 180, 110); Write("Chaos Orb", 1280, 110);
                    if (fixturePath is null)
                    {
                        Write("Available Trades", 660, 220); Write("Ratio", 620, 265); Write("Stock", 850, 265);
                        Write("28.1 : 1", 610, 310); Write("1 200", 850, 310);
                        Write("28.0 : 1", 610, 355); Write("200", 850, 355);
                        Write("Competing Trades", 660, 415); Write("Ratio", 620, 460); Write("Stock", 850, 460);
                        Write("28.3 : 1", 610, 505); Write("587", 850, 505);
                    }
                    else
                    {
                        var fixture = new BitmapImage(new Uri(fixturePath));
                        context.DrawImage(fixture, new Rect(610, 220, fixture.PixelWidth, fixture.PixelHeight));
                    }
                }
                var rendered = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
                rendered.Render(visual); rendered.Freeze();
                BitmapSource bitmap = fullScreen ? new BitmapImage(new Uri(fixturePath!)) : rendered;
                if (reversedPair)
                {
                    // A fixture variant, not another game capture: exchange only
                    // the two name strips using the original game-font pixels.
                    // This checks Chaos Orb on the right-hand I Have side too.
                    var variant = new DrawingVisual();
                    using (var context = variant.RenderOpen())
                    {
                        context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
                        context.DrawImage(new CroppedBitmap(bitmap, new(311, 228, 115, 26)), new Rect(811, 228, 115, 26));
                        context.DrawImage(new CroppedBitmap(bitmap, new(811, 228, 115, 26)), new Rect(311, 228, 115, 26));
                    }
                    var swapped = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                    swapped.Render(variant); swapped.Freeze();
                    bitmap = swapped;
                }
                var scans = new List<IReadOnlyList<OcrWordBox>>();
                var read = await AutomaticExchangeReader.TryReadAsync(bitmap, scans.Add);
                await File.WriteAllTextAsync(Path.ChangeExtension(output, ".detection.json"), JsonSerializer.Serialize(scans));
                if (read is null) throw new InvalidDataException("Automatic currency/book location failed.");
                if (fullScreen && !reversedPair && !read.Note.StartsWith("RapidOCR /", StringComparison.Ordinal))
                    throw new InvalidDataException("Real captures must pass the bundled RapidOCR worker: " + read.Note);
                await File.WriteAllTextAsync(Path.ChangeExtension(output, ".details.json"), JsonSerializer.Serialize(read));
                var text = read.Table;
                var book = BookTextParser.Parse(text, CurrencyCatalog.FromRecognizedName(read.Have).Id,
                    CurrencyCatalog.FromRecognizedName(read.Want).Id, "Self test", DateTimeOffset.UtcNow);
                if (read.Have != (fullScreen && !reversedPair && !scrapPair && !omenPair ? "Divine Orb" : "Chaos Orb") ||
                    read.Want != (omenPair ? "Omen of Light" : alloyPair ? "Transcendent Alloy" : scrapPair ? "Armourer's Scrap" : fullScreen && !reversedPair ? "Chaos Orb" : "Divine Orb"))
                    throw new InvalidDataException($"Incorrect pair: {read.Have} / {read.Want}");
                if (fixturePath is null)
                {
                    if (book.Available.Count != 2 || book.Competing.Count != 1 || book.Available[0].Stock != 1200 || book.Competing[0].Stock != 587)
                        throw new InvalidDataException("OCR did not reproduce the synthetic test book: " + text);
                }
                else
                {
                    decimal[] availableRates = fullScreen ? [22.79m, 22.78m, 22.77m, 22.76m, 22.76m, 22.76m] : [22.48m, 22.45m, 22.40m, 22.38m, 22.30m, 22.30m];
                    long?[] availableStocks = fullScreen ? [319, 1116, 888, 956, 1141, 732030] : [562, 494, 2464, 179, 6244, 550728];
                    decimal[] competingRates = fullScreen ? [22.80m, 22.90m, 22.95m, 22.99m, 23m, 23m] : [22.60m, 22.67m, 22.70m, 22.75m, 22.80m, 22.80m];
                    long?[] competingStocks = fullScreen ? [10, 100, 180, 75, 7362, 34997] : [387, 264, 1290, 1272, 990, 54057];
                    if (price1983)
                    {
                        availableRates = [19.83m, 19.80m, 19.75m, 19.72m, 19.71m, 19.71m];
                        availableStocks = [952, 1287, 8058, 3294, 473, 192571];
                        competingRates = [20m, 20.10m, 20.12m, 20.15m, 20.16m, 20.16m];
                        competingStocks = [290, 370, 100, 100, 100, 79822];
                    }
                    if (scrapPair)
                    {
                        availableRates = [7m, 6.50m, 6.36m, 6.33m, 6.25m, 6.25m];
                        availableStocks = [28, 78, 70, 19, 300, 84688];
                        competingRates = [8.90m, 9m, 9.09m, 9.10m, 9.30m, 9.30m];
                        competingStocks = [340, 648, 11, 42, 20, 996];
                    }
                    if (scrap601)
                    {
                        availableRates = [6.01m, 6m, 5.90m, 5.88m, 5.83m, 5.83m];
                        availableStocks = [2427, 726, 354, 100, 70, 80128];
                        competingRates = [6.67m, 7.25m, 8m, 8.33m, 8.60m, 8.60m];
                        competingStocks = [3, 8, 317, 3, 15, 3873];
                    }
                    if (alloyPair)
                    {
                        availableRates = [2.86m, 2.75m, 2.67m, 2.50m, 2.33m, 2.33m];
                        availableStocks = [20, 11, 16, 85, 7, 454];
                        competingRates = [3.60m, 3.67m, 3.70m, 4m, 5m, 5m];
                        competingStocks = [5, 9, 10, 32, 7, 5];
                    }
                    if (omenPair)
                    {
                        availableRates = new[] { 362m, 363m, 364m, 365m, 366m, 366m }.Select(v => 1m / v).ToArray();
                        availableStocks = [1, 5, 1, 8, 6, 190];
                        competingRates = new[] { 361m, 357m, 356m, 351m, 333m, 333m }.Select(v => 1m / v).ToArray();
                        competingStocks = [361, 37485, 6052, 1404, 2331, 2724];
                    }
                    if (!book.Available.Select(r => r.Ratio).SequenceEqual(availableRates) ||
                        !book.Available.Select(r => r.Stock).SequenceEqual(availableStocks) ||
                        !book.Competing.Select(r => r.Ratio).SequenceEqual(competingRates) ||
                        !book.Competing.Select(r => r.Stock).SequenceEqual(competingStocks) ||
                        !book.Available[^1].Aggregate || !book.Competing[^1].Aggregate ||
                        book.Available.Take(5).Any(r => r.Aggregate) || book.Competing.Take(5).Any(r => r.Aggregate))
                        throw new InvalidDataException("OCR did not reproduce the real tooltip fixture: " + text + " / " + read.Note);
                }
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { status = "passed", read.Have, read.Want, text, read.Note }));
            }
            catch (WindowsOcrUnavailableException ex)
            {
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { status = "unavailable", reason = ex.Message }));
                exitCode = 1;
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { status = "failed", error = ex.ToString() }));
                exitCode = 1;
            }
            Shutdown(exitCode);
            return;
        }
        base.OnStartup(e);
        MainWindow = new MainWindow();
        if (e.Args.Length == 2 && e.Args[0] == "--update-ready")
            MainWindow.Loaded += async (_, _) => await File.WriteAllTextAsync(e.Args[1], "started");
        MainWindow.Show();
    }
}
