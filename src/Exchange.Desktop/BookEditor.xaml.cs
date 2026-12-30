using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Core;
using Exchange.Core.Localization;
using Exchange.Desktop.Capture;
using Exchange.Desktop.Localization;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

public partial class BookEditor : UserControl
{
    private SnapshotSource source = SnapshotSource.Manual;
    private BitmapSource? preview;
    private BitmapSource? focusedPreview;
    public BookSnapshot? Result { get; private set; }
    public Currency HaveCurrency { get; private set; } = new("chaos", "Chaos Orb", 160);
    public Currency WantCurrency { get; private set; } = new("divine", "Divine Orb", 800);

    public event EventHandler? Confirmed;

    public BookEditor()
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        CapturedAt.Text = DateTimeOffset.UtcNow.ToString("O");
        BookText.Text = "Available Trades\n\nCompeting Trades\n";
        Have.TextChanged += (_, _) => HaveGold.Text = CurrencyCatalog.FromRecognizedName(Have.Text).GoldPerUnit?.ToString() ?? "";
        Want.TextChanged += (_, _) => WantGold.Text = CurrencyCatalog.FromRecognizedName(Want.Text).GoldPerUnit?.ToString() ?? "";
    }
    private void SaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrencyCatalog.FromRecognizedName(Have.Text).Id.Length == 0) Have.Focus();
            else if (CurrencyCatalog.FromRecognizedName(Want.Text).Id.Length == 0) Want.Focus();
            var pair = CurrencyCatalog.ReadPair(Have.Text, Want.Text);
            HaveCurrency = pair.Have with { GoldPerUnit = Gold(HaveGold.Text) };
            WantCurrency = pair.Want with { GoldPerUnit = Gold(WantGold.Text) };
            var time = DateTimeOffset.Parse(CapturedAt.Text, CultureInfo.InvariantCulture);
            var result = BookTextParser.Parse(BookText.Text, HaveCurrency.Id, WantCurrency.Id, League.Text.Trim(), time, source);
            if (result.Available.Count == 0 && result.Competing.Count == 0)
            { Loc.Text(ErrorLabel, () => L10n.Get("Price.EmptyBook")); return; }
            new WorkspaceDocument(1, result.League, [HaveCurrency, WantCurrency], [result]).Validate();
            Result = result;
            ErrorLabel.Text = "";
            Confirmed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Loc.Text(ErrorLabel, () => LocalizedError.Message(ex)); }
    }
    private static long? Gold(string text) => string.IsNullOrWhiteSpace(text) ? null : long.Parse(text.Trim());

    internal void ApplyOcr(string have, string want, string table, DateTimeOffset time, BitmapSource image, string note = "", CaptureProfile? profile = null)
    {
        source = SnapshotSource.Ocr;
        preview = focusedPreview = image;
        if (profile is not null && profile.Fits(image.PixelWidth, image.PixelHeight))
        {
            var regions = new[] { profile.Have, profile.Want, profile.Book };
            var left = Math.Max(0, regions.Min(r => r.X) - 16);
            var top = Math.Max(0, regions.Min(r => r.Y) - 16);
            var right = Math.Min(image.PixelWidth, regions.Max(r => r.X + r.Width) + 16);
            var bottom = Math.Min(image.PixelHeight, regions.Max(r => r.Y + r.Height) + 16);
            focusedPreview = new CroppedBitmap(image, new Int32Rect(left, top, right - left, bottom - top));
        }
        var haveCurrency = CurrencyCatalog.FromRecognizedName(have);
        var wantCurrency = CurrencyCatalog.FromRecognizedName(want);
        Have.Text = haveCurrency.Name; Want.Text = wantCurrency.Name;
        HaveGold.Text = haveCurrency.GoldPerUnit?.ToString() ?? "";
        WantGold.Text = wantCurrency.GoldPerUnit?.ToString() ?? "";
        CapturedAt.Text = time.ToString("O");
        BookText.Text = table;
        PreviewButton.Visibility = Visibility.Visible;
        DiagnosticNote.Text = note;
        Loc.Text(ErrorLabel, () => table.Contains('?') ? L10n.Get("Price.UnconfirmedFields") : "");
        PreviewImage.Source = focusedPreview;
        PreviewPane.Visibility = Visibility.Collapsed;
        EditorPane.Visibility = Visibility.Visible;
        Loc.Content(PreviewButton, () => L10n.Get("Price.Screenshot"));
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (preview is null) return;
        var show = PreviewPane.Visibility != Visibility.Visible;
        PreviewPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        EditorPane.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Loc.Content(PreviewButton, () => L10n.Get(show ? "Price.BackToFields" : "Price.Screenshot"));
        if (show) FitPreview();
    }
    private void FitPreview()
    {
        if (PreviewImage.Source is BitmapSource image)
            PreviewZoom.Value = Math.Clamp((Math.Max(ActualWidth, 400) - 16) / image.Width, .25, 1);
    }
    private void PreviewFrameChanged(object sender, RoutedEventArgs e)
    {
        if (PreviewImage is null) return;
        PreviewImage.Source = FullFrame.IsChecked == true ? preview : focusedPreview;
        FitPreview();
    }
    private void ActualSizeClick(object sender, RoutedEventArgs e) => PreviewZoom.Value = 1;

}
