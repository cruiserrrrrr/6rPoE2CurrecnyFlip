using Exchange.Core;
using System.IO;
using System.Text.Json;

namespace Exchange.Desktop.Localization;

internal sealed record ApplicationPreferences(string Language = "en", HotkeyBindings? Hotkeys = null)
{
    internal static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "6rFlip", "app-settings.json");
    internal static ApplicationPreferences Load(string? path = null)
    {
        try
        {
            var value = JsonSerializer.Deserialize<ApplicationPreferences>(File.ReadAllText(path ?? FilePath));
            return (value ?? new()).Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    internal HotkeyBindings Bindings => Hotkeys is { Capture: not null, Item: not null, ValidationKey: null } valid ? valid : HotkeyBindings.Default;
    private ApplicationPreferences Normalize() => new(Language == "ru" ? "ru" : "en", Bindings);
    internal void Save(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Normalize()));
        File.Move(temporary, path, true);
    }
}
