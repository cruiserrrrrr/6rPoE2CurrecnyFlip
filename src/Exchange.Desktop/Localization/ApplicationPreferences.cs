using System.IO;
using System.Text.Json;

namespace Exchange.Desktop.Localization;

internal sealed record ApplicationPreferences(string Language = "en")
{
    internal static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "6rFlip", "app-settings.json");
    internal static ApplicationPreferences Load(string? path = null)
    {
        try
        {
            var value = JsonSerializer.Deserialize<ApplicationPreferences>(File.ReadAllText(path ?? FilePath));
            return new(value?.Language == "ru" ? "ru" : "en");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    internal void Save(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new ApplicationPreferences(Language == "ru" ? "ru" : "en")));
        File.Move(temporary, path, true);
    }
}
