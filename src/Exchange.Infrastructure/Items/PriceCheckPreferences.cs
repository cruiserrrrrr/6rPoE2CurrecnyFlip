using System.Text.Json;
using Exchange.Core.Localization;

namespace Exchange.Infrastructure.Items;

public sealed record PriceCheckPreferences(string Availability = "securable", string InitialSelection = "important", string EstimateCurrency = "divine", bool CurrencyNames = false)
{
    public static IReadOnlyList<TradeOption> AvailabilityOptions => [new("securable", L10n.Get("Price.AvailabilityInstant")), new("available", L10n.Get("Price.AvailabilityAvailable")), new("online", L10n.Get("Price.AvailabilityOnline")), new("any", L10n.Get("Price.AvailabilityAny"))];
    public static IReadOnlyList<TradeOption> InitialSelectionOptions => [new("important", L10n.Get("Price.SelectionImportant")), new("all", L10n.Get("Price.SelectionAll")), new("manual", L10n.Get("Price.SelectionManual"))];
    public static IReadOnlyList<TradeOption> EstimateCurrencyOptions { get; } = [new("divine", "Divine Orb"), new("chaos", "Chaos Orb"), new("exalted", "Exalted Orb")];
    public static PriceCheckPreferences Load(string path)
    {
        try
        {
            var value = JsonSerializer.Deserialize<PriceCheckPreferences>(File.ReadAllText(path));
            if (value is not null) return new(
                AvailabilityOptions.Any(o => o.Id == value.Availability) ? value.Availability : "securable",
                InitialSelectionOptions.Any(o => o.Id == value.InitialSelection) ? value.InitialSelection : "important",
                EstimateCurrencyOptions.Any(o => o.Id == value.EstimateCurrency) ? value.EstimateCurrency : "divine", value.CurrencyNames);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    public void Save(string path)
    {
        if (!AvailabilityOptions.Any(o => o.Id == Availability)) throw LocalizedError.Create(text => new InvalidDataException(text), "Price.InvalidAvailability");
        if (!InitialSelectionOptions.Any(o => o.Id == InitialSelection)) throw LocalizedError.Create(text => new InvalidDataException(text), "Price.InvalidSelection");
        if (!EstimateCurrencyOptions.Any(o => o.Id == EstimateCurrency)) throw LocalizedError.Create(text => new InvalidDataException(text), "Price.InvalidEstimateCurrency");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this)); File.Move(temporary, path, true);
    }
}
