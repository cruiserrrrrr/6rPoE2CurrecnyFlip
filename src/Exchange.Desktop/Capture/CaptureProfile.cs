namespace Exchange.Desktop.Capture;

internal sealed record CaptureRegion(int X, int Y, int Width, int Height);
internal sealed record CaptureProfile(int Width, int Height, CaptureRegion Have, CaptureRegion Want, CaptureRegion Book, bool Manual = true)
{
    public bool Fits(int width, int height) => Width == width && Height == height &&
        new[] { Have, Want, Book }.All(r => r.X >= 0 && r.Y >= 0 && r.Width > 0 && r.Height > 0 &&
            (long)r.X + r.Width <= width && (long)r.Y + r.Height <= height);
}
