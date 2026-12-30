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
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        InitializeOverlay(diagnosticMode);
        InitializeSearchFilters();
        InitializeUpdates();
        InitializeAutomation();
        InitializePricePreferences(diagnosticMode);
        if (diagnosticMode) return;
        SourceInitialized += (_, _) =>
        {
            try { hotkey = new GlobalHotKey(this, async () => await CaptureGameAsync(), message => StatusLabel.Text = message, async () => await PriceHoveredItemAsync()); }
            catch (Exception ex) { Error(ex); }
        };
        Loaded += async (_, _) =>
        {
            try
            {
                if (System.IO.File.Exists(workspacePath)) { SetDocument(await WorkspaceStore.ReadAsync(workspacePath)); await RunSearch(automatic: true); }
            }
            catch (Exception ex) { StatusLabel.Text = "Не удалось загрузить сохранённые стаканы: " + ex.Message; }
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
            .Select(s => new
            {
                Names = new[] { value.Currencies.First(c => c.Id == s.Have).Name, value.Currencies.First(c => c.Id == s.Want).Name },
                Summary = $"Доступно: {s.Available.Count} · Конкуренты: {s.Competing.Count}",
                Timestamp = $"{s.CapturedAt.LocalDateTime:dd.MM HH:mm:ss} · {(s.Source == SnapshotSource.Demo ? "учебный пример" : "подтверждено") }"
            }).ToArray();
        var demo = value.Snapshots.Any(s => s.Source == SnapshotSource.Demo);
        SourceLabel.Text = $"{(demo ? "Учебные данные · " : "")}{value.League} · снимков: {value.Snapshots.Count}";
        searchDirty = true;
        ResultsGrid.ItemsSource = null;
        ResultsLabel.Text = "Маршруты обмена";
        EmptyTitle.Text = "Стаканы загружены";
        EmptyHint.Text = "Связки пересчитываются автоматически.";
        ResetDetails("Выбери связку, чтобы увидеть шаги обмена.");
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
        var picker = new OpenFileDialog { Filter = "Стаканы 6rFlip (*.json)|*.json" };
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
        if (document is null) { StatusLabel.Text = "Сначала загрузите стаканы."; return; }
        var picker = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "6rflip-books.json" };
        if (picker.ShowDialog(DialogOwner) != true) return;
        try { await WorkspaceStore.WriteAsync(picker.FileName, document); StatusLabel.Text = "Экспорт сохранён."; }
        catch (Exception ex) { Error(ex); }
    }

    private void BookClick(object sender, RoutedEventArgs e)
    {
        if (captureBusy) return;
        SetEditor(new BookEditor());
        SetSettingsOpen(false);
        SetCollapsed(false);
        OverlayTabs.SelectedItem = ReviewTab;
        SetOverlayStatus("Новая пара", "Заполни стакан и подтверди данные");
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
        catch (Exception ex) { editor.ErrorLabel.Text = ex.Message; Error(ex); return false; }
    }

    internal async Task RunSearch(bool automatic = false)
    {
        recalculateTimer.Stop();
        if (automationLifetime.IsCancellationRequested) return;
        if (document is null) { if (!automatic) StatusLabel.Text = "Сначала загрузите стаканы."; return; }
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
            if (!captureBusy) SetOverlayStatus("Считаю…", "Считаю объёмы и маршруты…");
            var selectedRoute = (ResultsGrid.SelectedItem as ResultRow)?.Group.Key;
            var report = await Task.Run(() => new RouteSearch().Find(data, options, DateTimeOffset.UtcNow, currentSearch.Token));
            if (currentSearch.IsCancellationRequested) return;
            if (!captureBusy) CompactStatus.Text = "Готов";
            var groups = RouteGrouping.Create(report.Routes);
            ResultsGrid.ItemsSource = groups.Select(g => new ResultRow(g, data)).ToArray();
            ResultsLabel.Text = $"Маршруты · {groups.Count}";
            EmptyTitle.Text = "Связки не найдены";
            NoticesText.Text = string.Join("\n\n", report.Notices);
            EmptyHint.Text = report.Routes.Count == 0 ? report.Notices.FirstOrDefault(n =>
                !n.StartsWith("Суммарные хвосты")) ?? "Нет данных для полного цикла обменов" : "";
            if (!captureBusy)
            {
                StatusLabel.Text = report.Routes.Any(r => r.Demo) ? "Учебный пример. " : "";
                if (report.Truncated) StatusLabel.Text += "Достигнут лимит поиска. ";
                if (options.Budget > 1000) StatusLabel.Text += "Объём подобран выборочно. ";
                if (report.Routes.Count == 0) StatusLabel.Text += "Причины — в подробностях расчёта.";
                else StatusLabel.Text += options.Budget is null ? "Варианты одной связки собраны в её шагах." : "Объёмы подобраны под выбранный бюджет.";
            }
            if (report.Routes.Count > 0) ResultsGrid.SelectedItem = ResultsGrid.Items.OfType<ResultRow>().FirstOrDefault(r => r.Group.Key == selectedRoute) ?? ResultsGrid.Items[0];
        }
        catch (SearchFieldException ex)
        {
            searchDirty = false;
            FilterError.Text = ex.Message;
            ResultsGrid.ItemsSource = null;
            EmptyTitle.Text = "Проверь включённое ограничение";
            EmptyHint.Text = ex.Message;
            SetOverlayStatus("Проверь фильтр", ex.Message);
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
        if (ExecutionVariants.Items.Count == 0) ResetDetails("Выбери связку, чтобы увидеть шаги обмена.");
    }

    private void SelectedVariantChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExecutionVariants.SelectedItem is not VariantRow variant) return;
        var r = variant.Result;
        var text = new StringBuilder();
        string Name(string id) => document!.Currencies.First(c => c.Id == id).Name;
        text.AppendLine($"Начать с {r.StartingAmount:N0} {Name(r.Legs[0].From)}. {ExecutionLabel(r)}.");
        foreach (var (leg, index) in r.Legs.Select((l, i) => (l, i)))
            text.AppendLine($"{index + 1}. Отдать {leg.Spent:N0} {Name(leg.From)} → получить {leg.Received:N0} {Name(leg.To)}; золото {leg.Gold?.ToString("N0") ?? "неизвестно"}; {(leg.Execution == LegExecution.Passive ? "своя заявка" : "встречные заявки")}");
        text.AppendLine($"Прибыль: {r.Profit:N0} {Name(r.Legs[0].From)} / {r.ProfitPercent:F2}%. Старейший снимок: {r.OldestCapture.LocalDateTime:T}.");
        if (r.Residuals.Count > 0) text.AppendLine("Остатки (в прибыль не включены): " + string.Join(", ", r.Residuals.Select(kv => $"{kv.Value} {document!.Currencies.First(c => c.Id == kv.Key).Name}")));
        var description = text.ToString();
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

    private void ResetDetails(string text)
    {
        Details.Text = text;
        System.Windows.Automation.AutomationProperties.SetName(Details, text);
    }

    private void Error(Exception ex) => SetOverlayStatus("Проверь", "Ошибка: " + ex.Message);
    private static string ExecutionLabel(RouteResult result) => string.Join(" → ", result.Legs.Select(l =>
        l.Execution == LegExecution.Passive ? "своя заявка" : "встречная заявка"));

    private sealed class VariantRow(RouteResult result, WorkspaceDocument document)
    {
        public RouteResult Result { get; } = result;
        public string Label => $"{document.Currencies.First(c => c.Id == Result.Legs[0].From).Name}: {ExecutionLabel(Result)} · {Result.ProfitPercent:+0.##;-0.##;0}%";
    }

    private sealed class ResultRow(RouteGroup group, WorkspaceDocument document)
    {
        public RouteGroup Group { get; } = group;
        public RouteResult Result => Group.Preferred;
        public string[] Names => Result.Legs.Select(l => Name(l.From)).Append(Name(Result.Legs[^1].To)).ToArray();
        public string Route => string.Join(" → ", Result.Legs.Select(l => Name(l.From)).Append(Name(Result.Legs[^1].To)));
        public long Input => Result.StartingAmount;
        public long Output => Result.ReturnedAmount;
        public string Profit => $"{(Result.Profit > 0 ? "+" : "")}{Result.Profit:N0}";
        public string StartName => Name(Result.Legs[0].From);
        public string ProfitColor => Result.Profit > 0 ? "#10B981" : Result.Profit < 0 ? "#EF4444" : "#94A3B8";
        public string Amounts => $"{Input:N0} → {Output:N0} · золото {Gold}";
        public string Gold => Result.Gold?.ToString("N0") ?? "неизвестно";
        public string Status => $"{ExecutionLabel(Result)} · {Result.ProfitPercent:+0.##;-0.##;0}%\nВариантов: {Group.Variants.Count} · {Result.OldestCapture.LocalDateTime:dd.MM HH:mm:ss}";
        private string Name(string id) => document.Currencies.First(c => c.Id == id).Name;
    }
}
