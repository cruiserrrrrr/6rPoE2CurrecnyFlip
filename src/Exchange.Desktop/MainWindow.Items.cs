using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
using System.IO;
using System.Net.Http;
using System.Windows;
using Exchange.Desktop.Capture;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private PriceCheckWindow? priceCheck;
    private bool loadingPricePreferences;
    private string PricePreferencesPath => Path.Combine(Path.GetDirectoryName(workspacePath)!, "price-check.json");
    private void InitializePricePreferences(bool diagnostics)
    {
        loadingPricePreferences = true;
        var preferences = diagnostics ? new PriceCheckPreferences() : PriceCheckPreferences.Load(PricePreferencesPath);
        ListingAvailability.ItemsSource = PriceCheckPreferences.AvailabilityOptions;
        ListingAvailability.SelectedValue = preferences.Availability;
        InitialModSelection.ItemsSource = PriceCheckPreferences.InitialSelectionOptions;
        InitialModSelection.SelectedValue = preferences.InitialSelection;
        EstimateCurrency.ItemsSource = PriceCheckPreferences.EstimateCurrencyOptions;
        EstimateCurrency.SelectedValue = preferences.EstimateCurrency;
        CurrencyNames.IsChecked = preferences.CurrencyNames;
        CurrencyBadge.DisplayNames = preferences.CurrencyNames;
        loadingPricePreferences = false;
    }
    private void ListingAvailabilityChanged(object sender, RoutedEventArgs e)
    {
        if (loadingPricePreferences || ListingAvailability.SelectedValue is not string status || InitialModSelection.SelectedValue is not string selection || EstimateCurrency.SelectedValue is not string currency) return;
        priceCheck?.SetAvailability(status);
        priceCheck?.SetInitialSelection(selection);
        CurrencyBadge.DisplayNames = CurrencyNames.IsChecked == true;
        priceCheck?.SetCurrencyNames(CurrencyBadge.DisplayNames);
        priceCheck?.RefreshEstimate();
        if (diagnosticMode) return;
        try { new PriceCheckPreferences(status, selection, currency, CurrencyBadge.DisplayNames).Save(PricePreferencesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Loc.Text(StatusLabel, () => L10n.Get("Shell.PricePreferencesFailed") + LocalizedError.Message(ex)); }
    }
    private HttpClient? itemHttp;
    private ItemTradeClient? itemClient;
    private Task<TradeCatalog>? itemCatalog;
    private readonly CancellationTokenSource itemLifetime = new();
    private bool itemBusy;

    internal PriceCheckWindow PriceWindow()
    {
        if (priceCheck is not null) return priceCheck;
        itemHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
        itemClient = new(itemHttp);
        priceCheck = new(itemClient.SearchAsync, diagnostics: diagnosticMode) { Left = Left, Top = Top, Opacity = OpacitySlider.Value };
        priceCheck.SetAvailability(ListingAvailability.SelectedValue as string ?? "securable");
        priceCheck.SetInitialSelection(InitialModSelection.SelectedValue as string ?? "important");
        priceCheck.ReturnToExchange += ShowOverlay;
        priceCheck.SettingsRequested += () => SetSettingsOpen(true);
        priceCheck.SetCurrencyNames(CurrencyBadge.DisplayNames);
        string? estimateNotice = null;
        priceCheck.EstimateProvider = result =>
        {
            var converted = ItemEstimateCurrency.Convert(result, EstimateCurrency.SelectedValue as string ?? "divine", historyHours, document, DateTimeOffset.UtcNow);
            estimateNotice = converted.Notice;
            return converted.Prices;
        };
        priceCheck.EstimateNoticeProvider = () => estimateNotice;
        Closed += (_, _) => { itemLifetime.Cancel(); priceCheck.Close(); itemHttp.Dispose(); };
        return priceCheck;
    }

    private async Task PriceHoveredItemAsync()
    {
        if (itemBusy || captureBusy || updateRestarting) return;
        itemBusy = true;
        try
        {
            SetSettingsOpen(false); HideOverlay(); priceCheck?.HidePanel(); OverlayWindowController.FlushHiddenWindow();
            var raw = await ItemClipboard.CopyHoveredAsync(itemLifetime.Token);
            var panel = PriceWindow();
            panel.Loading(() => L10n.Get("Shell.ReadingItem")); panel.Present();
            itemCatalog ??= Task.Run(() => itemClient!.LoadCatalogAsync(Path.Combine(Path.GetDirectoryName(workspacePath)!, "trade-catalog.json"), itemLifetime.Token));
            var catalog = await itemCatalog;
            var parsed = await Task.Run(() => ItemTextParser.Parse(raw, catalog), itemLifetime.Token);
            panel.LoadItem(parsed, catalog, HistoryLeague);
        }
        catch (OperationCanceledException) when (itemLifetime.IsCancellationRequested) { }
        catch (Exception ex) { PriceWindow().ShowError(() => LocalizedError.Message(ex)); }
        finally { itemBusy = false; }
    }

    internal void RefreshItemEstimate() => priceCheck?.RefreshEstimate();

    private void PriceCheckClick(object sender, RoutedEventArgs e)
    {
        var panel = PriceWindow(); HideOverlay(); panel.Present();
    }
}
