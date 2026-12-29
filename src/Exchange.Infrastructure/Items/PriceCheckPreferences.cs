using System.Text.Json;

namespace Exchange.Infrastructure.Items;

public sealed record PriceCheckPreferences(string Availability = "securable")
{
    public static IReadOnlyList<TradeOption> AvailabilityOptions { get; } = [new("securable", "Мгновенный выкуп"), new("available", "Все доступные"), new("online", "Онлайн"), new("any", "Любой статус")];
    public static PriceCheckPreferences Load(string path)
    {
        try
        {
            var value = JsonSerializer.Deserialize<PriceCheckPreferences>(File.ReadAllText(path));
            if (value is not null && AvailabilityOptions.Any(o => o.Id == value.Availability)) return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    public void Save(string path)
    {
        if (!AvailabilityOptions.Any(o => o.Id == Availability)) throw new InvalidDataException("Недоступный статус лотов.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this)); File.Move(temporary, path, true);
    }
}
