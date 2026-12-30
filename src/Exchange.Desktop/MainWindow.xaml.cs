using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Exchange.Core;
using Exchange.Infrastructure;
using Exchange.Desktop.Capture;
using Microsoft.Win32;

namespace Exchange.Desktop;

public partial class MainWindow : Window
{
    private WorkspaceDocument? document;
    private readonly string workspacePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "6rFlip", "workspace.json");
    private CancellationTokenSource? search;
    private GlobalHotKey? hotkey;
    private Window DialogOwner => GlobalSettingsWindow is { IsVisible: true } settings ? settings : this;

    public MainWindow() : this(false) { }

    internal MainWindow(bool diagnosticMode)
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(L10n.Culture.IetfLanguageTag);
        InitializeOverlay(diagnosticMode);
        InitializeSearchFilters();
        InitializeUpdates();
        InitializeAutomation();
        InitializePricePreferences(diagnosticMode);
        InitializeHotkeys();
        InitializeLocalization();
        if (diagnosticMode) return;
        SourceInitialized += (_, _) =>
        {
            try { hotkey = new GlobalHotKey(this, async () => await CaptureGameAsync(), message => Loc.Text(StatusLabel, () => hotkey?.Warning?.Text ?? message), async () => await PriceHoveredItemAsync(), bindings: applicationPreferences.Bindings); }
            catch (Exception ex) { Error(ex); }
        };
        Loaded += async (_, _) =>
        {
            try
            {
                if (System.IO.File.Exists(workspacePath)) { SetDocument(await WorkspaceStore.ReadAsync(workspacePath)); await RunSearch(automatic: true); }
            }
            catch (Exception ex) { Loc.Text(StatusLabel, () => L10n.Get("Shell.LoadBooksFailed") + LocalizedError.Message(ex)); }
            await StartAutomationAsync();
        };
        Closed += (_, _) => { itemLifetime.Cancel(); search?.Cancel(); hotkey?.Dispose(); };
    }

    internal IReadOnlyList<RouteResult> DiagnosticRoutes => ResultsGrid.Items.OfType<ResultRow>().SelectMany(r => r.Group.Variants).ToArray();

    internal async Task LoadDiagnosticMarketAsync()
    {
        SetDocument(DemoData.Create(DateTimeOffset.UtcNow));
        ModeBox.SelectedIndex = 2;
        await RunSearch();
        if (ResultsGrid.Items.Count == 0) throw new InvalidOperationException("UI smoke test produced no demo routes.");
    }

    internal void SetDocument(WorkspaceDocument value)
    {
        value.Validate();
        search?.Cancel();
        changingDocument = true;
        document = value;
        var selectedCurrency = StartCurrency.SelectedValue as string;
        StartCurrency.ItemsSource = value.Currencies;
        StartCurrency.SelectedValue = value.Currencies.Any(c => c.Id == selectedCurrency) ? selectedCurrency : value.Currencies.Any(c => c.Id == "chaos") ? "chaos" : value.Currencies[0].Id;
        PairsList.ItemsSource = value.Snapshots.GroupBy(s => ScanPlanner.PairKey(s.Have, s.Want))
            .Select(g => g.OrderByDescending(s => s.CapturedAt).First()).OrderByDescending(s => s.CapturedAt)
            .Select(snapshot => new PairRow(snapshot, value)).ToArray();
        var demo = value.Snapshots.Any(s => s.Source == SnapshotSource.Demo);
        Loc.Text(SourceLabel, () => L10n.Get("Shell.SourceSummary", demo ? L10n.Get("Shell.DemoPrefix") : "", value.League, value.Snapshots.Count));
        searchDirty = true;
        ResultsGrid.ItemsSource = null;
        Loc.Text(ResultsLabel, () => L10n.Get("Shell.ExchangeRoutes"));
        Loc.Text(EmptyTitle, () => L10n.Get("Shell.BooksLoaded"));
        Loc.Text(EmptyHint, () => L10n.Get("Shell.RoutesRecalculate"));
        ResetDetails(() => L10n.Get("Shell.ChooseCycle"));
        changingDocument = false;
        PopulateHistoryLeagues();
        if (string.IsNullOrEmpty(preferredLeague))
        {
            changingLeague = true; HistoryLeagueBox.SelectedItem = value.League; changingLeague = false;
        }
        priceCheck?.SetLeague(HistoryLeague);
        RefreshItemEstimate();
        if (activeScan is not null && activeScanLeague != value.League) activeScan = null;
        _ = RefreshScanPlanAsync();
        ScheduleCalculation();
    }

    private async void DemoClick(object sender, RoutedEventArgs e)
    {
        SetDocument(DemoData.Create(DateTimeOffset.UtcNow));
        await RunSearch();
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = L10n.Get("Shell.BookFileFilter") };
        if (picker.ShowDialog(DialogOwner) != true) return;
        try
        {
            var imported = await WorkspaceStore.ReadAsync(picker.FileName);
            SetDocument(imported);
            await WorkspaceStore.WriteAsync(workspacePath, imported);
            await RunSearch(automatic: true);
        }
        catch (Exception ex) { Error(ex); }
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (document is null) { Loc.Text(StatusLabel, () => L10n.Get("Shell.LoadBooksFirst")); return; }
        var picker = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "6rflip-books.json" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        try { await WorkspaceStore.WriteAsync(picker.FileName, document); Loc.Text(StatusLabel, () => L10n.Get("Shell.ExportSaved")); }
        catch (Exception ex) { Error(ex); }
    }

    private void BookClick(object sender, RoutedEventArgs e)
    {
        if (captureBusy) return;
        SetEditor(new BookEditor());
        SetSettingsOpen(false);
        SetCollapsed(false);
        OverlayTabs.SelectedItem = ReviewTab;
        SetOverlayStatus(() => L10n.Get("Shell.NewPair"), () => L10n.Get("Shell.FillBook"));
    }

    private async Task<bool> AcceptBookAsync(BookEditor editor, BookSnapshot item)
    {
        try
        {
            var previous = document is { } d && d.League == item.League && d.Snapshots.All(s => s.Source != SnapshotSource.Demo)
                ? d : new WorkspaceDocument(1, item.League, [], []);
            var catalog = previous.Currencies.ToDictionary(c => c.Id);
            Currency Existing(Currency currency)
            {
                var matches = previous.Currencies.Where(c => c.Name.Equals(currency.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
                return matches.Length == 1 ? currency with { Id = matches[0].Id } : currency;
            }
            var have = Existing(editor.HaveCurrency); var want = Existing(editor.WantCurrency);
            item = item with { Have = have.Id, Want = want.Id };
            foreach (var currency in new[] { have, want })
                catalog[currency.Id] = currency.GoldPerUnit is null && catalog.TryGetValue(currency.Id, out var saved)
                    ? currency with { GoldPerUnit = saved.GoldPerUnit } : currency;
            var updated = previous with { Currencies = catalog.Values.ToArray(), Snapshots = [.. previous.Snapshots, item] };
            updated.Validate();
            if (!diagnosticMode) await WorkspaceStore.WriteAsync(workspacePath, updated);
            SetDocument(updated);
            // Complete the current step before choosing the tab after confirmation.
            // Ranking the full historical graph finishes independently in the background.
            UpdateActiveScan();
            await RunSearch(automatic: true);
            return true;
        }
        catch (Exception ex) { Loc.Text(editor.ErrorLabel, () => LocalizedError.Message(ex)); Error(ex); return false; }
    }

    internal async Task RunSearch(bool automatic = false)
    {
        recalculateTimer.Stop();
        if (automationLifetime.IsCancellationRequested) return;
        if (document is null) { if (!automatic) Loc.Text(StatusLabel, () => L10n.Get("Shell.LoadBooksFirst")); return; }
        search?.Cancel();
        var currentSearch = new CancellationTokenSource();
        search = currentSearch;
        try
        {
            var options = ReadSearchOptions();
            options.Validate();
            searchDirty = false;
            FilterError.Text = "";
            var data = document;
            SearchButton.IsEnabled = false;
            if (!captureBusy) SetOverlayStatus(() => L10n.Get("Shell.Calculating"), () => L10n.Get("Shell.CalculatingRoutes"));
            var selectedRoute = (ResultsGrid.SelectedItem as ResultRow)?.Group.Key;
            var report = await Task.Run(() => new RouteSearch().Find(data, options, DateTimeOffset.UtcNow, currentSearch.Token));
            if (currentSearch.IsCancellationRequested) return;
            if (!captureBusy) Loc.Text(CompactStatus, () => L10n.Get("Shell.Ready"));
            var groups = RouteGrouping.Create(report.Routes);
            ResultsGrid.ItemsSource = groups.Select(g => new ResultRow(g, data)).ToArray();
            Loc.Text(ResultsLabel, () => L10n.Get("Shell.RoutesCount", groups.Count));
            Loc.Text(EmptyTitle, () => L10n.Get("Shell.NoRoutes"));
            Loc.Text(NoticesText, () => string.Join("\n\n", report.Notices));
            Loc.Text(EmptyHint, () => report.Routes.Count == 0 ? report.LocalizedNotices.FirstOrDefault(n => n.Key != "Engine.AggregateLiquidity")?.Text ?? L10n.Get("Shell.NoFullCycle") : "");
            if (!captureBusy)
            {
                Loc.Text(StatusLabel, () =>
                    (report.Routes.Any(r => r.Demo) ? L10n.Get("Shell.DemoStatus") : "") +
                    (report.Truncated ? L10n.Get("Shell.SearchLimitStatus") : "") +
                    (options.Budget > 1000 ? L10n.Get("Shell.SelectiveSizingStatus") : "") +
                    (report.Routes.Count == 0 ? L10n.Get("Shell.SeeCalculationDetails") :
                        options.Budget is null ? L10n.Get("Shell.VariantsStatus") : L10n.Get("Shell.BudgetSizingStatus")));
            }
            if (report.Routes.Count > 0) ResultsGrid.SelectedItem = ResultsGrid.Items.OfType<ResultRow>().FirstOrDefault(r => r.Group.Key == selectedRoute) ?? ResultsGrid.Items[0];
        }
        catch (SearchFieldException ex)
        {
            searchDirty = false;
            Loc.Text(FilterError, () => LocalizedError.Message(ex));
            ResultsGrid.ItemsSource = null;
            Loc.Text(EmptyTitle, () => L10n.Get("Shell.CheckEnabledLimit"));
            Loc.Text(EmptyHint, () => LocalizedError.Message(ex));
            SetOverlayStatus(() => L10n.Get("Shell.CheckFilter"), () => LocalizedError.Message(ex));
            if (!automatic)
            {
                SetRouteFiltersOpen(true);
                LimitsExpander.IsExpanded = true;
                ex.Field.Focus(); ex.Field.BringIntoView();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error(ex); }
        finally { if (search == currentSearch) SearchButton.IsEnabled = true; currentSearch.Dispose(); if (search == currentSearch) search = null; }
    }

    private void SelectedRouteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExecutionVariants is null) return;
        ExecutionVariants.ItemsSource = ResultsGrid.SelectedItem is ResultRow row
            ? row.Group.Variants.Select(r => new VariantRow(r, document!)).ToArray() : null;
        ExecutionVariants.SelectedIndex = 0;
        if (ExecutionVariants.Items.Count == 0) ResetDetails(() => L10n.Get("Shell.ChooseCycle"));
    }

    private void SelectedVariantChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExecutionVariants.SelectedItem is not VariantRow variant) return;
        var r = variant.Result;
        var text = new StringBuilder();
        string Name(string id) => document!.Currencies.First(c => c.Id == id).Name;
        text.AppendLine(L10n.Get("Shell.StartAmount", r.StartingAmount, Name(r.Legs[0].From), ExecutionLabel(r)));
        foreach (var (leg, index) in r.Legs.Select((l, i) => (l, i)))
            text.AppendLine(L10n.Get("Shell.ExchangeStep", index + 1, leg.Spent, Name(leg.From), leg.Received, Name(leg.To), leg.Gold?.ToString("N0", L10n.Culture) ?? L10n.Get("Shell.Unknown"), leg.Execution == LegExecution.Passive ? L10n.Get("Shell.PassiveOrder") : L10n.Get("Shell.ImmediateOrdersLower")));
        text.AppendLine(L10n.Get("Shell.RouteProfit", r.Profit, Name(r.Legs[0].From), r.ProfitPercent, r.OldestCapture.LocalDateTime));
        if (r.Residuals.Count > 0) text.AppendLine(L10n.Get("Shell.ResidualsPrefix") + string.Join(", ", r.Residuals.Select(kv => $"{kv.Value} {document!.Currencies.First(c => c.Id == kv.Key).Name}")));
        var description = text.ToString();
        System.Windows.Data.BindingOperations.ClearBinding(Details, TextBlock.TextProperty);
        System.Windows.Data.BindingOperations.ClearBinding(Details, System.Windows.Automation.AutomationProperties.NameProperty);
        Details.Inlines.Clear();
        System.Windows.Automation.AutomationProperties.SetName(Details, description);
        var names = r.Legs.SelectMany(l => new[] { Name(l.From), Name(l.To) })
            .Concat(r.Residuals.Keys.Select(Name)).Distinct().OrderByDescending(n => n.Length).ToArray();
        var pattern = "(" + string.Join("|", names.Select(System.Text.RegularExpressions.Regex.Escape)) + ")";
        foreach (var part in System.Text.RegularExpressions.Regex.Split(description, pattern))
        {
            if (names.Contains(part) && CurrencyBadge.Icon(part) is { } icon)
                Details.Inlines.Add(new System.Windows.Documents.InlineUIContainer(new Image { Source = icon, ToolTip = part, Width = 24, Height = 24, Margin = new Thickness(0, 0, 3, 0) }) { BaselineAlignment = BaselineAlignment.Center });
            else Details.Inlines.Add(new System.Windows.Documents.Run(part));
        }
    }

    private void ResetDetails(Func<string> text)
    {
        Loc.Text(Details, text);
        Loc.Set(Details, System.Windows.Automation.AutomationProperties.NameProperty, text);
    }

    private void Error(Exception ex) => SetOverlayStatus(() => L10n.Get("Shell.Check"), () => L10n.Get("Shell.ErrorPrefix") + LocalizedError.Message(ex));
    private static string ExecutionLabel(RouteResult result) => string.Join(" → ", result.Legs.Select(l =>
        l.Execution == LegExecution.Passive ? L10n.Get("Shell.PassiveOrder") : L10n.Get("Shell.ImmediateOrder")));

    private sealed class PairRow(BookSnapshot snapshot, WorkspaceDocument document) : LocalizedRow
    {
        public string[] Names => [document.Currencies.First(c => c.Id == snapshot.Have).Name, document.Currencies.First(c => c.Id == snapshot.Want).Name];
        public string Summary => L10n.Get("Shell.PairsSummary", snapshot.Available.Count, snapshot.Competing.Count);
        public string Timestamp => L10n.Get("Shell.CaptureTimestamp", snapshot.CapturedAt.LocalDateTime,
            L10n.Get(snapshot.Source == SnapshotSource.Demo ? "Shell.DemoMarker" : "Shell.ConfirmedMarker"));
    }

    private sealed class VariantRow(RouteResult result, WorkspaceDocument document) : LocalizedRow
    {
        public RouteResult Result { get; } = result;
        public string Label => $"{document.Currencies.First(c => c.Id == Result.Legs[0].From).Name}: {ExecutionLabel(Result)} · {Result.ProfitPercent:+0.##;-0.##;0}%";
    }

    private sealed class ResultRow(RouteGroup group, WorkspaceDocument document) : LocalizedRow
    {
        public RouteGroup Group { get; } = group;
        public RouteResult Result => Group.Preferred;
        public string[] Names => Result.Legs.Select(l => Name(l.From)).Append(Name(Result.Legs[^1].To)).ToArray();
        public string Route => string.Join(" → ", Result.Legs.Select(l => Name(l.From)).Append(Name(Result.Legs[^1].To)));
        public long Input => Result.StartingAmount;
        public long Output => Result.ReturnedAmount;
        public string Profit => (Result.Profit > 0 ? "+" : "") + Result.Profit.ToString("N0", L10n.Culture);
        public string StartName => Name(Result.Legs[0].From);
        public string ProfitColor => Result.Profit > 0 ? "#10B981" : Result.Profit < 0 ? "#EF4444" : "#94A3B8";
        public string Amounts => L10n.Get("Shell.RouteAmounts", Input, Output, Gold);
        public string Gold => Result.Gold?.ToString("N0", L10n.Culture) ?? L10n.Get("Shell.Unknown");
        public string Status => L10n.Get("Shell.RouteStatus", ExecutionLabel(Result), Result.ProfitPercent, Group.Variants.Count, Result.OldestCapture.LocalDateTime);
        private string Name(string id) => document.Currencies.First(c => c.Id == id).Name;
    }
}
