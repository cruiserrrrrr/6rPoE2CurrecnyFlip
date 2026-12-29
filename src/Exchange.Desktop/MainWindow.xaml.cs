using System.Globalization;
using System.Net.Http;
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

    public MainWindow() : this(false) { }

    internal MainWindow(bool diagnosticMode)
    {
        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        InitializeOverlay(diagnosticMode);
        InitializeSearchFilters();
        InitializeUpdates();
        if (diagnosticMode) return;
        SourceInitialized += (_, _) =>
        {
            try { hotkey = new GlobalHotKey(this, async () => await CaptureGameAsync(), message => StatusLabel.Text = message); }
            catch (Exception ex) { Error(ex); }
        };
        Loaded += async (_, _) =>
        {
            if (!System.IO.File.Exists(workspacePath)) return;
            try { SetDocument(await WorkspaceStore.ReadAsync(workspacePath)); await RunSearch(); }
            catch (Exception ex) { StatusLabel.Text = "Не удалось загрузить сохранённые стаканы: " + ex.Message; }
        };
        Closed += (_, _) => { search?.Cancel(); hotkey?.Dispose(); };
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
        document = value;
        var selectedCurrency = StartCurrency.SelectedValue as string;
        StartCurrency.ItemsSource = value.Currencies;
        StartCurrency.SelectedValue = value.Currencies.Any(c => c.Id == selectedCurrency) ? selectedCurrency : value.Currencies.Any(c => c.Id == "chaos") ? "chaos" : value.Currencies[0].Id;
        PairsList.ItemsSource = value.Snapshots.GroupBy(s => (s.Have, s.Want))
            .Select(g => g.OrderByDescending(s => s.CapturedAt).First()).OrderByDescending(s => s.CapturedAt)
            .Select(s => new
            {
                Pair = value.Currencies.First(c => c.Id == s.Have).Name + " → " + value.Currencies.First(c => c.Id == s.Want).Name,
                Summary = $"Доступно: {s.Available.Count} · Конкуренты: {s.Competing.Count}",
                Timestamp = $"{s.CapturedAt.LocalDateTime:dd.MM HH:mm:ss} · {(s.Source == SnapshotSource.Demo ? "учебный пример" : "подтверждено") }"
            }).ToArray();
        var demo = value.Snapshots.Any(s => s.Source == SnapshotSource.Demo);
        SourceLabel.Text = $"{(demo ? "Учебные данные · " : "")}{value.League} · снимков: {value.Snapshots.Count}";
        searchDirty = true;
        ResultsGrid.ItemsSource = null;
        ResultsLabel.Text = "Маршруты обмена";
        EmptyTitle.Text = "Стаканы загружены";
        EmptyHint.Text = "Параметры поиска — в настройках. Нажми «Пересчитать маршруты».";
        Details.Text = "Выбери связку, чтобы увидеть шаги обмена.";
    }

    private async void DemoClick(object sender, RoutedEventArgs e)
    {
        SetDocument(DemoData.Create(DateTimeOffset.UtcNow));
        await RunSearch();
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "Стаканы 6rFlip (*.json)|*.json" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var imported = await WorkspaceStore.ReadAsync(picker.FileName);
            SetDocument(imported);
            await WorkspaceStore.WriteAsync(workspacePath, imported);
            await RunSearch();
        }
        catch (Exception ex) { Error(ex); }
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (document is null) { StatusLabel.Text = "Сначала загрузите стаканы."; return; }
        var picker = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "6rflip-books.json" };
        if (picker.ShowDialog(this) != true) return;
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
            foreach (var currency in new[] { editor.HaveCurrency, editor.WantCurrency })
                catalog[currency.Id] = currency.GoldPerUnit is null && catalog.TryGetValue(currency.Id, out var saved)
                    ? currency with { GoldPerUnit = saved.GoldPerUnit } : currency;
            var updated = previous with { Currencies = catalog.Values.ToArray(), Snapshots = [.. previous.Snapshots, item] };
            updated.Validate();
            if (!diagnosticMode) await WorkspaceStore.WriteAsync(workspacePath, updated);
            SetDocument(updated);
            await RunSearch();
            return true;
        }
        catch (Exception ex) { editor.ErrorLabel.Text = ex.Message; Error(ex); return false; }
    }

    private async void HistoryClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        StatusLabel.Text = "Загружаю последний завершённый час GGG…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var now = DateTimeOffset.UtcNow;
            var hour = HistoryClient.LatestCompletedHour(now);
            var page = await new HistoryClient(http).ReadHourAsync(hour, now);
            var markets = page.Markets.Where(m => m.League == "Conquerors of Wraeclast").ToArray();
            var cache = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(workspacePath)!, "history");
            System.IO.Directory.CreateDirectory(cache);
            await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(cache, $"{hour.ToUnixTimeSeconds()}.json"),
                System.Text.Json.JsonSerializer.Serialize(page));
            StatusLabel.Text = $"История {hour:yyyy-MM-dd HH:mm} UTC: {markets.Length} рынков Conquerors. Сохранена отдельно; живые стаканы не изменены.";
        }
        catch (Exception ex) { Error(ex); }
        finally { button.IsEnabled = true; }
    }

    private async void SearchClick(object sender, RoutedEventArgs e) => await RunSearch();
    internal async Task RunSearch()
    {
        if (document is null) { StatusLabel.Text = "Сначала загрузите стаканы."; return; }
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
            SetOverlayStatus("Считаю…", "Считаю объёмы и маршруты…");
            var report = await Task.Run(() => new RouteSearch().Find(data, options, DateTimeOffset.UtcNow, currentSearch.Token));
            if (currentSearch.IsCancellationRequested) return;
            CompactStatus.Text = "Готов";
            var groups = RouteGrouping.Create(report.Routes);
            ResultsGrid.ItemsSource = groups.Select(g => new ResultRow(g, data)).ToArray();
            ResultsLabel.Text = $"Маршруты · {groups.Count}";
            EmptyTitle.Text = "Связки не найдены";
            NoticesText.Text = string.Join("\n\n", report.Notices);
            EmptyHint.Text = report.Routes.Count == 0 ? report.Notices.FirstOrDefault(n =>
                !n.StartsWith("Суммарные хвосты")) ?? "Нет данных для полного цикла обменов" : "";
            StatusLabel.Text = report.Routes.Any(r => r.Demo) ? "Учебный пример. " : "";
            if (report.Truncated) StatusLabel.Text += "Достигнут лимит поиска. ";
            if (options.Budget > 1000) StatusLabel.Text += "Объём подобран выборочно. ";
            if (report.Routes.Count == 0) StatusLabel.Text += "Причины — в подробностях расчёта.";
            else StatusLabel.Text += options.Budget is null ? "Варианты одной связки собраны в её шагах." : "Объёмы подобраны под выбранный бюджет.";
            if (report.Routes.Count > 0) ResultsGrid.SelectedIndex = 0;
        }
        catch (SearchFieldException ex)
        {
            searchDirty = false;
            FilterError.Text = ex.Message;
            ResultsGrid.ItemsSource = null;
            EmptyTitle.Text = "Проверь включённое ограничение";
            EmptyHint.Text = ex.Message;
            SetOverlayStatus("Проверь фильтр", ex.Message);
            SetSettingsOpen(true);
            LimitsExpander.IsExpanded = true;
            ex.Field.Focus(); ex.Field.BringIntoView();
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
        if (ExecutionVariants.Items.Count == 0) Details.Text = "Выбери связку, чтобы увидеть шаги обмена.";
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
        Details.Text = text.ToString();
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
        public string Route => string.Join(" → ", Result.Legs.Select(l => Name(l.From)).Append(Name(Result.Legs[^1].To)));
        public long Input => Result.StartingAmount;
        public long Output => Result.ReturnedAmount;
        public string Profit => $"{(Result.Profit > 0 ? "+" : "")}{Result.Profit:N0} {Name(Result.Legs[0].From)}";
        public string ProfitColor => Result.Profit > 0 ? "#10B981" : Result.Profit < 0 ? "#EF4444" : "#94A3B8";
        public string Amounts => $"Нужно {Input:N0} {Name(Result.Legs[0].From)} → {Output:N0} · золото {Gold}";
        public string Gold => Result.Gold?.ToString("N0") ?? "неизвестно";
        public string Status => $"{ExecutionLabel(Result)} · {Result.ProfitPercent:+0.##;-0.##;0}%\nВариантов: {Group.Variants.Count} · {Result.OldestCapture.LocalDateTime:dd.MM HH:mm:ss}";
        private string Name(string id) => document.Currencies.First(c => c.Id == id).Name;
    }
}
