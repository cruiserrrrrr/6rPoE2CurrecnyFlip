using System.Windows.Media.Imaging;
using Exchange.Infrastructure;

namespace Exchange.Desktop.Capture;

internal sealed record ExchangeRead(string Have, string Want, string Table, string Note,
    CaptureProfile Profile, IReadOnlyList<OcrWordBox> Words, IReadOnlyList<OcrAttempt> Attempts,
    IReadOnlyList<CurrencyOcrAttempt> CurrencyAttempts);
internal sealed record CurrencyOcrAttempt(string Side, string Method, string Text);
internal sealed record OcrAttempt(double Scale, bool LightText, string Ratios, string Stocks, string? Error, int Threshold = 130,
    string? Unassigned = null, string? Method = null);

internal static class AutomaticExchangeReader
{
    public static async Task<ExchangeRead?> TryReadAsync(BitmapSource image, Action<IReadOnlyList<OcrWordBox>>? inspect = null)
    {
        string fallback;
        try
        {
            var rapid = await RapidCaptureReader.TryReadAsync(image, inspect);
            if (rapid is not null) return rapid;
            fallback = "RapidOCR не подтвердил все поля. ";
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.ComponentModel.Win32Exception or
            OperationCanceledException or System.Text.Json.JsonException)
        {
            fallback = "Модуль RapidOCR недоступен: " + ex.Message + " ";
        }
        var legacy = await ReadLegacyAsync(image, inspect);
        return legacy is null ? null : legacy with { Note = fallback + "Резервный OCR. " + legacy.Note };
    }

    private static async Task<ExchangeRead?> ReadLegacyAsync(BitmapSource image, Action<IReadOnlyList<OcrWordBox>>? inspect)
    {
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        var words = await WindowsOcr.ReadWordsAsync(image, new(0, 0, width, height), requestedScale: 1);
        var fullScreenWords = words;
        inspect?.Invoke(words);
        var layout = ExchangeScreenLocator.Locate(words, width, height);
        if (layout is null)
        {
            // Same saved bitmap, not more captures. Overlapping tiles keep small
            // header text legible on high-resolution monitors.
            var tiled = new List<OcrWordBox>();
            var overlap = Math.Max(80, height / 10);
            for (var row = 0; row < 2; row++)
            for (var col = 0; col < 2; col++)
            {
                var coreLeft = col * width / 2;
                var coreTop = row * height / 2;
                var coreRight = (col + 1) * width / 2;
                var coreBottom = (row + 1) * height / 2;
                var x = Math.Max(0, coreLeft - overlap);
                var y = Math.Max(0, coreTop - overlap);
                var region = new CaptureRegion(x, y, Math.Min(width, coreRight + overlap) - x, Math.Min(height, coreBottom + overlap) - y);
                var found = await WindowsOcr.ReadWordsAsync(image, region);
                tiled.AddRange(found.Where(w => w.X + w.Width / 2 >= coreLeft && w.X + w.Width / 2 < coreRight &&
                    w.Y + w.Height / 2 >= coreTop && w.Y + w.Height / 2 < coreBottom));
            }
            words = tiled;
            inspect?.Invoke(words);
            layout = ExchangeScreenLocator.Locate(words, width, height);
        }
        if (layout is null)
        {
            // Tiling can lose a tab that the initial full-screen pass did read.
            // Preserve both candidates and recover labels in small local crops.
            foreach (var scan in new[] { words, fullScreenWords })
            {
                var table = ExchangeScreenLocator.LocateTable(scan, width, height);
                if (table is null) continue;
                IReadOnlyList<ScreenRegion> regions = ExchangeScreenLocator.MissingPairHeaderRegion(scan, width, height) is { } header
                    ? [header] : ExchangeScreenLocator.PairHeaderSearchRegions(table, width, height);
                var recovered = scan;
                foreach (var (scale, goldText) in new[] { (3d, false), (3d, true), (4d, true) })
                {
                    foreach (var region in regions)
                    {
                        var title = await WindowsOcr.ReadWordsAsync(image, Region(region), scale, goldText: goldText);
                        recovered = recovered.Concat(title).ToArray();
                    }
                    inspect?.Invoke(recovered);
                    layout = ExchangeScreenLocator.Locate(recovered, width, height);
                    if (layout is not null) { words = recovered; break; }
                }
                if (layout is not null) break;
            }
        }
        if (layout is null) return null;
        var profile = new CaptureProfile(width, height, Region(layout.Have), Region(layout.Want), Region(layout.Table.Bounds), Manual: false);
        return await ReadProfileAsync(image, profile, layout.Table, words);
    }

    public static async Task<ExchangeRead> ReadProfileAsync(BitmapSource image, CaptureProfile profile, TableLayout? layout = null,
        IReadOnlyList<OcrWordBox>? screenWords = null)
    {
        var currencyAttempts = new List<CurrencyOcrAttempt>();
        var have = await ReadCurrencyAsync(image, profile.Have, screenWords, "I Have", currencyAttempts);
        var want = await ReadCurrencyAsync(image, profile.Want, screenWords, "I Want", currencyAttempts);
        var words = await WindowsOcr.ReadWordsAsync(image, profile.Book);
        layout ??= ExchangeScreenLocator.LocateTable(words, image.PixelWidth, image.PixelHeight);
        var text = OcrLayoutReader.ReconstructRows(words);
        var attempts = new List<OcrAttempt>();
        var note = profile.Manual ? "Использованы сохранённые области." : "Области валют и стакан найдены автоматически.";
        if (have.Length == 0) note += " Не удалось уверенно прочитать I Have — введи название вручную.";
        if (want.Length == 0) note += " Не удалось уверенно прочитать I Want — введи название вручную.";
        if (layout is not null)
        {
            var left = layout.Bounds.X;
            var split = (int)Math.Round(layout.SplitX);
            var right = layout.Bounds.X + layout.Bounds.Width;
            if (split > left && split < right)
            {
                string? failure = null;
                var raster = WindowsOcr.Prepare(image, Region(layout.Bounds), 1, lightText: false);
                var referenceRows = OcrPixelRows.Recover(layout, words, raster.Pixels).ToArray();
                var consensus = new OcrBookConsensus(layout, referenceRows);
                var markers = OcrBookReader.AggregateMarkers(words.Concat(screenWords ?? [])
                    .Where(w => w.X >= left && w.X + w.Width <= split)).ToList();
                foreach (var (scale, lightText, threshold) in new[] { (2d, false, 130), (3d, true, 130), (2d, true, 130), (2d, true, 120), (2d, true, 110), (3d, true, 120), (3d, true, 110), (3d, false, 130), (4d, true, 110) })
                {
                    // Keep the entire row as OCR context, but assign recognized
                    // words to columns by position, never by collapsed text.
                    var all = await WindowsOcr.ReadWordsAsync(image, Region(layout.Bounds), scale, lightText, lightThreshold: threshold);
                    var ratios = all.Where(w => w.X + w.Width <= split).ToArray();
                    markers.AddRange(OcrBookReader.AggregateMarkers(ratios));
                    var stocks = lightText
                        ? await WindowsOcr.ReadWordsAsync(image, new(split, layout.Bounds.Y, right - split, layout.Bounds.Height), scale, lightText: true, lightThreshold: threshold)
                        : all.Where(w => w.X >= split).ToArray();
                    consensus.Add($"Windows scale={scale} contrast={lightText} threshold={threshold}", ratios, stocks);
                    try
                    {
                        var parsed = OcrBookReader.Read(layout, ratios, stocks, markers);
                        if (!parsed.Text.Any(char.IsDigit)) throw new FormatException("Не прочитаны числовые строки стакана.");
                        if (parsed.Text.Split('\n').Length - 2 != referenceRows.Length)
                            throw new FormatException("Распознавание потеряло видимые строки. Проверь снимок.");
                        attempts.Add(new(scale, lightText, OcrLayoutReader.ReconstructRows(ratios), OcrLayoutReader.ReconstructRows(stocks), null, threshold));
                    }
                    catch (FormatException error)
                    {
                        failure = error.Message;
                        attempts.Add(new(scale, lightText, OcrLayoutReader.ReconstructRows(ratios), OcrLayoutReader.ReconstructRows(stocks), failure, threshold,
                            $"Split={split}; " + string.Join(" | ", all.Where(w => w.X < split && w.X + w.Width > split).Select(w => $"{w.Text} [{w.X},{w.Y},{w.Width},{w.Height}]"))));
                    }
                }
                // A syntactically complete pass may still have lost a decimal
                // point. Every accepted field needs corroborating observations.
                ConfirmCells();
                if (failure is not null)
                {
                    // Locate baselines in the original pass even when its digits
                    // were wrong; contrast processing must not decide which rows exist.
                    var rows = referenceRows;
                    var digitHeights = rows.SelectMany(r => r).Where(w => w.Text.Any(char.IsDigit))
                        .Select(w => w.Height).Order().ToArray();
                    // Already legible large glyphs degrade when enlarged again:
                    // antialiasing can turn 5 into 9 or 7 into 1. Small game text
                    // still gets the magnification it needs.
                    var initialScale = digitHeights.Length > 0 && digitHeights[digitHeights.Length / 2] >= 18 ? 1 : 3;
                    foreach (var (threshold, stockThreshold, grayscale, smooth, scale, heightFactor, trimNoise, focus) in new[]
                    {
                        (110, 100, false, true, initialScale, .85, false, false),
                        (110, 100, false, true, 4, .60, false, false),
                        (95, 95, false, true, 3, .60, true, false),
                        (120, 120, false, false, 3, .85, false, false), (130, 130, false, false, 3, .85, false, false),
                        (110, 110, false, false, 3, .85, false, false), (0, 0, true, false, 3, .85, false, false),
                        (100, 100, false, false, 3, .85, false, false), (90, 90, false, false, 3, .85, false, false), (80, 80, false, false, 3, .85, false, false),
                        (100, 100, false, true, 4, .60, true, true),
                        (110, 110, false, true, 4, .60, true, true),
                        (100, 100, false, true, 5, .60, true, true),
                        (110, 110, false, true, 5, .60, true, true)
                    })
                    {
                        var rowWords = new List<OcrWordBox>();
                        var method = smooth ? $"Tesseract bilinear; stock threshold {stockThreshold}; trim {trimNoise}; focus {focus}"
                            : grayscale ? "Tesseract grayscale" : "Tesseract threshold";
                        string Ratios() => OcrLayoutReader.ReconstructRows(rowWords.Where(w => w.X + w.Width <= split));
                        string Stocks() => OcrLayoutReader.ReconstructRows(rowWords.Where(w => w.X >= split));
                        try
                        {
                            foreach (var row in rows)
                            {
                                var y = row.Average(w => w.Y + w.Height / 2);
                                var gap = rows.Where(r => !ReferenceEquals(r, row)).Select(r => Math.Abs(r.Average(w => w.Y + w.Height / 2) - y)).DefaultIfEmpty(layout.FontHeight * 2).Min();
                                var halfHeight = Math.Min(layout.FontHeight * heightFactor, gap / 2 - .5);
                                var sectionTop = y < layout.CompetingTop ? layout.DataTop : layout.CompetingBottom;
                                var top = Math.Max((int)Math.Ceiling(sectionTop), (int)Math.Floor(y - halfHeight));
                                var bottom = Math.Min(image.PixelHeight, (int)Math.Ceiling(y + halfHeight));
                                var ratio = NumericOcr.ReadCell(image, new(left, top, split - left, bottom - top), threshold, grayscale, smooth, scale, trimNoise, focus);
                                var stock = NumericOcr.ReadCell(image, new(split, top, right - split, bottom - top), stockThreshold, grayscale, smooth, scale, trimNoise, focus, stock: true);
                                if (ratio.Length > 0)
                                {
                                    ratio = OcrBookReader.PreserveAggregateMarker(ratio, row.Where(w => w.X + w.Width <= split)
                                        .Concat(markers.Where(w => Math.Abs(w.Y + w.Height / 2 - y) <= layout.FontHeight * .7)));
                                    rowWords.Add(new(ratio, left, top, split - left, bottom - top));
                                }
                                if (stock.Length > 0) rowWords.Add(new(stock, split, top, right - split, bottom - top));
                            }
                            consensus.Add($"Numeric scale={scale} threshold={threshold}/{stockThreshold} gray={grayscale} smooth={smooth} height={heightFactor} trim={trimNoise} focus={focus}",
                                rowWords.Where(w => w.X + w.Width <= split), rowWords.Where(w => w.X >= split));
                            var parsed = OcrBookReader.Read(layout,
                                rowWords.Where(w => w.X + w.Width <= split).ToArray(), rowWords.Where(w => w.X >= split).ToArray());
                            if (rows.Length == 0 || parsed.Text.Split('\n').Length - 2 != rows.Length)
                                throw new FormatException("Построчное распознавание потеряло строки. Проверь снимок.");
                            attempts.Add(new(scale, !grayscale, Ratios(), Stocks(), null, threshold, Method: method));
                        }
                        catch (FormatException error)
                        {
                            failure = error.Message;
                            attempts.Add(new(scale, !grayscale, Ratios(), Stocks(), failure, threshold, Method: method));
                        }
                    }
                    ConfirmCells();
                }
                if (failure is not null) note += " " + failure;

                void ConfirmCells()
                {
                    try
                    {
                        text = consensus.Read(markers).Text;
                        note += " Ячейки сверены по нескольким проходам OCR; проверь строки.";
                        attempts.Add(new(0, false, text, "", null, Method: "Per-cell agreement"));
                        failure = null;
                    }
                    catch (FormatException error)
                    {
                        failure = error.Message;
                        attempts.Add(new(0, false, "", "", failure, Method: "Per-cell agreement"));
                    }
                }
            }
        }
        else note += " Не найдены колонки Ratio / Stock; проверь исходный OCR-текст.";
        return new(have, want, text, note, profile, words, attempts, currencyAttempts);
    }

    private static CaptureRegion Region(ScreenRegion r) => new(r.X, r.Y, r.Width, r.Height);

    private static async Task<string> ReadCurrencyAsync(BitmapSource image, CaptureRegion region,
        IReadOnlyList<OcrWordBox>? screenWords, string side, List<CurrencyOcrAttempt> attempts)
    {
        var candidates = new List<string>();
        void Add(string method, string text)
        {
            attempts.Add(new(side, method, text));
            candidates.Add(OcrCurrencyReader.CleanName(text));
        }
        if (screenWords is not null)
            Add("screen", OcrCurrencyReader.FromWords(screenWords, new(region.X, region.Y, region.Width, region.Height)));
        Add("crop-2x", await WindowsOcr.ReadAsync(image, region));
        var name = OcrCurrencyReader.Resolve(candidates);
        if (name.Length > 0) return name;

        // These retries all use the same captured bitmap. Gold isolation helps
        // against the dark currency-field texture without touching the game.
        foreach (var (scale, gold, light) in new[] { (3d, false, false), (3d, true, false), (3d, false, true) })
        {
            var words = await WindowsOcr.ReadWordsAsync(image, region, scale, lightText: light, goldText: gold);
            Add($"crop-{scale}x-gold{gold}-light{light}", OcrLayoutReader.ReconstructRows(words));
        }
        return OcrCurrencyReader.Resolve(candidates);
    }
}
