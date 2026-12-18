using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Edits an equipped item the way PoB's item popups do: anoint, enchant, corrupt, add a
/// modifier (crafting bench, essence, any prefix or suffix, or a line of your own), remove a
/// modifier and set quality. Each change raises <see cref="Changed"/> with the new item text,
/// which the Items page compares with what's equipped; nothing changes until it's equipped.
/// </summary>
public sealed class ItemEditor : StackPanel
{
    private const int MaxRanked = 700;

    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly Button _undo = new() { Content = "Undo change", FontSize = 12 };
    private readonly Button _reset = new() { Content = "Start over", FontSize = 12 };
    private readonly StackPanel _kinds = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _panel = new() { Spacing = 8 };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly List<string> _history = [];
    private IItemEditor? _editor;
    private IReadOnlyList<PowerStat> _stats = [];
    private string? _slot;
    private string? _text;
    private ItemEditResult? _current;
    private string _kind = "anoint";
    private int _version;

    // The option list's state.
    private readonly TextBox _search = new() { PlaceholderText = "Search", Width = 260 };
    private readonly ComboBox _sort = new() { Width = 220 };
    private readonly ComboBox _source = new() { Width = 220 };
    private readonly ComboBox _skill = new() { Width = 220 };
    private readonly ListBox _list = new() { MaxHeight = 360, Background = Brushes.Transparent };
    private ItemEditOptions? _options;
    private Dictionary<string, double> _ranks = [];
    private readonly List<string> _corruptPicks = [];
    private bool _updating;

    /// <summary>Raised with the edited item's text after each change.</summary>
    public event Action<string>? Changed;

    /// <summary>Raised when the user closes the editor.</summary>
    public event Action? Closed;

    public ItemEditor()
    {
        Spacing = 10;
        var close = new Button { Content = "Close", FontSize = 12 };
        close.Click += (_, _) => Closed?.Invoke();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        top.Children.Add(_title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Children.Add(_undo);
        buttons.Children.Add(_reset);
        buttons.Children.Add(close);
        Grid.SetColumn(buttons, 1);
        top.Children.Add(buttons);
        Children.Add(top);
        Children.Add(new TextBlock
        {
            Text = "Change the item, then use Equip here below to put the edited version on (Undo works as usual).",
            FontSize = 12.5,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
        });
        Children.Add(_kinds);
        Children.Add(_panel);
        Children.Add(_status);

        ToolTip.SetTip(_undo, "Undo the last change to this item");
        ToolTip.SetTip(_reset, "Go back to the item as it's equipped");
        _undo.Click += async (_, _) =>
        {
            if (_history.Count == 0) return;
            var previous = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            await ApplyAsync(previous, [], record: false);
        };
        _reset.Click += async (_, _) =>
        {
            if (_history.Count == 0) return;
            var first = _history[0];
            _history.Clear();
            await ApplyAsync(first, [], record: false);
        };

        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) => row is null ? new Panel() : RowControl(row));
        _list.SelectionChanged += async (_, _) =>
        {
            if (_updating || _list.SelectedItem is not Row row) return;
            await PickAsync(row.Option);
        };
        _search.TextChanged += (_, _) => ShowOptions();
        _sort.SelectionChanged += async (_, _) => { if (!_updating) await RankAsync(); };
        _source.SelectionChanged += async (_, _) => { if (!_updating) await LoadOptionsAsync(); };
        _skill.SelectionChanged += async (_, _) => { if (!_updating) await LoadOptionsAsync(); };
    }

    /// <summary>Opens an equipped item for editing.</summary>
    public async Task OpenAsync(IItemEditor editor, string slot, string text, IReadOnlyList<PowerStat> stats)
    {
        _editor = editor;
        _slot = slot;
        _stats = stats;
        _history.Clear();
        _updating = true;
        _sort.Items.Clear();
        _sort.Items.Add(new ComboBoxItem { Content = "Sort by name", Tag = "" });
        foreach (var stat in stats) _sort.Items.Add(new ComboBoxItem { Content = "Sort by " + stat.Label, Tag = stat.Stat });
        _sort.SelectedIndex = 0;
        _updating = false;
        await ApplyAsync(text, [], record: false);
        var first = _current is { Anointable: true } ? "anoint" : _current is { Enchantable: true } ? "enchant" : "addMod";
        await ShowKindAsync(first);
    }

    private async Task ApplyAsync(string text, IReadOnlyList<ItemEdit> ops, bool record = true)
    {
        if (_editor is null) return;
        var result = await _editor.EditItemAsync(text, ops);
        if (result is null) return;
        if (record && _text is not null) _history.Add(_text);
        _text = result.Raw;
        _current = result;
        _title.Text = $"Editing {result.Item.Name ?? "item"}" + (_slot is null ? "" : $"  ({_slot})");
        _undo.IsEnabled = _history.Count > 0;
        _reset.IsEnabled = _history.Count > 0;
        ShowKinds();
        Changed?.Invoke(result.Raw);
    }

    private void ShowKinds()
    {
        _kinds.Children.Clear();
        void Add(string kind, string label, bool shown)
        {
            if (!shown) return;
            var button = new Button { Content = label, FontSize = 12, Classes = { } };
            button.Classes.Set("accent", _kind == kind);
            button.Click += async (_, _) => await ShowKindAsync(kind);
            _kinds.Children.Add(button);
        }
        var c = _current!;
        Add("anoint", "Anoint", c.Anointable);
        Add("enchant", "Enchant", c.Enchantable);
        Add("addMod", "Add a modifier", c.Rarity != "UNIQUE" || true);
        Add("lines", "Remove modifiers", c.ExplicitLines.Count > 0);
        Add("corrupt", c.Corrupted ? "Corruption" : "Corrupt", true);
        Add("quality", "Quality", c.HasQuality);
    }

    private async Task ShowKindAsync(string kind)
    {
        _kind = kind;
        ShowKinds();
        _panel.Children.Clear();
        _status.Text = "";
        _corruptPicks.Clear();
        switch (kind)
        {
            case "lines":
                ShowLines();
                break;
            case "quality":
                ShowQuality();
                break;
            default:
                await ShowListAsync(kind);
                break;
        }
    }

    private void ShowLines()
    {
        _panel.Children.Add(Hint("Remove a modifier, for example to replace it with another from Add a modifier."));
        foreach (var line in _current!.ExplicitLines)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            var tag = line.Crafted == true ? "  (crafted)" : line.Custom == true ? "  (added)" : "";
            row.Children.Add(new TextBlock { Text = line.Text + tag, FontSize = 13, Foreground = Palette.Brush(Palette.Text), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var remove = new Button { Content = "Remove", FontSize = 12, Padding = new Thickness(10, 2) };
            var index = line.Index;
            remove.Click += async (_, _) =>
            {
                await ApplyAsync(_text!, [new ItemEdit("removeLine", Index: index)]);
                ShowKindAfterChange();
            };
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            _panel.Children.Add(row);
        }
    }

    private void ShowQuality()
    {
        var quality = new NumericUpDown { Minimum = 0, Maximum = 30, Value = _current!.Quality ?? 0, Increment = 1, FormatString = "0", Width = 120 };
        var apply = new Button { Content = "Set quality", FontSize = 12 };
        apply.Click += async (_, _) =>
        {
            await ApplyAsync(_text!, [new ItemEdit("quality", Value: (int)(quality.Value ?? 0))]);
            ShowKindAfterChange();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "Quality", VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Brush(Palette.TextQuiet) });
        row.Children.Add(quality);
        row.Children.Add(apply);
        _panel.Children.Add(row);
    }

    private void ShowKindAfterChange()
    {
        if (_kind is "lines" or "quality") _ = ShowKindAsync(_kind);
    }

    private async Task ShowListAsync(string kind)
    {
        _updating = true;
        _source.Items.Clear();
        _skill.Items.Clear();
        _search.Text = "";
        if (kind == "addMod")
        {
            foreach (var (id, label) in new[] { ("bench", "Crafting bench"), ("essence", "Essence"), ("prefix", "Any prefix"), ("suffix", "Any suffix"), ("custom", "A line of my own") })
            {
                _source.Items.Add(new ComboBoxItem { Content = label, Tag = id });
            }
            _source.SelectedIndex = 0;
        }
        _updating = false;

        var controls = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(Control c)
        {
            (c.Parent as Panel)?.Children.Remove(c);
            c.Margin = new Thickness(0, 0, 8, 6);
            controls.Children.Add(c);
        }
        if (kind == "enchant") { Add(_skill); Add(_source); }
        if (kind == "addMod") Add(_source);
        Add(_search);
        Add(_sort);
        _panel.Children.Add(Hint(kind switch
        {
            "anoint" => "Pick a notable to anoint (the oils it takes are shown). Sort by a stat to see the best for this build.",
            "enchant" => "Pick an enchantment. For helmets, choose the skill first; your build's skills are listed first.",
            "corrupt" => $"Pick up to {_options?.MaxImplicits ?? 2} corruption implicits (they replace the item's implicits), then Corrupt. Corrupt as it is keeps them.",
            _ => "Pick a modifier to add. It's added as an extra line: remove one first under Remove modifiers to replace it.",
        }));
        _panel.Children.Add(controls);
        if (kind == "corrupt")
        {
            var corruptAsIs = new Button { Content = "Corrupt as it is", FontSize = 12 };
            var corruptPicked = new Button { Content = "Corrupt with the picked implicits", FontSize = 12, Classes = { "accent" } };
            corruptAsIs.Click += async (_, _) => { await ApplyAsync(_text!, [new ItemEdit("corrupt")]); await ShowKindAsync("corrupt"); };
            corruptPicked.Click += async (_, _) =>
            {
                if (_corruptPicks.Count == 0) return;
                await ApplyAsync(_text!, [new ItemEdit("corrupt", Mods: _corruptPicks.ToList())]);
                await ShowKindAsync("corrupt");
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(corruptAsIs);
            row.Children.Add(corruptPicked);
            _panel.Children.Add(row);
        }
        _panel.Children.Add(_list);
        await LoadOptionsAsync();
    }

    private string? Source => (_source.SelectedItem as ComboBoxItem)?.Tag as string;

    private async Task LoadOptionsAsync()
    {
        if (_editor is null || _text is null) return;
        var version = ++_version;
        if (_kind == "addMod" && Source == "custom")
        {
            ShowCustomLine();
            return;
        }
        _list.IsVisible = true;
        var skill = (_skill.SelectedItem as ComboBoxItem)?.Tag as string;
        var source = _kind == "addMod" ? Source : (_source.SelectedItem as ComboBoxItem)?.Tag as string;
        var options = await _editor.GetItemEditOptionsAsync(_text, _kind, source, skill);
        if (version != _version || options is null) return;
        _options = options;
        if (_kind == "enchant")
        {
            _updating = true;
            _skill.Items.Clear();
            foreach (var s in options.Skills ?? []) _skill.Items.Add(new ComboBoxItem { Content = s.Name + (s.Used == true ? "  (your skill)" : ""), Tag = s.Name });
            _skill.IsVisible = options.Skills is { Count: > 0 };
            _skill.SelectedItem = _skill.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == options.Skill);
            _source.Items.Clear();
            foreach (var s in options.Sources ?? []) _source.Items.Add(new ComboBoxItem { Content = s.Label, Tag = s.Name });
            _source.SelectedItem = _source.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == options.Source);
            _updating = false;
        }
        _ranks = [];
        await RankAsync();
    }

    private void ShowCustomLine()
    {
        _list.IsVisible = false;
        if (_panel.Children.OfType<StackPanel>().Any(p => p.Tag as string == "custom")) return;
        var box = new TextBox { PlaceholderText = "Type a modifier, for example: +50 to maximum Life", Width = 420 };
        var add = new Button { Content = "Add", FontSize = 12 };
        add.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(box.Text)) return;
            await ApplyAsync(_text!, [new ItemEdit("addMod", Source: "custom", Line: box.Text.Trim())]);
            box.Text = "";
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Tag = "custom" };
        row.Children.Add(box);
        row.Children.Add(add);
        _panel.Children.Insert(_panel.Children.IndexOf(_list), row);
    }

    private ItemEdit EditFor(ItemEditOption option) => _kind switch
    {
        "anoint" => new ItemEdit("anoint", Node: option.Id),
        "enchant" => new ItemEdit("enchant", Line: option.Id),
        "corrupt" => new ItemEdit("corrupt", Mods: [option.Id]),
        _ => new ItemEdit("addMod", Source: Source, ModId: option.Id),
    };

    private string? SortStat => (_sort.SelectedItem as ComboBoxItem)?.Tag is string { Length: > 0 } s ? s : null;

    private async Task RankAsync()
    {
        _ranks = [];
        if (_editor is not null && _text is not null && _options is not null && SortStat is { } stat && _options.Options.Count > 0)
        {
            var version = _version;
            var candidates = _options.Options.Take(MaxRanked).ToList();
            _status.Text = $"Working out what each choice would do ({candidates.Count})...";
            var ranking = await _editor.RankItemEditsAsync(_text, _slot, stat, candidates.Select(EditFor));
            if (version != _version) return;
            if (ranking is not null)
            {
                for (var i = 0; i < candidates.Count && i < ranking.Changes.Count; i++) _ranks[candidates[i].Id] = ranking.Changes[i];
            }
            _status.Text = "";
        }
        ShowOptions();
    }

    private sealed record Row(ItemEditOption Option, double? Rank, string? RankLabel, bool Picked);

    private void ShowOptions()
    {
        if (_options is null) return;
        var search = _search.Text?.Trim() ?? "";
        IEnumerable<ItemEditOption> shown = _options.Options;
        if (search.Length > 0)
        {
            shown = shown.Where(o => o.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (o.Lines ?? []).Any(l => l.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }
        if (_kind == "corrupt" && _corruptPicks.Count > 0)
        {
            var groups = _options.Options.Where(o => _corruptPicks.Contains(o.Id)).Select(o => o.Group).ToHashSet();
            shown = shown.Where(o => _corruptPicks.Contains(o.Id) || !groups.Contains(o.Group));
        }
        var label = (_sort.SelectedItem as ComboBoxItem)?.Content?.ToString()?.Replace("Sort by ", "");
        var rows = shown.Select(o => new Row(o, _ranks.TryGetValue(o.Id, out var r) ? r : null, label, _corruptPicks.Contains(o.Id)));
        if (SortStat is not null) rows = rows.OrderByDescending(r => r.Rank ?? double.MinValue);
        _updating = true;
        _list.ItemsSource = rows.ToList();
        _list.SelectedItem = null;
        _updating = false;
        if (_options.Options.Count == 0) _status.Text = "Nothing to choose from for this item.";
    }

    private async Task PickAsync(ItemEditOption option)
    {
        if (_text is null) return;
        if (_kind == "corrupt")
        {
            if (!_corruptPicks.Remove(option.Id) && _corruptPicks.Count < (_options?.MaxImplicits ?? 2)) _corruptPicks.Add(option.Id);
            ShowOptions();
            _status.Text = _corruptPicks.Count == 0 ? "" : $"Picked: {string.Join(", ", _options!.Options.Where(o => _corruptPicks.Contains(o.Id)).Select(o => o.Name))}";
            return;
        }
        await ApplyAsync(_text, [EditFor(option)]);
        _status.Text = _kind switch
        {
            "anoint" => $"Anointed {option.Name}.",
            "enchant" => "Enchanted.",
            _ => $"Added {option.Name}.",
        };
        // Bench crafts and modifiers depend on the item; refresh the list.
        if (_kind == "addMod") await LoadOptionsAsync();
    }

    private static Control RowControl(Row row)
    {
        var o = row.Option;
        var text = new StackPanel { Spacing = 1 };
        var name = new TextBlock { Text = (row.Picked ? "✓ " : "") + o.Name, FontSize = 13, Foreground = Palette.Brush(row.Picked ? Palette.Accent : Palette.Text), TextWrapping = TextWrapping.Wrap };
        text.Children.Add(name);
        var details = new List<string>();
        if (o.Lines is { Count: > 0 } lines && lines.Count > 0 && !(lines.Count == 1 && lines[0] == o.Name)) details.Add(string.Join(" · ", lines));
        if (o.Recipe is { Count: > 0 } recipe) details.Add("Oils: " + string.Join(", ", recipe.Select(OilName)));
        if (o.Allocated == true) details.Add("already allocated on your tree");
        if (o.Type is { } type && o.Level is { } level) details.Add($"{type}, level {level}");
        else if (o.Type is { } t) details.Add(t);
        if (details.Count > 0) text.Children.Add(new TextBlock { Text = string.Join("   ", details), FontSize = 11.5, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(text);
        if (row.Rank is { } rank && Math.Abs(rank) > 1e-9)
        {
            var number = Math.Abs(rank) >= 100 ? Math.Abs(rank).ToString("N0") : Math.Abs(rank).ToString("0.##");
            var value = new TextBlock
            {
                Text = $"{(rank > 0 ? "+" : "−")}{number} {row.RankLabel}",
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(rank > 0 ? Color.Parse("#7FD18B") : Color.Parse("#E5736B")),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
        }
        return new Border { Padding = new Thickness(4, 3), Child = grid };
    }

    // "GoldenOil" → "Golden"
    private static string OilName(string oil) => oil.EndsWith("Oil", StringComparison.Ordinal) ? oil[..^3] : oil;

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Palette.Brush(Palette.TextQuiet),
        TextWrapping = TextWrapping.Wrap,
    };

    // ---- For the snapshot tool ----------------------------------------------------

    internal async Task ChooseForTestAsync(string kind, string? sortStat, string? pick)
    {
        await ShowKindAsync(kind);
        if (sortStat is { Length: > 0 })
        {
            _sort.SelectedItem = _sort.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == sortStat);
            await Task.Delay(50);
            await RankAsync();
        }
        if (pick is { Length: > 0 } && _list.ItemsSource is IEnumerable<Row> rows)
        {
            var row = pick == "best" ? rows.FirstOrDefault() : rows.FirstOrDefault(r => r.Option.Name.Contains(pick, StringComparison.OrdinalIgnoreCase));
            if (row is not null) await PickAsync(row.Option);
        }
    }

    internal string StatusText => _status.Text ?? "";
}
