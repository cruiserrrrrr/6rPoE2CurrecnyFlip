using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Exchange.Infrastructure;

namespace Exchange.Desktop;

public sealed class CurrencyBadge : Grid
{
    private static readonly List<WeakReference<CurrencyBadge>> Instances = [];
    private static bool displayNames;
    public static bool DisplayNames
    {
        get => displayNames;
        set
        {
            if (displayNames == value) return;
            displayNames = value;
            Instances.RemoveAll(reference => !reference.TryGetTarget(out _));
            foreach (var reference in Instances)
                if (reference.TryGetTarget(out var badge)) badge.Render();
            DisplayNamesChanged?.Invoke(null, EventArgs.Empty);
        }
    }
    public static event EventHandler? DisplayNamesChanged;
    public static readonly DependencyProperty CurrencyNameProperty = DependencyProperty.Register(nameof(CurrencyName), typeof(string),
        typeof(CurrencyBadge), new PropertyMetadata("", (d, _) => ((CurrencyBadge)d).Render()));
    public string CurrencyName { get => (string)GetValue(CurrencyNameProperty); set => SetValue(CurrencyNameProperty, value); }
    public static readonly DependencyProperty ShowNameProperty = DependencyProperty.Register(nameof(ShowName), typeof(bool),
        typeof(CurrencyBadge), new PropertyMetadata(true, (d, _) => ((CurrencyBadge)d).Render()));
    public bool ShowName { get => (bool)GetValue(ShowNameProperty); set => SetValue(ShowNameProperty, value); }
    private static readonly Dictionary<string, BitmapImage> Images = new();
    internal static ImageSource? Icon(string name)
    {
        var asset = CurrencyAssets.Find(name) ?? CurrencyAssets.Find(CurrencyCatalog.FromRecognizedName(name).Name);
        if (asset is null) return null;
        if (Images.TryGetValue(asset.Icon, out var cached)) return cached;
        var image = new BitmapImage(new Uri($"pack://application:,,,/6rFlip;component/Assets/Currency/{asset.Icon}"));
        image.Freeze(); Images[asset.Icon] = image;
        return image;
    }
    public CurrencyBadge()
    {
        Instances.Add(new(this));
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        VerticalAlignment = VerticalAlignment.Center;
    }
    private void Render()
    {
        Children.Clear();
        var name = CurrencyAssets.Find(CurrencyName)?.Name ?? CurrencyName;
        var showName = ShowName || DisplayNames;
        var grid = new Grid { Width = 24, Height = 24, Margin = new Thickness(0, 0, showName ? 6 : 0, 0) };
        var icon = Icon(CurrencyName);
        if (icon is null) grid.Children.Add(new TextBlock { Text = "◇", Foreground = (Brush)FindResource("TextMuted"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        else grid.Children.Add(new Image { Source = icon, Stretch = Stretch.Uniform });
        var orb = name.Contains(" Orb", StringComparison.Ordinal);
        var tier = orb && name.StartsWith("Greater ", StringComparison.Ordinal) ? "II" : orb && name.StartsWith("Perfect ", StringComparison.Ordinal) ? "III" : "";
        if (tier.Length > 0) grid.Children.Add(new TextBlock { Text = tier, FontSize = 9, Background = (Brush)FindResource("Panel"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });
        Children.Add(grid);
        var label = new TextBlock { Text = name, Visibility = showName || icon is null ? Visibility.Visible : Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, MaxWidth = 210, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        SetColumn(label, 1); Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        ToolTip = name;
    }
}

public sealed class CurrencyTrail : WrapPanel
{
    public static readonly DependencyProperty NamesProperty = DependencyProperty.Register(nameof(Names), typeof(IEnumerable),
        typeof(CurrencyTrail), new PropertyMetadata(null, (d, _) => ((CurrencyTrail)d).Render()));
    public IEnumerable? Names { get => (IEnumerable?)GetValue(NamesProperty); set => SetValue(NamesProperty, value); }
    private void Render()
    {
        Children.Clear();
        if (Names is null) return;
        foreach (var name in Names.Cast<string>())
        {
            if (Children.Count > 0) Children.Add(new TextBlock { Text = "→", Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            Children.Add(new CurrencyBadge { CurrencyName = name, ShowName = false, Margin = new Thickness(0, 2, 0, 2) });
        }
    }
}

public sealed class CurrencyIconConverter : System.Windows.Data.IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is string name ? CurrencyBadge.Icon(name) : null;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
