using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Exchange.Core;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

public partial class MainWindow
{
    private readonly CancellationTokenSource automationLifetime = new();
    private readonly DispatcherTimer recalculateTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer historyTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private readonly DispatcherTimer ageTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private HttpClient? historyHttp;
    private HistoryRefreshService? historyService;
    private IReadOnlyList<HistoryHour> historyHours = [];
    private CancellationTokenSource? planning;
    private bool changingDocument;
    private bool changingLeague;
    private bool historyBusy;
    private ScanCandidate? activeScan;
    private string? activeScanLeague;
    private DateTimeOffset scanStarted;
    private string? preferredLeague;
    private string AutomationPath => Path.Combine(Path.GetDirectoryName(workspacePath)!, "history-league.txt");
    private string HistoryLeague => HistoryLeagueBox.SelectedItem as string ?? preferredLeague ?? document?.League ?? "";

    private void InitializeAutomation()
    {
        recalculateTimer.Tick += async (_, _) => { recalculateTimer.Stop(); await RunSearch(automatic: true); };
        historyTimer.Tick += async (_, _) => await RefreshHistoryAsync();
        ageTimer.Tick += async (_, _) =>
        {
            await RefreshScanPlanAsync();
            if (UseFreshness.IsChecked == true) ScheduleCalculation();
        };
        Closed += (_, _) =>
        {
            recalculateTimer.Stop(); historyTimer.Stop(); ageTimer.Stop();
            automationLifetime.Cancel(); planning?.Cancel(); search?.Cancel(); historyHttp?.Dispose();
        };
    }

    private async Task StartAutomationAsync()
    {
        if (diagnosticMode) return;
        try { if (File.Exists(AutomationPath)) preferredLeague = (await File.ReadAllTextAsync(AutomationPath)).Trim(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        historyHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        changingLeague = true; HistoryLeagueBox.SelectedItem = null; changingLeague = false;
        PopulateHistoryLeagues();
        historyService = new(new HistoryClient(historyHttp), Path.Combine(Path.GetDirectoryName(workspacePath)!, "history"));
        historyTimer.Start(); ageTimer.Start();
        await RefreshHistoryAsync();
    }

    private void ScheduleCalculation()
    {
        if (changingDocument || automationLifetime.IsCancellationRequested || document is null) return;
        recalculateTimer.Stop(); recalculateTimer.Start();
    }

    private async void HistoryClick(object sender, RoutedEventArgs e) => await RefreshHistoryAsync();
    private async Task RefreshHistoryAsync()
    {
        if (historyService is null || historyBusy || automationLifetime.IsCancellationRequested) return;
        historyBusy = true; HistoryRefreshButton.IsEnabled = false;
        HistoryStatus.Text = "Проверяю историю GGG…";
        try
        {
            var result = await historyService.RefreshAsync(DateTimeOffset.UtcNow, automationLifetime.Token);
            if (automationLifetime.IsCancellationRequested) return;
            historyTimer.Stop();
            historyTimer.Interval = TimeSpan.FromSeconds(Math.Clamp((result.NextCheck - DateTimeOffset.UtcNow).TotalSeconds, 1, 1800));
            historyTimer.Start();
            historyHours = result.Hours;
            RefreshItemEstimate();
            PopulateHistoryLeagues();
            var hour = historyHours.FirstOrDefault()?.Hour;
            HistoryStatus.Text = (result.Error is null ? "" : result.Error + ". ") +
                (hour is { } time ? $"Сводка {time.LocalDateTime:dd.MM HH:mm}–{time.AddHours(1).LocalDateTime:HH:mm}. " : "Сводки ещё нет. ") +
                $"Следующая проверка {result.NextCheck.LocalDateTime:HH:mm}.";
            await RefreshScanPlanAsync();
            // History changes the scan queue; executable route inputs remain confirmed books only.
            if (document is not null) ScheduleCalculation();
        }
        catch (OperationCanceledException) when (automationLifetime.IsCancellationRequested) { }
        catch (Exception ex) { HistoryStatus.Text = "Не удалось обновить историю: " + ex.Message; }
        finally { historyBusy = false; HistoryRefreshButton.IsEnabled = true; }
    }

    private void PopulateHistoryLeagues()
    {
        var previous = HistoryLeagueBox.SelectedItem as string;
        var available = historyHours.FirstOrDefault()?.Page.Markets.Select(m => m.League).Distinct().Order().ToList() ?? [];
        available = available.Concat(Exchange.Infrastructure.Items.TradeCatalog.Bundled.Leagues).Distinct().Order().ToList();
        if (document is not null && !available.Contains(document.League)) available.Add(document.League);
        changingLeague = true;
        HistoryLeagueBox.ItemsSource = available;
        var wanted = previous ?? preferredLeague ?? document?.League;
        HistoryLeagueBox.SelectedItem = available.Contains(wanted ?? "") ? wanted : historyHours.FirstOrDefault()?.Page.Markets
            .GroupBy(m => m.League).OrderByDescending(g => g.Count(m => m.Volume.Values.Any(v => v > 0))).FirstOrDefault()?.Key ?? available.FirstOrDefault(l => l != "Standard" && !l.Contains("Hardcore", StringComparison.OrdinalIgnoreCase)) ?? available.FirstOrDefault();
        changingLeague = false;
        priceCheck?.SetLeague(HistoryLeague);
    }

    private async void HistoryLeagueChanged(object sender, SelectionChangedEventArgs e)
    {
        if (changingLeague || HistoryLeagueBox is null) return;
        preferredLeague = HistoryLeague;
        priceCheck?.SetLeague(HistoryLeague);
        activeScan = null; UpdateActiveScan();
        if (!diagnosticMode && !string.IsNullOrEmpty(preferredLeague))
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AutomationPath)!);
                await File.WriteAllTextAsync(AutomationPath, preferredLeague);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { HistoryStatus.Text = "Лига выбрана, но настройка не сохранена."; }
        await RefreshScanPlanAsync();
    }

    private async Task RefreshScanPlanAsync()
    {
        if (automationLifetime.IsCancellationRequested) return;
        planning?.Cancel();
        using var current = CancellationTokenSource.CreateLinkedTokenSource(automationLifetime.Token);
        planning = current;
        var history = historyHours; var market = document; var league = HistoryLeague;
        var selected = (ScanQueue.SelectedItem as ScanRow)?.Candidate.Id;
        try
        {
            var plan = await Task.Run(() => ScanPlanner.Build(history, market, league, DateTimeOffset.UtcNow, current.Token), current.Token);
            if (current.IsCancellationRequested) return;
            var rows = plan.Candidates.Select(c => new ScanRow(c)).ToArray();
            ScanQueue.ItemsSource = rows;
            ScanQueue.SelectedItem = rows.FirstOrDefault(r => r.Candidate.Id == selected) ?? rows.FirstOrDefault();
            ScanQueueLabel.Text = $"Что проверить · {rows.Length}";
            ScanCoverage.Text = $"Активных рынков: {plan.ActiveMarkets}" + (plan.UnmappedMarkets > 0 ? $" · без названий: {plan.UnmappedMarkets}" : "");
            ScanEmpty.Text = history.Count == 0 ? "История пока недоступна. Снимки можно добавлять во вкладке «Пары»." :
                plan.ActiveMarkets == 0 ? "Нет свежей истории активных рынков этой лиги. Сохранённые стаканы доступны во вкладке «Пары»." :
                "Очередь проверена. Новые подсказки появятся после обновления истории или устаревания снимков.";
            UpdateActiveScan();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ScanEmpty.Text = "Не удалось составить очередь: " + ex.Message; }
        finally { if (ReferenceEquals(planning, current)) planning = null; }
    }

    private sealed record ScanRow(ScanCandidate Candidate)
    {
        public string[] Names => Candidate.Path.Select(c => c.Name).ToArray();
        public string Reason => Candidate.Reason;
        public string Progress => $"Снимков осталось: {Candidate.Steps.Count} · {Candidate.HistoryHour.LocalDateTime:HH:mm}–{Candidate.HistoryHour.AddHours(1).LocalDateTime:HH:mm}";
    }

    private void StartScanClick(object sender, RoutedEventArgs e)
    {
        if (ScanQueue.SelectedItem is not ScanRow row) return;
        activeScan = row.Candidate; activeScanLeague = HistoryLeague; scanStarted = DateTimeOffset.UtcNow;
        UpdateActiveScan();
        DiscoveryScroll.ScrollToTop();
    }
    private void StopScanClick(object sender, RoutedEventArgs e) { activeScan = null; UpdateActiveScan(); }
    private void ShowScanQueueClick(object sender, RoutedEventArgs e) { SetSettingsOpen(false); OverlayTabs.SelectedItem = DiscoveryTab; }

    private void UpdateActiveScan()
    {
        if (activeScan is null)
        {
            ActiveScanPanel.Visibility = Visibility.Collapsed;
            NextScanButton.Content = "Выбрать следующую пару для проверки";
            return;
        }
        bool Captured(ScanPair pair) => document is { } d && d.League == activeScanLeague && d.Snapshots.Any(s =>
            s.Source != SnapshotSource.Demo && s.Confidence >= .8m && s.CapturedAt >= scanStarted.AddSeconds(-1) &&
            ScanPlanner.PairKey(s.Have, s.Want) == pair.Key);
        var next = activeScan.Steps.FirstOrDefault(p => !Captured(p));
        if (next is null)
        {
            activeScan = null; ActiveScanPanel.Visibility = Visibility.Collapsed;
            NextScanButton.Content = "Проверка завершена · выбрать следующую";
            return;
        }
        ActiveScanPanel.Visibility = Visibility.Visible;
        ActiveHave.CurrencyName = next.Have.Name; ActiveWant.CurrencyName = next.Want.Name;
        ActiveScanHint.Text = $"Шаг {activeScan.Steps.Count(p => Captured(p)) + 1} из {activeScan.Steps.Count}: выбери пару в игре, зажми Alt над курсом и нажми V. Затем подтверди снимок.";
        NextScanButton.Content = "Продолжить проверку выбранной связки";
    }

    internal bool DiagnosticHistoryStarted => historyService is not null || historyTimer.IsEnabled;
    internal async Task LoadDiagnosticHistoryAsync(IReadOnlyList<HistoryHour> hours)
    {
        historyHours = hours; RefreshItemEstimate(); PopulateHistoryLeagues(); await RefreshScanPlanAsync();
    }
}
