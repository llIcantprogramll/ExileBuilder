using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Calcs page needs from the window.</summary>
public interface ICalcsHost
{
    Task<CalcsPage?> GetCalcsAsync(int? group, string? mode, bool minion);
    Task ShowCalcsBreakdownAsync(CalcsSection section, CalcsSub sub, CalcsRow row, CalcsCell cell, bool minion);
}

/// <summary>
/// PoB's Calcs tab: every calculation section for a chosen skill and calculation mode, as
/// cards. Values with a breakdown are underlined; clicking one shows how PoB gets it.
/// </summary>
public sealed class CalcsView : DockPanel
{
    private readonly ComboBox _group = new() { Width = 320 };
    private readonly ComboBox _mode = new() { Width = 170 };
    private readonly ToggleButton _minion = new() { Content = "Minion", IsVisible = false };
    private readonly TextBox _search = new() { PlaceholderText = "Find a stat", Width = 220 };
    private readonly WrapPanel _cards = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _status = new() { FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(4, 0, 0, 8) };
    private ICalcsHost? _host;
    private CalcsPage? _page;
    private bool _updating;
    private bool _stale = true;

    public CalcsView()
    {
        Background = Palette.Brush(Palette.Background);
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 12, 16, 8) };
        void Add(string? label, Control control)
        {
            var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 16, 6) };
            if (label is not null) pair.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center });
            pair.Children.Add(control);
            bar.Children.Add(pair);
        }
        Add("Skill", _group);
        Add("Mode", _mode);
        Add(null, _minion);
        Add(null, _search);
        ToolTip.SetTip(_mode, "Unbuffed: no auras or buffs. Buffed: auras and buffs. In Combat: also charges and combat buffs. Effective DPS: also curses and the enemy (the sidebar always uses this).");
        ToolTip.SetTip(_minion, "Show the minion's calculations");
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        var content = new StackPanel { Margin = new Thickness(16, 0, 16, 24) };
        content.Children.Add(_status);
        content.Children.Add(_cards);
        Children.Add(new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        _group.SelectionChanged += async (_, _) => { if (!_updating) await LoadAsync(_group.SelectedIndex + 1, null); };
        _mode.SelectionChanged += async (_, _) => { if (!_updating && _mode.SelectedItem is ComboBoxItem { Tag: string m }) await LoadAsync(null, m); };
        _minion.IsCheckedChanged += async (_, _) => { if (!_updating) await LoadAsync(null, null); };
        _search.TextChanged += (_, _) => ShowCards();
    }

    /// <summary>The page is shown, or the build changed while it was.</summary>
    public async Task ShowAsync(ICalcsHost host)
    {
        _host = host;
        if (_stale) await LoadAsync(null, null);
    }

    /// <summary>The build changed: reload when next shown.</summary>
    public void BuildChanged() => _stale = true;

    private async Task LoadAsync(int? group, string? mode)
    {
        if (_host is null) return;
        var page = await _host.GetCalcsAsync(group, mode, _minion.IsChecked == true);
        if (page is null) return;
        _stale = false;
        _page = page;
        _updating = true;
        _group.Items.Clear();
        foreach (var g in page.Groups) _group.Items.Add(new ComboBoxItem { Content = g.Label + (g.Enabled ? "" : " (disabled)"), Tag = g.Index });
        _group.SelectedIndex = Math.Max(0, (page.Group ?? 1) - 1);
        _mode.Items.Clear();
        foreach (var m in page.Modes) _mode.Items.Add(new ComboBoxItem { Content = m.Label, Tag = m.Id });
        _mode.SelectedItem = _mode.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == page.Mode);
        _minion.IsVisible = page.HasMinion;
        if (!page.HasMinion) _minion.IsChecked = false;
        _updating = false;
        ShowCards();
    }

    private void ShowCards()
    {
        _cards.Children.Clear();
        if (_page is null) return;
        var search = _search.Text?.Trim() ?? "";
        var shown = 0;
        foreach (var section in _page.Sections)
        {
            foreach (var sub in section.Subs)
            {
                var rows = search.Length == 0 ? sub.Rows
                    : sub.Rows.Where(r => r.Label.Contains(search, StringComparison.OrdinalIgnoreCase) || sub.Label.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
                if (rows.Count == 0) continue;
                _cards.Children.Add(Card(section, sub, rows));
                shown++;
            }
        }
        _status.Text = (_page.Skill is { } skill ? $"{skill}" : "") + (shown == 0 ? (search.Length > 0 ? " · nothing matches" : "") : "") +
            "   ·   Click an underlined value to see how PoB calculates it.";
    }

    private Control Card(CalcsSection section, CalcsSub sub, IReadOnlyList<CalcsRow> rows)
    {
        var colour = section.Colour is { } c ? Color.Parse(c) : Palette.TextQuiet;
        var columns = Math.Max(1, rows.Max(r => r.Cells.Count));
        var width = columns > 2 ? 560 : 380;
        var panel = new StackPanel { Spacing = 1 };
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6) };
        title.Children.Add(new TextBlock { Text = sub.Label, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(colour), TextWrapping = TextWrapping.Wrap });
        if (sub.Extra is { Length: > 0 } extra)
        {
            var e = new TextBlock { Text = extra, FontSize = 12.5, Foreground = Palette.Brush(Palette.Text), Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(e, 1);
            title.Children.Add(e);
        }
        panel.Children.Add(title);
        var cols = "130" + string.Concat(Enumerable.Repeat(",*", columns));
        foreach (var row in rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), ColumnSpacing = 6 };
            grid.Children.Add(new TextBlock { Text = row.Label, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var cell = row.Cells[i];
                var text = new TextBlock
                {
                    Text = cell.Text,
                    FontSize = 12,
                    Foreground = Palette.Brush(Palette.Text),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                if (cell.Breakdown == true)
                {
                    text.TextDecorations = TextDecorations.Underline;
                    text.Cursor = new Cursor(StandardCursorType.Hand);
                    ToolTip.SetTip(text, "How PoB calculates this");
                    text.PointerPressed += async (_, _) =>
                    {
                        if (_host is not null) await _host.ShowCalcsBreakdownAsync(section, sub, row, cell, _minion.IsChecked == true);
                    };
                }
                Grid.SetColumn(text, i + 1);
                grid.Children.Add(text);
            }
            panel.Children.Add(grid);
        }
        return new Border
        {
            Width = width,
            Margin = new Thickness(0, 0, 10, 10),
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(8),
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Color.FromArgb(90, colour.R, colour.G, colour.B)),
            BorderThickness = new Thickness(1),
            Child = panel,
        };
    }

    internal int CardCount => _cards.Children.Count;
}
