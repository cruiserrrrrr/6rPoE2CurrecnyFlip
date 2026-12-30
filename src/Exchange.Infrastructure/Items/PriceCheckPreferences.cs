using System.Text.Json;

namespace Exchange.Infrastructure.Items;

public sealed record PriceCheckPreferences(string Availability = "securable", string InitialSelection = "important")
{
    public static IReadOnlyList<TradeOption> AvailabilityOptions { get; } = [new("securable", "Мгновенный выкуп"), new("available", "Все доступные"), new("online", "Онлайн"), new("any", "Любой статус")];
    public static IReadOnlyList<TradeOption> InitialSelectionOptions { get; } = [new("important", "Важные"), new("all", "Все"), new("manual", "Вручную")];
    public static PriceCheckPreferences Load(string path)
    {
        try
        {
            var value = JsonSerializer.Deserialize<PriceCheckPreferences>(File.ReadAllText(path));
            if (value is not null) return new(
                AvailabilityOptions.Any(o => o.Id == value.Availability) ? value.Availability : "securable",
                InitialSelectionOptions.Any(o => o.Id == value.InitialSelection) ? value.InitialSelection : "important");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    public void Save(string path)
    {
        if (!AvailabilityOptions.Any(o => o.Id == Availability)) throw new InvalidDataException("Недоступный статус лотов.");
        if (!InitialSelectionOptions.Any(o => o.Id == InitialSelection)) throw new InvalidDataException("Недоступный режим выбора модов.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this)); File.Move(temporary, path, true);
    }
}
