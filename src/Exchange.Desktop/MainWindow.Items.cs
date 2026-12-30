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
        loadingPricePreferences = false;
    }
    private void ListingAvailabilityChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (loadingPricePreferences || ListingAvailability.SelectedValue is not string status || InitialModSelection.SelectedValue is not string selection) return;
        priceCheck?.SetAvailability(status);
        priceCheck?.SetInitialSelection(selection);
        try { new PriceCheckPreferences(status, selection).Save(PricePreferencesPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusLabel.Text = "Не удалось сохранить настройки прайсчека: " + ex.Message; }
    }
    private HttpClient? itemHttp;
    private ItemTradeClient? itemClient;
    private Task<TradeCatalog>? itemCatalog;
    private readonly CancellationTokenSource itemLifetime = new();
    private bool itemBusy;

    private PriceCheckWindow PriceWindow()
    {
        if (priceCheck is not null) return priceCheck;
        itemHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
        itemClient = new(itemHttp);
        priceCheck = new(itemClient.SearchAsync) { Left = Left, Top = Top, Opacity = OpacitySlider.Value };
        priceCheck.SetAvailability(ListingAvailability.SelectedValue as string ?? "securable");
        priceCheck.SetInitialSelection(InitialModSelection.SelectedValue as string ?? "important");
        priceCheck.ReturnToExchange += ShowOverlay;
        Closed += (_, _) => { itemLifetime.Cancel(); priceCheck.Close(); itemHttp.Dispose(); };
        return priceCheck;
    }

    private async Task PriceHoveredItemAsync()
    {
        if (itemBusy || captureBusy || updateRestarting) return;
        itemBusy = true;
        try
        {
            HideOverlay(); priceCheck?.HidePanel(); OverlayWindowController.FlushHiddenWindow();
            var raw = await ItemClipboard.CopyHoveredAsync(itemLifetime.Token);
            var panel = PriceWindow();
            panel.Loading("Читаю предмет…"); panel.Present();
            itemCatalog ??= Task.Run(() => itemClient!.LoadCatalogAsync(Path.Combine(Path.GetDirectoryName(workspacePath)!, "trade-catalog.json"), itemLifetime.Token));
            var catalog = await itemCatalog;
            var parsed = await Task.Run(() => ItemTextParser.Parse(raw, catalog), itemLifetime.Token);
            panel.LoadItem(parsed, catalog, HistoryLeague);
        }
        catch (OperationCanceledException) when (itemLifetime.IsCancellationRequested) { }
        catch (Exception ex) { PriceWindow().ShowError(ex.Message); }
        finally { itemBusy = false; }
    }

    private void PriceCheckClick(object sender, RoutedEventArgs e)
    {
        var panel = PriceWindow(); HideOverlay(); panel.Present();
    }
}
