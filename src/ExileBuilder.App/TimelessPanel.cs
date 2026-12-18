using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Timeless jewel finder needs from the window.</summary>
public interface ITimelessHost
{
    Task<TimelessSearch?> TimelessOptionsAsync(int? jewelType, int? conqueror, int? socket);
    Task<TimelessSearch?> TimelessSearchAsync(int jewelType, int conqueror, int socket, IReadOnlyList<TimelessWanted> stats, bool onlyAllocated);
    Task EquipItemAsync(string text, string slot, bool exact = false);
    Task TryItemAsync(string text, string label);
}

/// <summary>
/// PoB's "Find a Timeless Jewel": pick the jewel, conqueror and socket, the notables you want
/// with a weight each, and get the seeds that give the most, with the passives they change.
/// A result can be socketed straight away or tried on the Items page.
/// </summary>
public sealed class TimelessPanel : Border
{
    private readonly ComboBox _jewel = new() { Width = 200 };
    private readonly ComboBox _conqueror = new() { Width = 200 };
    private readonly ComboBox _socket = new() { Width = 200 };
    private readonly ComboBox _statPicker = new() { Width = 300, MaxDropDownHeight = 420, PlaceholderText = "Add a stat to look for" };
    private readonly StackPanel _wanted = new() { Spacing = 4 };
    private readonly CheckBox _onlyAllocated = new() { Content = "Only count passives I've allocated", IsChecked = false };
    private readonly Button _search = new() { Content = "Search", Classes = { "accent" } };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _results = new() { Spacing = 6 };
    private readonly List<(TimelessStat Stat, NumericUpDown Weight)> _rows = [];
    private ITimelessHost? _host;
    private TimelessSearch? _options;
    private bool _updating;

    /// <summary>Raised when the user closes the panel.</summary>
    public event Action? Closed;

    public TimelessPanel()
    {
        Background = Palette.Brush(Color.FromArgb(245, 21, 26, 32));
        BorderBrush = Palette.Brush(Palette.PanelBorder);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(16, 14);
        Width = 520;

        var close = new Button { Content = "Close", FontSize = 12 };
        close.Click += (_, _) => Closed?.Invoke();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new TextBlock { Text = "Find a Timeless jewel", FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) });
        Grid.SetColumn(close, 1);
        top.Children.Add(close);

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 10, RowSpacing = 6 };
        void Row(int r, string label, Control control)
        {
            var text = new TextBlock { Text = label, Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, r);
            Grid.SetRow(control, r);
            Grid.SetColumn(control, 1);
            form.Children.Add(text);
            form.Children.Add(control);
        }
        Row(0, "Jewel", _jewel);
        Row(1, "Conqueror", _conqueror);
        Row(2, "Socket", _socket);

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(top);
        content.Children.Add(new TextBlock
        {
            Text = "Sockets marked # are allocated. Add the notables you want and how much each is worth to you; seeds that give more of them score higher.",
            FontSize = 12,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(form);
        content.Children.Add(_statPicker);
        content.Children.Add(_wanted);
        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        searchRow.Children.Add(_search);
        searchRow.Children.Add(_onlyAllocated);
        content.Children.Add(searchRow);
        content.Children.Add(_status);
        content.Children.Add(_results);
        Child = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        ToolTip.SetTip(_onlyAllocated, "Count only passives in the jewel's radius that you've allocated (PoB's \"Filter nodes\")");
        _jewel.SelectionChanged += async (_, _) => { if (!_updating) { ClearWanted(); await LoadAsync(_jewel.SelectedIndex + 1, null, null); } };
        _conqueror.SelectionChanged += async (_, _) => { if (!_updating) await LoadAsync(null, _conqueror.SelectedIndex + 1, null); };
        _socket.SelectionChanged += async (_, _) => { if (!_updating) await LoadAsync(null, null, _socket.SelectedIndex + 1); };
        _statPicker.SelectionChanged += (_, _) =>
        {
            if (_updating || _statPicker.SelectedItem is not ComboBoxItem { Tag: TimelessStat stat }) return;
            AddWanted(stat, 1);
            _updating = true;
            _statPicker.SelectedIndex = -1;
            _updating = false;
        };
        _search.Click += async (_, _) => await SearchAsync();
    }

    public async Task OpenAsync(ITimelessHost host)
    {
        _host = host;
        await LoadAsync(null, null, null);
    }

    private async Task LoadAsync(int? jewel, int? conqueror, int? socket)
    {
        if (_host is null) return;
        var options = await _host.TimelessOptionsAsync(jewel, conqueror, socket);
        if (options is null) return;
        ShowOptions(options);
    }

    private void ShowOptions(TimelessSearch options)
    {
        _options = options;
        _updating = true;
        Fill(_jewel, options.JewelTypes, options.JewelType);
        Fill(_conqueror, options.Conquerors, options.Conqueror);
        Fill(_socket, options.Sockets, options.Socket);
        _statPicker.Items.Clear();
        foreach (var stat in options.Stats)
        {
            var item = new ComboBoxItem { Content = stat.Label, Tag = stat };
            if (stat.Descriptions is { Count: > 0 } d) ToolTip.SetTip(item, string.Join("\n", d));
            _statPicker.Items.Add(item);
        }
        _statPicker.SelectedIndex = -1;
        _updating = false;
    }

    private static void Fill(ComboBox combo, IReadOnlyList<TimelessChoice> choices, int selected)
    {
        combo.Items.Clear();
        foreach (var c in choices) combo.Items.Add(new ComboBoxItem { Content = c.Label });
        combo.SelectedIndex = Math.Max(0, selected - 1);
    }

    private void ClearWanted()
    {
        _rows.Clear();
        _wanted.Children.Clear();
    }

    private void AddWanted(TimelessStat stat, double weight)
    {
        if (_rows.Any(r => r.Stat.Id == stat.Id)) return;
        var box = new NumericUpDown { Minimum = 0, Maximum = 1000, Value = (decimal)weight, Increment = 1, FormatString = "0.##", Width = 110 };
        ToolTip.SetTip(box, "How much this notable is worth to you");
        var remove = new Button { Content = "×", Padding = new Thickness(8, 0), FontSize = 13 };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        row.Children.Add(new TextBlock { Text = stat.Label, FontSize = 12.5, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        var entry = (stat, box);
        _rows.Add(entry);
        _wanted.Children.Add(row);
        remove.Click += (_, _) =>
        {
            _rows.Remove(entry);
            _wanted.Children.Remove(row);
        };
    }

    private async Task SearchAsync()
    {
        if (_host is null || _options is null) return;
        if (_rows.Count == 0)
        {
            _status.Text = "Add at least one stat to look for.";
            return;
        }
        _search.IsEnabled = false;
        _status.Text = "Searching...";
        try
        {
            var wanted = _rows.Select(r => new TimelessWanted(r.Stat.Id, (double)(r.Weight.Value ?? 1))).ToList();
            var result = await _host.TimelessSearchAsync(_jewel.SelectedIndex + 1, _conqueror.SelectedIndex + 1, _socket.SelectedIndex + 1, wanted, _onlyAllocated.IsChecked == true);
            ShowResults(result);
        }
        finally
        {
            _search.IsEnabled = true;
        }
    }

    private void ShowResults(TimelessSearch? search)
    {
        _results.Children.Clear();
        if (search?.Results is not { } results)
        {
            _status.Text = "The search didn't run.";
            return;
        }
        _status.Text = results.Count == 0 ? "No seed gives any of those stats here."
            : $"{search.Count} seeds give some of them; the best {results.Count} are below.";
        foreach (var r in results)
        {
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock
            {
                Text = $"Seed {r.Seed}   ·   score {r.Total:0.##}" + (r.Socket is { } s ? $"   ·   {s.TrimStart('#', ' ')}" : ""),
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(Palette.Text),
            });
            foreach (var m in r.Matches)
            {
                text.Children.Add(new TextBlock
                {
                    Text = $"{m.Stat}: {string.Join(", ", m.Nodes ?? [])}",
                    FontSize = 11.5,
                    Foreground = Palette.Brush(Palette.TextQuiet),
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            var buttons = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            if (r.Slot is { } slot)
            {
                var equip = new Button { Content = "Socket it", FontSize = 12 };
                ToolTip.SetTip(equip, "Put this jewel in the socket (you can undo this)");
                equip.Click += async (_, _) => { equip.IsEnabled = false; await _host!.EquipItemAsync(r.Raw, slot, exact: true); };
                buttons.Children.Add(equip);
            }
            var tryIt = new Button { Content = "Try it", FontSize = 12 };
            ToolTip.SetTip(tryIt, "Compare it on the Items page");
            tryIt.Click += async (_, _) => await _host!.TryItemAsync(r.Raw, $"Seed {r.Seed}");
            buttons.Children.Add(tryIt);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            grid.Children.Add(text);
            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);
            _results.Children.Add(new Border
            {
                Background = Palette.Brush(Palette.Panel),
                BorderBrush = Palette.Brush(Palette.PanelBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7),
                Child = grid,
            });
        }
    }

    // ---- For the snapshot tool ----------------------------------------------------

    internal async Task SearchForTestAsync(int jewelType, string[] statWords)
    {
        await LoadAsync(jewelType, null, null);
        var allocated = _options!.Sockets.FirstOrDefault(s => s.Label.StartsWith('#'));
        if (allocated is not null) await LoadAsync(null, null, allocated.Index);
        ClearWanted();
        foreach (var word in statWords)
        {
            if (_options!.Stats.FirstOrDefault(s => s.Label.Contains(word, StringComparison.OrdinalIgnoreCase)) is { } stat) AddWanted(stat, 1);
        }
        await SearchAsync();
    }

    internal string StatusText => _status.Text ?? "";
}
