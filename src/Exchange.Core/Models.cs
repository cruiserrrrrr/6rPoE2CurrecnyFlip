using Exchange.Core.Localization;

namespace Exchange.Core;

public enum SnapshotSource { Manual, Ocr, Demo }
public enum ExecutionMode { Immediate, Passive, Mixed }
public enum RouteKind { All, Spread, Triangle, Chain }
public enum LegExecution { Immediate, Passive }

public sealed record Currency(string Id, string Name, long? GoldPerUnit);

// Ratio is always I Want units / I Have units, irrespective of how the UI prints it.
// Stock is I Want units for Available; I Have units for Competing.
// RatioUncertainty is an absolute bound, NOT a percentage. Zero means known exact.
public sealed record BookRow(decimal Ratio, long? Stock, bool Aggregate = false,
    decimal RatioUncertainty = 0, decimal? RatioNumerator = null, decimal? RatioDenominator = null);

public sealed record BookSnapshot(string Id, string League, string Have, string Want,
    DateTimeOffset CapturedAt, SnapshotSource Source, IReadOnlyList<BookRow> Available,
    IReadOnlyList<BookRow> Competing, decimal Confidence = 1m);

public sealed record WorkspaceDocument(int SchemaVersion, string League,
    IReadOnlyList<Currency> Currencies, IReadOnlyList<BookSnapshot> Snapshots);

public sealed record SearchOptions
{
    public string? StartCurrency { get; init; }
    public long? Budget { get; init; }
    public decimal? MinimumProfit { get; init; }
    public decimal? MinimumProfitPercent { get; init; }
    public long? MaximumGold { get; init; }
    public bool RequireKnownGold { get; init; }
    public RouteKind Kind { get; init; } = RouteKind.All;
    public ExecutionMode Mode { get; init; } = ExecutionMode.Mixed;
    public int MaximumHops { get; init; } = 5;
    public int MaximumPassiveLegs { get; init; } = 5;
    public int MaximumExpansions { get; init; } = 20_000;
    public TimeSpan? MaximumAge { get; init; }
    public TimeSpan? MaximumCaptureGap { get; init; }
    public decimal MinimumConfidence { get; init; }
    public decimal SlippageBasisPoints { get; init; }
    public decimal ImprovePassiveBasisPoints { get; init; }
    public long MaximumPassiveReceive { get; init; } = 1_000_000_000;
    public string? RequiredCurrency { get; init; }
    public IReadOnlySet<string> ExcludedCurrencies { get; init; } = new HashSet<string>();
}

public sealed record QuoteLevel(decimal Rate, long? ReceiveStock,
    decimal? ReceiveUnits = null, decimal? PayUnits = null);
public sealed record DirectedQuote(string From, string To, LegExecution Execution,
    IReadOnlyList<QuoteLevel> Levels, string SnapshotId, DateTimeOffset CapturedAt,
    SnapshotSource Source, bool HasUnknownDepth);
public sealed record Fill(long Spent, long Received, long Unspent, long? Gold);
public sealed record RouteLeg(string From, string To, LegExecution Execution,
    long Spent, long Received, long? Gold, string SnapshotId);
public sealed record RouteResult(string Key, RouteKind Kind, IReadOnlyList<RouteLeg> Legs,
    long StartingAmount, long ReturnedAmount, long Profit, decimal ProfitPercent,
    long? Gold, IReadOnlyDictionary<string, long> Residuals, DateTimeOffset OldestCapture,
    bool Conditional, bool Demo)
{
    public decimal? ProfitPer100KGold => Gold is > 0 ? Profit * 100_000m / Gold.Value : null;
}
public sealed record SearchReport(IReadOnlyList<RouteResult> Routes,
    IReadOnlyList<LocalizedMessage> LocalizedNotices, bool Truncated)
{
    public IReadOnlyList<string> Notices => LocalizedNotices.Select(n => n.Text).ToArray();
}
