using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Exchange.Core.Localization;
using Exchange.Desktop.Localization;
using Exchange.Infrastructure.Items;

namespace Exchange.Desktop;

// Both columns share a row, so wrapped mod text cannot desynchronise the rail.
internal sealed class ItemFilterRow
{
    public string Kind { get; }
    public string Id { get; }
    public string Group { get; private set; }
    public decimal? Original { get; }
    public CheckBox Toggle { get; }
    public TextBox Minimum { get; } = new();
    public TextBox Maximum { get; } = new();
    public Grid View { get; } = new();
    public IReadOnlyList<StatMatch> Matches { get; private set; }
    public bool IsFractured => Group == "fractured";
    public StatMatch? SelectedMatch => Matches.FirstOrDefault();
    public bool Enabled => Toggle.IsChecked == true;
    public string Selected { get; }

    public ItemFilterRow(string kind, string id, string group, string label, decimal? value, bool enabled,
        Action changed, IReadOnlyList<StatMatch>? matches = null, string? selected = null, IReadOnlyList<StatMatch>? ordinaryMatches = null,
        Func<string>? localizedLabel = null)
    {
        Kind = kind; Id = id; Group = group; Original = value; Matches = matches ?? []; Selected = selected ?? "";
        View.ColumnDefinitions.Add(new()); View.ColumnDefinitions.Add(new() { Width = new(8) }); View.ColumnDefinitions.Add(new() { Width = new(112) });
        var left = new Grid { MinHeight = 22, Margin = new(12, 1, 12, 1), VerticalAlignment = VerticalAlignment.Center };
        Toggle = new() { Content = label, IsChecked = enabled, Style = (Style)Application.Current.FindResource(kind == "flag" ? "FlagToggle" : "ItemTextToggle") };
        var displayLabel = localizedLabel ?? (() => label);
        Loc.Content(Toggle, displayLabel);
        void UpdateColour()
        {
            var colour = Group == "fractured" || kind == "flag" && id == "sanctified" ? "Fractured"
                : kind == "flag" && id == "corrupted" && selected == "true" ? "Corrupted"
                : kind == "stat" && Group != "pseudo" ? "ItemMod" : "TextSecondary";
            Toggle.Foreground = (Brush)Application.Current.FindResource(colour);
        }
        UpdateColour();
        Loc.Set(Toggle, AutomationProperties.NameProperty, displayLabel); left.Children.Add(Toggle); View.Children.Add(left);
        var right = new Grid { Margin = new(4, 1, 4, 1), VerticalAlignment = VerticalAlignment.Center };
        right.ColumnDefinitions.Add(new()); right.ColumnDefinitions.Add(new() { Width = new(4) }); right.ColumnDefinitions.Add(new());
        Grid.SetColumn(right, 2); View.Children.Add(right);
        if (Matches.Count == 0 && kind == "stat")
        { Toggle.IsEnabled = false; SetToolTip(() => L10n.Get("Price.ModNotFound")); }
        var numeric = kind == "property" || kind == "stat" && Matches.Any(m => m.Value is not null);
        if (numeric)
        {
            foreach (var box in new[] { Minimum, Maximum })
            {
                box.Margin = new(0); box.Padding = new(4, 1, 4, 1); box.MinHeight = 20; box.Height = 20; box.FontSize = 11;
                box.VerticalContentAlignment = VerticalAlignment.Center;
                box.TextChanged += (_, _) => changed();
            }
            Loc.Set(Minimum, AutomationProperties.NameProperty, () => L10n.Get("Price.MinimumLabel", displayLabel()));
            Loc.Set(Maximum, AutomationProperties.NameProperty, () => L10n.Get("Price.MaximumLabel", displayLabel()));
            Grid.SetColumn(Maximum, 2); right.Children.Add(Minimum); right.Children.Add(Maximum);
            SetRange(value, null);
        }
        void UpdateEnabled() { right.IsEnabled = Enabled; right.Opacity = Enabled ? 1 : .45; }
        Toggle.Checked += (_, _) => { UpdateEnabled(); changed(); };
        Toggle.Unchecked += (_, _) =>
        {
            if (IsFractured)
            {
                Group = "explicit";
                Matches = ordinaryMatches ?? [];
                Toggle.IsEnabled = Matches.Count > 0;
                SetToolTip(() => L10n.Get(Matches.Count == 0 ? "Price.OrdinaryNotFound" : "Price.OrdinaryMod"));
                UpdateColour();
            }
            UpdateEnabled(); changed();
        };
        UpdateEnabled();
        if (Matches.Count == 1 && Matches[0].Hint is not null) SetToolTip(() => Matches[0].Hint ?? "");
    }

    public void SetToolTip(Func<string> text) => Loc.Set(Toggle, FrameworkElement.ToolTipProperty, text);

    public TradeStatFilter StatFilter()
    {
        var first = SelectedMatch ?? throw LocalizedError.Create(text => new InvalidDataException(text), "Price.ModNotFoundError");
        TradeStatFilter Filter(StatMatch match) => new(match.Id, match.Value is null ? new() : Range(), match.Option);
        // Some catalogue entries are aliases with identical visible text. Match
        // any equivalent encoding; all other selected mods remain required.
        return Filter(first) with { Alternatives = Matches.Count > 1 ? Matches.Skip(1).Select(Filter).ToArray() : null };
    }
    public void SetRange(decimal? min, decimal? max) { Minimum.Text = Format(min); Maximum.Text = Format(max); }
    public TradeRange Range() => new(Parse(Minimum.Text), Parse(Maximum.Text));
    private static decimal? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            throw LocalizedError.Create(text => new InvalidDataException(text), "Price.CheckNumbers");
        return value;
    }
    private static string Format(decimal? value) => value?.ToString("0.########", CultureInfo.InvariantCulture) ?? "";
}
