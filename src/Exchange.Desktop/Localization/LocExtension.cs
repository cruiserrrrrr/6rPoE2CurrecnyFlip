using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using Exchange.Core.Localization;

namespace Exchange.Desktop.Localization;

[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;
    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = LocalizedStrings.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}

public sealed class LocalizedStrings : INotifyPropertyChanged
{
    public static LocalizedStrings Instance { get; } = new();
    public string this[string key] => L10n.Get(key);
    public string Language => L10n.Language;
    public event PropertyChangedEventHandler? PropertyChanged;
    private LocalizedStrings() => L10n.LanguageChanged += (_, _) =>
    {
        void Update() { PropertyChanged?.Invoke(this, new("Item[]")); PropertyChanged?.Invoke(this, new(nameof(Language))); }
        if (Application.Current is { } app && !app.Dispatcher.CheckAccess()) app.Dispatcher.BeginInvoke(Update);
        else Update();
    };
}

/// <summary>Binds generated text to the language without touching editable state.</summary>
internal static class Loc
{
    internal static void Set(DependencyObject target, DependencyProperty property, Func<string> value) =>
        BindingOperations.SetBinding(target, property, new Binding(nameof(LocalizedStrings.Language))
        { Source = LocalizedStrings.Instance, Mode = BindingMode.OneWay, Converter = new TextConverter(value) });
    internal static void Text(TextBlock target, Func<string> value) => Set(target, TextBlock.TextProperty, value);
    internal static void Content(ContentControl target, Func<string> value) => Set(target, ContentControl.ContentProperty, value);
    private sealed class TextConverter(Func<string> value) : IValueConverter
    {
        public object Convert(object input, Type targetType, object parameter, CultureInfo culture) => value();
        public object ConvertBack(object input, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
