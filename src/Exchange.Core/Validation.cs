namespace Exchange.Core;

public static class Validation
{
    public static void Validate(this WorkspaceDocument document)
    {
        if (document.Currencies is null || document.Snapshots is null)
            throw new ArgumentException("Currency catalog and snapshots are required.");
        if (document.SchemaVersion != 1) throw new ArgumentException("Unsupported workspace schema.");
        if (string.IsNullOrWhiteSpace(document.League)) throw new ArgumentException("League is required.");
        if (document.Currencies.Count is 0 or > 2000) throw new ArgumentException("Invalid currency catalog size.");
        var ids = document.Currencies.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count != document.Currencies.Count || ids.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Currency IDs must be unique and nonempty.");
        if (document.Currencies.Any(c => c.GoldPerUnit is < 0 or > 1_000_000 || string.IsNullOrWhiteSpace(c.Name)))
            throw new ArgumentException("Invalid currency name or gold tariff.");
        if (document.Snapshots.Count > 10_000) throw new ArgumentException("Too many snapshots in one workspace.");
        if (document.Snapshots.Select(s => s.Id).Distinct().Count() != document.Snapshots.Count)
            throw new ArgumentException("Snapshot IDs must be unique.");
        var sources = document.Snapshots.Select(s => s.Source == SnapshotSource.Demo).Distinct().ToArray();
        if (sources.Length > 1) throw new ArgumentException("Demo and real snapshots cannot be mixed.");
        foreach (var s in document.Snapshots)
        {
            if (s.Available is null || s.Competing is null) throw new ArgumentException("Both order-book sides are required.");
            if (string.IsNullOrWhiteSpace(s.Id) || s.League != document.League || s.Have == s.Want ||
                !ids.Contains(s.Have) || !ids.Contains(s.Want) || !Enum.IsDefined(s.Source))
                throw new ArgumentException("Invalid snapshot identity, league or currencies.");
            if (s.Confidence is < 0 or > 1 || s.Available.Count > 100 || s.Competing.Count > 100)
                throw new ArgumentException("Invalid snapshot confidence or depth.");
            foreach (var row in s.Available.Concat(s.Competing))
            {
                if (row.Ratio is <= 0 or > 1_000_000_000 || row.Stock is < 0 or > 1_000_000_000 ||
                    row.RatioUncertainty < 0 || row.RatioUncertainty >= row.Ratio)
                    throw new ArgumentException("Invalid ratio, stock or uncertainty.");
                if (row.RatioNumerator.HasValue != row.RatioDenominator.HasValue ||
                    row.RatioNumerator is <= 0 or > 1_000_000_000 || row.RatioDenominator is <= 0 or > 1_000_000_000 ||
                    (row.RatioNumerator is { } n && row.RatioDenominator is { } d && n / d != row.Ratio))
                    throw new ArgumentException("Invalid original ratio operands.");
            }
        }
    }

    public static void Validate(this SearchOptions o)
    {
        if (o.Budget is < 1 or > 1_000_000_000 || (o.Budget.HasValue && string.IsNullOrWhiteSpace(o.StartCurrency)) ||
            o.MaximumHops is < 2 or > 5 ||
            o.MaximumPassiveLegs is < 0 or > 5 || o.MaximumExpansions is < 1 or > 1_000_000 ||
            o.MaximumPassiveReceive is < 1 or > 1_000_000_000 ||
            o.MaximumGold < 0 || o.MinimumProfit < 0 || o.MinimumProfitPercent < 0 ||
            o.SlippageBasisPoints is < 0 or >= 10_000 || o.ImprovePassiveBasisPoints is < 0 or >= 10_000 ||
            o.MinimumConfidence is < 0 or > 1 || o.MaximumAge <= TimeSpan.Zero || o.MaximumCaptureGap < TimeSpan.Zero ||
            !Enum.IsDefined(o.Mode) || !Enum.IsDefined(o.Kind))
            throw new ArgumentException("Некорректные ограничения: бюджет 1–1 000 000 000 в выбранной валюте, длина маршрута 2–5.");
    }
}
