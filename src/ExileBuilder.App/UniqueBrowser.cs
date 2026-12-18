using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Browses PoB's unique item database: search by name or mod text, filter by slot, and sort by
/// name or by what each unique would do to a stat for this build (PoB's own ranking).
/// Picking a unique raises <see cref="Picked"/> so it can be compared and equipped.
/// </summary>
public sealed class UniqueBrowser : StackPanel
{
    private static readonly (string Label, Func<UniqueItem, bool> Match)[] SlotFilters =
    [
        ("All slots", _ => true),
        ("Main hand", u => u.Slot == "Weapon 1"),
        ("Off hand", u => u.Slot == "Weapon 2"),
        ("Helmet", u => u.Slot == "Helmet"),
        ("Body armour", u => u.Slot == "Body Armour"),
        ("Gloves", u => u.Slot == "Gloves"),
        ("Boots", u => u.Slot == "Boots"),
        ("Amulet", u => u.Slot == "Amulet"),
        ("Ring", u => u.Slot is "Ring 1" or "Ring 2"),
        ("Belt", u => u.Slot == "Belt"),
        ("Flask or tincture", u => u.Slot is { } s && s.StartsWith("Flask", StringComparison.Ordinal)),
        ("Jewel", u => u.Slot == "Jewel"),
        ("Other", u => u.Slot is null or "Graft 1" or "Graft 2"),
    ];

    // Ranking every unique at once takes a while; PoB's item database is used a slot at a time too.
    private const int MaxRanked = 400;

    private readonly TextBox _search = new() { PlaceholderText = "Search names and mods, for example \"life\" or \"Kaom\"", MinWidth = 0 };
    private readonly ComboBox _slot = new() { Width = 160 };
    private readonly ComboBox _sort = new() { Width = 210 };
    private readonly CheckBox _obtainable = new() { Content = "Obtainable only", IsChecked = true };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _list = new() { MaxHeight = 330, Background = Brushes.Transparent };
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private UniqueDatabase? _db;
    private IItemEditor? _editor;
    private Dictionary<string, UniqueRank> _ranks = [];
    private string? _rankedKey;
    private int _refreshVersion;

    /// <summary>Raised when the user picks a unique to compare.</summary>
    public event Action<UniqueItem>? Picked;

    public UniqueBrowser()
    {
        Spacing = 8;
        foreach (var (label, _) in SlotFilters) _slot.Items.Add(new ComboBoxItem { Content = label });
        _slot.SelectedIndex = 0;
        _sort.Items.Add(new ComboBoxItem { Content = "Sort by name", Tag = "" });
        _sort.SelectedIndex = 0;
        ToolTip.SetTip(_sort, "Sort by what each unique would change for this build, as PoB's item database does");
        ToolTip.SetTip(_obtainable, "Hide uniques that can no longer be obtained");

        var filters = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        filters.Children.Add(_search);
        Grid.SetColumn(_slot, 1);
        filters.Children.Add(_slot);
        Grid.SetColumn(_sort, 2);
        filters.Children.Add(_sort);
        Grid.SetColumn(_obtainable, 3);
        filters.Children.Add(_obtainable);
        Children.Add(filters);
        Children.Add(_status);
        Children.Add(_list);

        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) => row is null ? new Panel() : RowControl(row));
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is Row row) Picked?.Invoke(row.Item);
        };
        _search.TextChanged += (_, _) => QueueRefresh();
        _slot.SelectionChanged += (_, _) => QueueRefresh();
        _sort.SelectionChanged += (_, _) => QueueRefresh();
        _obtainable.IsCheckedChanged += (_, _) => QueueRefresh();
        _refreshTimer.Tick += async (_, _) =>
        {
            _refreshTimer.Stop();
            await RefreshAsync();
        };
    }

    /// <summary>Sets the filters and waits for the list (for the snapshot tool).</summary>
    internal async Task SetFiltersAsync(string slot, string? stat, string search)
    {
        _slot.SelectedIndex = Array.FindIndex(SlotFilters, f => f.Label.Equals(slot, StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : 0;
        _sort.SelectedItem = _sort.Items.OfType<ComboBoxItem>().FirstOrDefault(c => (c.Tag as string) == (stat ?? "")) ?? _sort.Items[0];
        _search.Text = search;
        await Task.CompletedTask;
    }

    /// <summary>True while a refresh is waiting or running (for the snapshot tool).</summary>
    internal bool IsBusy => _refreshTimer.IsEnabled || _refreshing;

    /// <summary>The list as shown: name and stat change (for the snapshot tool).</summary>
    internal IReadOnlyList<string> ShownRows =>
        (_list.ItemsSource as IEnumerable<Row>)?.Select(r => r.Item.Name + (r.Rank is { } k ? $" ({k.Change:+0.#;-0.#;0})" : "")).ToList() ?? [];

    internal string StatusText => _status.Text ?? "";

    internal void PickRow(int index)
    {
        if (_list.ItemsSource is IEnumerable<Row> rows && rows.ElementAtOrDefault(index) is { } row) _list.SelectedItem = row;
    }

    private sealed record Row(UniqueItem Item, UniqueRank? Rank, string? StatLabel);

    /// <summary>Loads the database the first time the browser is shown.</summary>
    public async Task OpenAsync(IItemEditor editor)
    {
        _editor = editor;
        if (_db is not null)
        {
            await RefreshAsync();
            return;
        }
        _status.Text = "Loading PoB's unique database...";
        _db = await editor.GetUniqueDatabaseAsync();
        if (_db is null)
        {
            _status.Text = "Couldn't load the unique database.";
            return;
        }
        foreach (var stat in _db.SortStats)
        {
            _sort.Items.Add(new ComboBoxItem { Content = "Sort by " + stat.Label, Tag = stat.Stat });
        }
        await RefreshAsync();
    }

    /// <summary>The build changed: rankings are out of date.</summary>
    public void BuildChanged()
    {
        _rankedKey = null;
        if (IsVisible && SelectedStat is not null) QueueRefresh();
    }

    private string? SelectedStat => (_sort.SelectedItem as ComboBoxItem)?.Tag is string { Length: > 0 } stat ? stat : null;

    private void QueueRefresh()
    {
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    private List<UniqueItem> Filtered()
    {
        if (_db is null) return [];
        var slotMatch = SlotFilters[Math.Max(0, _slot.SelectedIndex)].Match;
        var obtainableOnly = _obtainable.IsChecked == true;
        var terms = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return _db.Items.Where(u => slotMatch(u) && (!obtainableOnly || u.Obtainable) && terms.All(t => Matches(u, t))).ToList();
    }

    private static bool Matches(UniqueItem item, string term) =>
        item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
        || item.Implicits.Any(l => l.Contains(term, StringComparison.OrdinalIgnoreCase))
        || item.Explicits.Any(l => l.Contains(term, StringComparison.OrdinalIgnoreCase));

    private bool _refreshing;

    private async Task RefreshAsync()
    {
        _refreshing = true;
        try { await RefreshCoreAsync(); }
        finally { _refreshing = false; }
    }

    private async Task RefreshCoreAsync()
    {
        if (_db is null || _editor is null) return;
        var version = ++_refreshVersion;
        var items = Filtered();
        var stat = SelectedStat;
        var statLabel = _db.SortStats.FirstOrDefault(s => s.Stat == stat)?.Label;
        if (stat is not null && items.Count > MaxRanked)
        {
            _status.Text = $"{items.Count} uniques match. Choose a slot or search to narrow them to {MaxRanked} or fewer, then they're sorted by {statLabel}.";
            stat = null;
        }
        else if (stat is not null)
        {
            var key = stat + "|" + string.Join("|", items.Select(i => i.Name));
            if (key != _rankedKey)
            {
                _status.Text = $"Working out {statLabel} for {items.Count} uniques...";
                var ranking = await _editor.RankUniquesAsync(items.Select(i => i.Name), stat);
                if (version != _refreshVersion) return; // filters changed meanwhile
                _ranks = ranking?.Results.ToDictionary(r => r.Name) ?? [];
                _rankedKey = key;
            }
            items = items.OrderByDescending(i => _ranks.TryGetValue(i.Name, out var r) ? r.Change : double.MinValue).ToList();
            _status.Text = $"{items.Count} uniques, best {statLabel} change first. Click one to compare it slot by slot.";
        }
        else if (SelectedStat is null)
        {
            _status.Text = $"{items.Count} uniques. Click one to compare it slot by slot.";
        }
        if (version != _refreshVersion) return;
        _list.ItemsSource = items.Select(i => new Row(i, stat is not null && _ranks.TryGetValue(i.Name, out var r) ? r : null, statLabel)).ToList();
    }

    private static Control RowControl(Row row)
    {
        var item = row.Item;
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock
        {
            Text = item.Title ?? item.Name,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(ItemsView.RarityColor("UNIQUE")),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var details = new List<string>();
        if (item.Base is { } baseName) details.Add(baseName);
        if (item.Level is > 1) details.Add($"Level {item.Level}");
        if (item.Variants is > 1) details.Add($"{item.Variants} versions (newest shown)");
        if (!item.Obtainable) details.Add("no longer obtainable");
        text.Children.Add(new TextBlock { Text = string.Join(" · ", details), FontSize = 11.5, Foreground = Palette.Brush(Palette.TextQuiet), TextTrimming = TextTrimming.CharacterEllipsis });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(2, 1) };
        var icon = ItemIcon.Create(item.Type, item.Base, ItemsView.RarityColor("UNIQUE"), 28);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (row.Rank is { } rank)
        {
            var change = new TextBlock
            {
                Text = (rank.Change > 0 ? "+" : "") + FormatNumber(rank.Change) + " " + row.StatLabel,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Palette.Brush(rank.Change > 0 ? Color.Parse("#7FD18B") : rank.Change < 0 ? Color.Parse("#E5736B") : Palette.TextQuiet),
                Margin = new Thickness(10, 0, 4, 0),
            };
            Grid.SetColumn(change, 2);
            grid.Children.Add(change);
        }
        ToolTip.SetTip(grid, string.Join("\n", item.Implicits.Concat(item.Explicits)));
        return grid;
    }

    private static string FormatNumber(double value) =>
        Math.Abs(value) >= 100 ? value.ToString("N0") : Math.Abs(value) >= 10 ? value.ToString("N1") : value.ToString("0.##");
}
