using Exchange.Core.Localization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Infrastructure;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Exchange.Desktop.Capture;

internal static class WindowsOcr
{
    internal static string? DiagnosticDirectory { get; set; }
    private static int diagnosticIndex;
    public static async Task<string> ReadAsync(BitmapSource source, CaptureRegion region)
        => OcrLayoutReader.ReconstructRows(await ReadWordsAsync(source, region));

    public static async Task<IReadOnlyList<OcrWordBox>> ReadWordsAsync(BitmapSource source, CaptureRegion region,
        double requestedScale = 2, bool lightText = false, bool goldText = false, int lightThreshold = 130)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new WindowsOcrUnavailableException();
        var prepared = Prepare(source, region, requestedScale, lightText, goldText, lightThreshold);
        var pixels = prepared.Pixels;
        var image = prepared;
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore);
        bitmap.CopyFromBuffer(pixels.AsBuffer());
        var result = await engine.RecognizeAsync(bitmap);
        var scaleX = image.Width / (double)region.Width;
        var scaleY = image.Height / (double)region.Height;
        return result.Lines.SelectMany(l => l.Words).Select(w =>
            new OcrWordBox(w.Text, region.X + w.BoundingRect.X / scaleX, region.Y + w.BoundingRect.Y / scaleY,
                w.BoundingRect.Width / scaleX, w.BoundingRect.Height / scaleY)).ToArray();
    }
    internal static PreparedOcrImage Prepare(BitmapSource source, CaptureRegion region, double requestedScale = 3,
        bool lightText = true, bool goldText = false, int lightThreshold = 130)
    {
        BitmapSource image = new CroppedBitmap(source, new(region.X, region.Y, region.Width, region.Height));
        var limit = OcrEngine.MaxImageDimension;
        var scale = Math.Min(requestedScale, Math.Min((double)limit / image.PixelWidth, (double)limit / image.PixelHeight));
        if (Math.Abs(scale - 1) > .01) image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        if (lightText || goldText)
        {
            // Price rows use pale outlined text on a textured dark background.
            // Convert the light glyph interiors to black-on-white for a retry;
            // header detection always uses the unmodified screenshot.
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var luminance = (pixels[i + 2] * 299 + pixels[i + 1] * 587 + pixels[i] * 114) / 1000;
                var foreground = goldText
                    ? Math.Max(pixels[i + 2], pixels[i + 1]) >= 100 && (pixels[i + 2] + pixels[i + 1]) / 2 - pixels[i] >= 40
                    : luminance >= lightThreshold;
                var value = (byte)(foreground ? 0 : 255);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
                pixels[i + 3] = 255;
            }
        }
        if (DiagnosticDirectory is { } folder && region.Width is > 140 and < 400 && region.Height is > 200 and < 700)
        {
            System.IO.Directory.CreateDirectory(folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96,
                PixelFormats.Bgra32, null, pixels, image.PixelWidth * 4)));
            using var stream = System.IO.File.Create(System.IO.Path.Combine(folder,
                $"{++diagnosticIndex:D2}-x{region.X}-s{requestedScale}-light{lightText}-t{lightThreshold}.png"));
            encoder.Save(stream);
        }
        return new(image.PixelWidth, image.PixelHeight, pixels);
    }

}

internal sealed record PreparedOcrImage(int Width, int Height, byte[] Pixels);

internal sealed class WindowsOcrUnavailableException : InvalidOperationException
{
    public override string Message => L10n.Get("Shell.WindowsOcrUnavailable");
}
