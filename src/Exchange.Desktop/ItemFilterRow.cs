using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

// A single shared layout row keeps the detached value rail aligned even when a
// modifier wraps. The eight-pixel gap belongs to neither of the two panels.
internal sealed class ItemFilterRow
{
    public string Kind { get; }
    public string Id { get; }
    public string Group { get; }
    public decimal? Original { get; }
    public CheckBox Toggle { get; }
    public TextBox Minimum { get; } = new();
    public TextBox Maximum { get; } = new();
    public ComboBox Choice { get; } = new();
    public Grid View { get; } = new();
    public IReadOnlyList<StatMatch> Matches { get; }
    public StatMatch? SelectedMatch => Choice.SelectedItem as StatMatch ?? (Matches.Count == 1 ? Matches[0] : null);
    public bool Enabled => Toggle.IsChecked == true;
    public string Selected => Choice.SelectedValue as string ?? "";

    public ItemFilterRow(string kind, string id, string group, string label, decimal? value, bool enabled,
        Action changed, IReadOnlyList<StatMatch>? matches = null, IReadOnlyList<TradeOption>? options = null, string? selected = null)
    {
        Kind = kind; Id = id; Group = group; Original = value; Matches = matches ?? [];
        View.ColumnDefinitions.Add(new()); View.ColumnDefinitions.Add(new() { Width = new(8) }); View.ColumnDefinitions.Add(new() { Width = new(144) });
        var left = new StackPanel { Margin = new(16, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center };
        Toggle = new() { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12 }, IsChecked = enabled, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Toggle, label); left.Children.Add(Toggle); View.Children.Add(left);
        var right = new Grid { Margin = new(6, 3, 6, 3), VerticalAlignment = VerticalAlignment.Center };
        right.ColumnDefinitions.Add(new()); right.ColumnDefinitions.Add(new() { Width = new(6) }); right.ColumnDefinitions.Add(new());
        Grid.SetColumn(right, 2); View.Children.Add(right);
        if (options is not null)
        {
            Choice.ItemsSource = options; Choice.DisplayMemberPath = "Text"; Choice.SelectedValuePath = "Id";
            Choice.SelectedValue = selected; Choice.IsTextSearchEnabled = true; Choice.Margin = new(0); Choice.MinHeight = 28;
            Grid.SetColumnSpan(Choice, 3); right.Children.Add(Choice);
            AutomationProperties.SetName(Choice, label + " — значение");
        }
        else if (Matches.Count == 0 && kind == "stat")
        {
            Toggle.IsEnabled = false;
            left.Children.Add(new TextBlock { Text = "Нет соответствия в трейде", FontSize = 10, Foreground = Brush("Warning"), Margin = new(24, 2, 0, 0) });
        }
        else
        {
            foreach (var box in new[] { Minimum, Maximum })
            {
                box.Margin = new(0); box.Padding = new(5, 3, 5, 3); box.MinHeight = 28; box.FontSize = 11;
                box.VerticalContentAlignment = VerticalAlignment.Center;
                box.TextChanged += (_, _) => changed();
            }
            AutomationProperties.SetName(Minimum, label + " — минимум"); AutomationProperties.SetName(Maximum, label + " — максимум");
            Grid.SetColumn(Maximum, 2); right.Children.Add(Minimum); right.Children.Add(Maximum);
            SetRange(value, value);
            if (Matches.Count > 1)
            {
                Choice.ItemsSource = Matches; Choice.DisplayMemberPath = "Text"; Choice.Margin = new(24, 4, 0, 0); Choice.MinHeight = 28;
                Choice.ToolTip = "Выбери вариант мода трейда"; AutomationProperties.SetName(Choice, label + " — вариант мода");
                left.Children.Add(Choice);
            }
        }
        void UpdateEnabled()
        {
            right.IsEnabled = Enabled;
            if (options is null && (kind != "stat" || SelectedMatch is { Value: not null })) right.Visibility = Visibility.Visible;
            else if (options is null) right.Visibility = Visibility.Hidden;
            left.Opacity = Enabled ? 1 : .65;
        }
        Choice.SelectionChanged += (_, _) =>
        {
            if (Matches.Count > 1 && SelectedMatch is { } match) SetRange(match.Value, match.Value);
            UpdateEnabled(); changed();
        };
        Toggle.Checked += (_, _) => { UpdateEnabled(); changed(); };
        Toggle.Unchecked += (_, _) => { UpdateEnabled(); changed(); };
        UpdateEnabled();
        if (Matches.Count == 1 && Matches[0].Hint is { } hint) Toggle.ToolTip = hint;
    }

    public void SetRange(decimal? min, decimal? max)
    { Minimum.Text = Format(min); Maximum.Text = Format(max); }
    public TradeRange Range() => new(Parse(Minimum.Text), Parse(Maximum.Text));
    private static decimal? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException("Проверь числовые значения включённых фильтров.");
        return value;
    }
    private static string Format(decimal? value) => value?.ToString("0.########", CultureInfo.InvariantCulture) ?? "";
    private static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);
}
