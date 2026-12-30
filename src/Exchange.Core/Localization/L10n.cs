using System.Globalization;
using System.Resources;

namespace Exchange.Core.Localization;

/// <summary>Application text only; game data and parser culture stay unchanged.</summary>
public static class L10n
{
    private static string language = "en";
    private static readonly IReadOnlyDictionary<string, ResourceManager> Managers =
        new Dictionary<string, ResourceManager>(StringComparer.Ordinal)
        {
            ["Shell"] = new("Exchange.Core.Localization.Shell", typeof(L10n).Assembly),
            ["Price"] = new("Exchange.Core.Localization.Price", typeof(L10n).Assembly),
            ["Engine"] = new("Exchange.Core.Localization.Engine", typeof(L10n).Assembly)
        };

    public static string Language => Volatile.Read(ref language);
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Language == "ru" ? "ru-RU" : "en-US");
    public static event EventHandler? LanguageChanged;
    public static event EventHandler? TextChanged;
    private static string captureHotkey = "Alt+V", itemHotkey = "Ctrl+D";
    public static void SetHotkeyLabels(string capture, string item)
    {
        if (capture == captureHotkey && item == itemHotkey) return;
        captureHotkey = capture; itemHotkey = item;
        TextChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void SetLanguage(string? value)
    {
        var next = string.Equals(value, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
        if (Interlocked.Exchange(ref language, next) != next) { LanguageChanged?.Invoke(null, EventArgs.Empty); TextChanged?.Invoke(null, EventArgs.Empty); }
    }

    public static string Get(string key, params object?[] args)
    {
        var prefix = key.Split('.', 2)[0];
        if (!Managers.TryGetValue(prefix, out var manager)) throw new ArgumentException("Unknown localization resource: " + key, nameof(key));
        var culture = Culture;
        var text = manager.GetString(key, culture) ?? throw new MissingManifestResourceException("Missing localized text: " + key);
        text = text.Replace("{CaptureHotkey}", captureHotkey).Replace("{ItemHotkey}", itemHotkey);
        return args.Length == 0 ? text : string.Format(culture, text, args);
    }
}
