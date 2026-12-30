using Exchange.Core.Localization;
namespace Exchange.Core;

public static class Validation
{
    public static void Validate(this WorkspaceDocument document)
    {
        if (document.Currencies is null || document.Snapshots is null)
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.CatalogRequired");
        if (document.SchemaVersion != 1) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.WorkspaceSchema");
        if (string.IsNullOrWhiteSpace(document.League)) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.LeagueRequired");
        if (document.Currencies.Count is 0 or > 2000) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.CatalogSize");
        var ids = document.Currencies.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count != document.Currencies.Count || ids.Any(string.IsNullOrWhiteSpace))
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.CurrencyIds");
        if (document.Currencies.Any(c => c.GoldPerUnit is < 0 or > 1_000_000 || string.IsNullOrWhiteSpace(c.Name)))
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.CurrencyInvalid");
        if (document.Snapshots.Count > 10_000) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.TooManySnapshots");
        if (document.Snapshots.Select(s => s.Id).Distinct().Count() != document.Snapshots.Count)
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.SnapshotIds");
        var sources = document.Snapshots.Select(s => s.Source == SnapshotSource.Demo).Distinct().ToArray();
        if (sources.Length > 1) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.MixedDemo");
        foreach (var s in document.Snapshots)
        {
            if (s.Available is null || s.Competing is null) throw LocalizedError.Create(text => new ArgumentException(text), "Engine.BothSidesRequired");
            if (string.IsNullOrWhiteSpace(s.Id) || s.League != document.League || s.Have == s.Want ||
                !ids.Contains(s.Have) || !ids.Contains(s.Want) || !Enum.IsDefined(s.Source))
                throw LocalizedError.Create(text => new ArgumentException(text), "Engine.SnapshotInvalid");
            if (s.Confidence is < 0 or > 1 || s.Available.Count > 100 || s.Competing.Count > 100)
                throw LocalizedError.Create(text => new ArgumentException(text), "Engine.SnapshotDepth");
            foreach (var row in s.Available.Concat(s.Competing))
            {
                if (row.Ratio is <= 0 or > 1_000_000_000 || row.Stock is < 0 or > 1_000_000_000 ||
                    row.RatioUncertainty < 0 || row.RatioUncertainty >= row.Ratio)
                    throw LocalizedError.Create(text => new ArgumentException(text), "Engine.RatioInvalid");
                if (row.RatioNumerator.HasValue != row.RatioDenominator.HasValue ||
                    row.RatioNumerator is <= 0 or > 1_000_000_000 || row.RatioDenominator is <= 0 or > 1_000_000_000 ||
                    (row.RatioNumerator is { } n && row.RatioDenominator is { } d && n / d != row.Ratio))
                    throw LocalizedError.Create(text => new ArgumentException(text), "Engine.OriginalRatioInvalid");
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
            throw LocalizedError.Create(text => new ArgumentException(text), "Engine.LimitsInvalid");
    }
}
