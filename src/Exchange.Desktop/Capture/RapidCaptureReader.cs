using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Infrastructure;

namespace Exchange.Desktop.Capture;

internal static class RapidCaptureReader
{
    private static readonly string Executable = Path.Combine(AppContext.BaseDirectory, "ocr-worker", "6rFlip.Ocr.exe");
    private static readonly OcrWorkerClient Worker = new(Executable);

    public static async Task<ExchangeRead?> TryReadAsync(BitmapSource bitmap, Action<IReadOnlyList<OcrWordBox>>? inspect)
    {
        if (!File.Exists(Executable)) return null;
        var path = Path.Combine(Path.GetTempPath(), "6rFlip-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var result = await StructuredExchangeReader.TryReadAsync(bitmap.PixelWidth, bitmap.PixelHeight,
                (region, scale) => Worker.ReadAsync(path, region, scale), inspect,
                (layout, words) => OcrPixelRows.Recover(layout, words, Pixels(bitmap, layout.Bounds)).ToArray(),
                (region, scale) => Worker.ReadAsync(path, region, scale, brighten: true));
            if (result is null) return null;
            var profile = new CaptureProfile(bitmap.PixelWidth, bitmap.PixelHeight,
                Region(result.Layout.Have), Region(result.Layout.Want), Region(result.Layout.Table.Bounds), Manual: false);
            return new(result.Have, result.Want, result.Table,
                result.Engine + ": " + (result.Warning ?? "валюты и стакан найдены автоматически; числа сверены между проходами."),
                profile, result.Words, [], []);
        }
        finally { File.Delete(path); }
    }

    public static void Stop() => Worker.Dispose();
    private static CaptureRegion Region(ScreenRegion r) => new(r.X, r.Y, r.Width, r.Height);

    private static byte[] Pixels(BitmapSource source, ScreenRegion region)
    {
        // Raw source pixels: do not inherit Windows OCR's image-size limit or
        // invoke its runtime from the independent RapidOCR path.
        var image = new FormatConvertedBitmap(new CroppedBitmap(source,
            new(region.X, region.Y, region.Width, region.Height)), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[checked(region.Width * region.Height * 4)];
        image.CopyPixels(pixels, region.Width * 4, 0);
        return pixels;
    }
}
