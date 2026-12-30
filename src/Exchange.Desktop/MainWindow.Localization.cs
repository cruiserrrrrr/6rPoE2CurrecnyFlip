using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private bool initializingLanguage;
    private sealed record LanguageOption(string Id, string Name);

    private void InitializeLocalization()
    {
        initializingLanguage = true;
        InterfaceLanguage.ItemsSource = new[] { new LanguageOption("en", "English"), new LanguageOption("ru", "Русский") };
        InterfaceLanguage.SelectedValue = L10n.Language;
        initializingLanguage = false;
        Language = XmlLanguage.GetLanguage(L10n.Culture.IetfLanguageTag);
        L10n.LanguageChanged += InterfaceLanguageUpdated;
        Closed += (_, _) => L10n.LanguageChanged -= InterfaceLanguageUpdated;
    }

    private void InterfaceLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initializingLanguage || InterfaceLanguage.SelectedValue is not string language) return;
        L10n.SetLanguage(language);
        if (diagnosticMode) return;
        try { (applicationPreferences with { Language = language }).Save(); applicationPreferences = applicationPreferences with { Language = language }; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        { Loc.Text(StatusLabel, () => L10n.Get("Shell.LanguageSaveFailed", LocalizedError.Message(ex))); }
    }

    private void InterfaceLanguageUpdated(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => InterfaceLanguageUpdated(sender, e)); return; }
        RefreshLocalizedText();
    }

    internal void RefreshLocalizedText()
    {
        Language = XmlLanguage.GetLanguage(L10n.Culture.IetfLanguageTag);
        initializingLanguage = true;
        InterfaceLanguage.SelectedValue = L10n.Language;
        initializingLanguage = false;
        var availability = ListingAvailability.SelectedValue;
        var initial = InitialModSelection.SelectedValue;
        loadingPricePreferences = true;
        try
        {
            ListingAvailability.ItemsSource = PriceCheckPreferences.AvailabilityOptions;
            InitialModSelection.ItemsSource = PriceCheckPreferences.InitialSelectionOptions;
            ListingAvailability.SelectedValue = availability;
            InitialModSelection.SelectedValue = initial;
        }
        finally { loadingPricePreferences = false; }
        // Refresh labels on the same row objects. Rebuilding the lists would
        // replace selections and reset the chosen execution variant.
        foreach (var list in new ItemsControl[] { PairsList, ResultsGrid, ExecutionVariants, ScanQueue })
            foreach (var row in list.Items.OfType<LocalizedRow>()) row.RefreshText();
        if (ExecutionVariants.SelectedItem is VariantRow) SelectedVariantChanged(ExecutionVariants, new SelectionChangedEventArgs(SelectorSelectionChangedEvent, Array.Empty<object>(), Array.Empty<object>()));
        tray?.RefreshLanguage();
    }

    private static readonly RoutedEvent SelectorSelectionChangedEvent = System.Windows.Controls.Primitives.Selector.SelectionChangedEvent;
}
