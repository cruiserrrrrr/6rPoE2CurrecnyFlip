using Exchange.Desktop.Localization;
using Exchange.Core.Localization;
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
        Loc.Text(HistoryStatus, () => L10n.Get("Shell.CheckingHistory"));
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
            Loc.Text(HistoryStatus, () => (result.Error is null ? "" : result.Error + ". ") +
                (hour is { } time ? L10n.Get("Shell.HistoryPeriod", time.LocalDateTime, time.AddHours(1).LocalDateTime) : L10n.Get("Shell.NoHistorySummary")) +
                L10n.Get("Shell.NextHistoryCheck", result.NextCheck.LocalDateTime));
            await RefreshScanPlanAsync();
            // History changes the scan queue; executable route inputs remain confirmed books only.
            if (document is not null) ScheduleCalculation();
        }
        catch (OperationCanceledException) when (automationLifetime.IsCancellationRequested) { }
        catch (Exception ex) { Loc.Text(HistoryStatus, () => L10n.Get("Shell.HistoryFailed") + LocalizedError.Message(ex)); }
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Loc.Text(HistoryStatus, () => L10n.Get("Shell.LeagueSaveFailed")); }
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
            Loc.Text(ScanQueueLabel, () => L10n.Get("Shell.ScanCount", rows.Length));
            Loc.Text(ScanCoverage, () => L10n.Get("Shell.MarketCount", plan.ActiveMarkets) + (plan.UnmappedMarkets > 0 ? L10n.Get("Shell.UnmappedCount", plan.UnmappedMarkets) : ""));
            Loc.Text(ScanEmpty, () => history.Count == 0 ? L10n.Get("Shell.HistoryUnavailable") :
                plan.ActiveMarkets == 0 ? L10n.Get("Shell.NoActiveHistory") :
                L10n.Get("Shell.QueueComplete"));
            UpdateActiveScan();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Loc.Text(ScanEmpty, () => L10n.Get("Shell.QueueFailed") + LocalizedError.Message(ex)); }
        finally { if (ReferenceEquals(planning, current)) planning = null; }
    }

    private sealed class ScanRow(ScanCandidate candidate) : LocalizedRow
    {
        public ScanCandidate Candidate { get; } = candidate;
        public string[] Names => Candidate.Path.Select(c => c.Name).ToArray();
        public string Reason => Candidate.Reason;
        public string Progress => L10n.Get("Shell.ScansRemaining", Candidate.Steps.Count, Candidate.HistoryHour.LocalDateTime, Candidate.HistoryHour.AddHours(1).LocalDateTime);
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
            Loc.Content(NextScanButton, () => L10n.Get("Shell.NextPair"));
            return;
        }
        bool Captured(ScanPair pair) => document is { } d && d.League == activeScanLeague && d.Snapshots.Any(s =>
            s.Source != SnapshotSource.Demo && s.Confidence >= .8m && s.CapturedAt >= scanStarted.AddSeconds(-1) &&
            ScanPlanner.PairKey(s.Have, s.Want) == pair.Key);
        var next = activeScan.Steps.FirstOrDefault(p => !Captured(p));
        if (next is null)
        {
            activeScan = null; ActiveScanPanel.Visibility = Visibility.Collapsed;
            Loc.Content(NextScanButton, () => L10n.Get("Shell.ScanComplete"));
            return;
        }
        ActiveScanPanel.Visibility = Visibility.Visible;
        ActiveHave.CurrencyName = next.Have.Name; ActiveWant.CurrencyName = next.Want.Name;
        var currentScan = activeScan;
        Loc.Text(ActiveScanHint, () => L10n.Get("Shell.ScanStep", currentScan.Steps.Count(p => Captured(p)) + 1, currentScan.Steps.Count));
        Loc.Content(NextScanButton, () => L10n.Get("Shell.ContinueScan"));
    }

    internal bool DiagnosticHistoryStarted => historyService is not null || historyTimer.IsEnabled;
    internal async Task LoadDiagnosticHistoryAsync(IReadOnlyList<HistoryHour> hours)
    {
        historyHours = hours; RefreshItemEstimate(); PopulateHistoryLeagues(); await RefreshScanPlanAsync();
    }
}
