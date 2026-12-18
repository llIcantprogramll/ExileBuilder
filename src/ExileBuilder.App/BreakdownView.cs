using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// A panel beside the stats sidebar showing how PoB calculates one stat: the
/// calculation lines and the modifier tables with their sources.
/// </summary>
public sealed class BreakdownView : Border
{
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _value = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Accent), Margin = new Thickness(0, 2, 0, 0) };
    private readonly StackPanel _sections = new() { Spacing = 14, Margin = new Thickness(16, 4, 16, 20) };

    /// <summary>Raised when the user closes the panel.</summary>
    public event Action? Closed;

    /// <summary>The stat currently shown (Stat id, actor), so it can be refreshed after the build changes.</summary>
    public (string Stat, string? Actor)? Current { get; private set; }

    public BreakdownView()
    {
        Background = Palette.Brush(Color.FromArgb(250, 18, 22, 28));
        BorderBrush = Palette.Brush(Palette.PanelBorder);
        BorderThickness = new Thickness(1, 0, 0, 0);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 24, Color = Color.FromArgb(140, 0, 0, 0), OffsetX = -6 });
        IsVisible = false;

        var close = new Button
        {
            Content = "Close",
            FontSize = 12,
            Padding = new Thickness(10, 3),
            VerticalAlignment = VerticalAlignment.Top,
        };
        close.Click += (_, _) => Hide();

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 14, 16, 10) };
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = "HOW POB CALCULATES", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(0, 0, 0, 3) });
        titles.Children.Add(_title);
        titles.Children.Add(_value);
        header.Children.Add(titles);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);

        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(new ScrollViewer { Content = _sections, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Child = dock;
    }

    public void Hide()
    {
        IsVisible = false;
        Current = null;
        Closed?.Invoke();
    }

    /// <summary>Shows a breakdown that isn't a sidebar stat (not refreshed after changes).</summary>
    public void ShowOther(string title, string? value, StatBreakdown breakdown)
    {
        Show(new StatRow("", title, default, null, value), breakdown);
        Current = null;
    }

    public void Show(StatRow stat, StatBreakdown breakdown)
    {
        Current = (stat.Stat, stat.Actor);
        _title.Text = (stat.IsMinion ? "Minion: " : "") + (breakdown.Label ?? stat.Label ?? stat.Stat);
        _value.Text = stat.Display;
        _sections.Children.Clear();

        if (breakdown.Sections.Count == 0)
        {
            _sections.Children.Add(Quiet("PoB has no breakdown for this stat."));
        }
        foreach (var section in breakdown.Sections)
        {
            _sections.Children.Add(section.Type == "text" ? TextSection(section) : TableSection(section));
        }
        IsVisible = true;
    }

    private static TextBlock Quiet(string text) =>
        new() { Text = text, Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 12, TextWrapping = TextWrapping.Wrap };

    private static Control TextSection(BreakdownSection section)
    {
        var lines = new StackPanel { Spacing = 2 };
        foreach (var line in section.Lines ?? [])
        {
            var isResult = line.TrimStart().StartsWith('=');
            lines.Children.Add(new TextBlock
            {
                Text = line,
                FontSize = 13.5,
                FontWeight = isResult ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = Palette.Brush(isResult ? Palette.Accent : Palette.Text),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        return new Border
        {
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10),
            Child = lines,
        };
    }

    private static Control TableSection(BreakdownSection section)
    {
        var columns = section.Columns ?? [];
        var rows = section.Rows ?? [];
        var panel = new StackPanel { Spacing = 6 };
        if (section.Label is { Length: > 0 } label)
        {
            panel.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) });
        }

        // Value-like columns size to their content; text columns share what's left and wrap.
        var definitions = new ColumnDefinitions();
        for (var c = 0; c < columns.Count; c++)
        {
            var wide = columns[c].Label is "Stat" or "Notes" or "Source Name" or "Name" or "Skill types";
            definitions.Add(new ColumnDefinition(wide ? new GridLength(1, GridUnitType.Star) : GridLength.Auto) { MinWidth = wide ? 70 : 0 });
        }
        var grid = new Grid { ColumnDefinitions = definitions };
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < columns.Count; c++)
        {
            var header = new TextBlock
            {
                Text = columns[c].Label,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(Palette.TextQuiet),
                Margin = new Thickness(c == 0 ? 8 : 0, 4, 12, 6),
            };
            Grid.SetColumn(header, c);
            grid.Children.Add(header);
        }
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (r % 2 == 0)
            {
                var stripe = new Border { Background = Palette.Brush(Color.FromArgb(255, 24, 29, 36)), CornerRadius = new CornerRadius(3) };
                Grid.SetRow(stripe, r + 1);
                Grid.SetColumnSpan(stripe, Math.Max(1, columns.Count));
                grid.Children.Add(stripe);
            }
            for (var c = 0; c < columns.Count && c < rows[r].Count; c++)
            {
                var cell = new TextBlock
                {
                    Text = rows[r][c],
                    FontSize = 12.5,
                    Foreground = Palette.Brush(c == 0 ? Palette.Text : Color.Parse("#B9C0CA")),
                    TextWrapping = TextWrapping.Wrap,
                    HorizontalAlignment = columns[c].Right == true ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Margin = new Thickness(c == 0 ? 8 : 0, 4, 12, 4),
                };
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        panel.Children.Add(grid);
        if (section.Footer is { Length: > 0 } footer)
        {
            panel.Children.Add(Quiet(footer));
        }
        return panel;
    }
}
