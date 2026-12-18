using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// PoB's trade search: for an item slot, PoB weighs every modifier by what it would add to the
/// chosen stats for this build and builds a "weighted sum" search. Without signing in to a
/// Path of Exile account (as in PoB), the search opens on the trade site; an item copied
/// there (Ctrl+C) can be pasted under Paste an item to compare it.
/// </summary>
public sealed class TradePanel : StackPanel
{
    private static readonly (string Id, string Label)[] TradeTypes =
    [
        ("securable", "Instant buyout"),
        ("available", "Instant buyout and in person"),
        ("onlineleague", "In person (online in league)"),
        ("online", "In person (online)"),
        ("any", "Any"),
    ];

    private readonly ComboBox _slot = new() { Width = 300 };
    private readonly AutoCompleteBox _league = new() { Width = 220, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0 };
    private readonly ComboBox _tradeType = new() { Width = 260 };
    private readonly CheckBox _corrupted = new() { Content = "Include corruption implicits", IsChecked = true };
    private readonly NumericUpDown _maxPrice = new() { Minimum = 0, Maximum = 100000, Value = 0, Increment = 1, FormatString = "0.##", Width = 120 };
    private readonly ComboBox _currency = new() { Width = 110 };
    private readonly StackPanel _weights = new() { Spacing = 4 };
    private readonly ComboBox _addWeight = new() { Width = 260, PlaceholderText = "Add a stat to weigh", MaxDropDownHeight = 400 };
    private readonly Button _build = new() { Content = "Build the search", Classes = { "accent" } };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _result = new() { Spacing = 6 };
    private readonly List<(PowerStat Stat, NumericUpDown Weight, Control Row)> _rows = [];
    private IItemEditor? _editor;
    private IReadOnlyList<PowerStat> _stats = [];
    private bool _leaguesLoaded;

    public TradePanel()
    {
        Spacing = 10;
        Children.Add(new TextBlock
        {
            Text = "PoB works out what every modifier would add to the stats below for this build, and builds a trade site search that ranks items by it. Open it on the trade site, copy an item there (hover it, Ctrl+C) and paste it under Paste an item to compare.",
            FontSize = 12.5,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
        });
        var row1 = new WrapPanel { Orientation = Orientation.Horizontal };
        row1.Children.Add(Pair("Slot", _slot));
        row1.Children.Add(Pair("League", _league));
        var row2 = new WrapPanel { Orientation = Orientation.Horizontal };
        row2.Children.Add(Pair("Listings", _tradeType));
        row2.Children.Add(Pair("Max price", _maxPrice));
        row2.Children.Add(_currency);
        row2.Children.Add(new Control { Width = 16 });
        row2.Children.Add(_corrupted);
        Children.Add(row1);
        Children.Add(row2);
        Children.Add(new TextBlock { Text = "WEIGH THESE STATS", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.TextQuiet) });
        Children.Add(_weights);
        Children.Add(_addWeight);
        Children.Add(_build);
        Children.Add(_status);
        Children.Add(_result);

        foreach (var (id, label) in TradeTypes) _tradeType.Items.Add(new ComboBoxItem { Content = label, Tag = id });
        _tradeType.SelectedIndex = 1;
        foreach (var c in new[] { ("chaos", "Chaos"), ("divine", "Divine") }) _currency.Items.Add(new ComboBoxItem { Content = c.Item2, Tag = c.Item1 });
        _currency.SelectedIndex = 1;
        ToolTip.SetTip(_maxPrice, "0: no limit");
        ToolTip.SetTip(_league, "The trade league, for example Standard or the current challenge league");
        _addWeight.SelectionChanged += (_, _) =>
        {
            if (_addWeight.SelectedItem is ComboBoxItem { Tag: PowerStat stat })
            {
                AddWeight(stat, 1);
                _addWeight.SelectedIndex = -1;
            }
        };
        _build.Click += async (_, _) => await BuildAsync();
    }

    private static StackPanel Pair(string label, Control control)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 16, 6) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(control);
        return panel;
    }

    public async Task OpenAsync(IItemEditor editor)
    {
        _editor = editor;
        var slots = await editor.GetTradeSlotsAsync();
        var selected = (_slot.SelectedItem as ComboBoxItem)?.Tag as string;
        _slot.Items.Clear();
        foreach (var slot in slots?.Slots ?? [])
        {
            _slot.Items.Add(new ComboBoxItem { Content = slot.Label + (slot.Item is { } i ? $"  ({i})" : "  (empty)"), Tag = slot.Slot });
        }
        _slot.SelectedItem = _slot.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == selected) ?? _slot.Items.OfType<ComboBoxItem>().FirstOrDefault();

        if (_stats.Count == 0)
        {
            _stats = (await editor.GetCraftBasesAsync())?.SortStats ?? [];
            foreach (var stat in _stats) _addWeight.Items.Add(new ComboBoxItem { Content = stat.Label, Tag = stat });
            if (_stats.FirstOrDefault(s => s.Stat == "FullDPS") is { } dps) AddWeight(dps, 1);
            if (_stats.FirstOrDefault(s => s.Stat == "TotalEHP") is { } ehp) AddWeight(ehp, 0.5);
        }
        if (string.IsNullOrWhiteSpace(_league.Text))
        {
            var settings = ExileBuilderSettings.Load();
            _league.Text = settings.TradeLeague ?? settings.ImportLeague ?? "Standard";
        }
        if (!_leaguesLoaded)
        {
            _leaguesLoaded = true;
            _league.ItemsSource = await LoadLeaguesAsync();
        }
    }

    /// <summary>The trade site's league list (public); empty if it can't be reached, and the league can still be typed.</summary>
    private static async Task<List<string>> LoadLeaguesAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ExileBuilder/1.0 (Path of Exile build planner using Path of Building's engine)");
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://www.pathofexile.com/api/trade/data/leagues"));
            return doc.RootElement.GetProperty("result").EnumerateArray()
                .Where(l => !l.TryGetProperty("realm", out var realm) || realm.GetString() == "pc")
                .Select(l => l.GetProperty("id").GetString()!)
                .ToList();
        }
        catch
        {
            return ["Standard", "Hardcore"];
        }
    }

    private void AddWeight(PowerStat stat, double weight)
    {
        if (_rows.Any(r => r.Stat.Stat == stat.Stat)) return;
        var box = new NumericUpDown { Minimum = 0, Maximum = 100, Value = (decimal)weight, Increment = 0.1m, FormatString = "0.##", Width = 120 };
        var remove = new Button { Content = "×", Padding = new Thickness(8, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = stat.Label, Width = 240, FontSize = 12.5, Foreground = Palette.Brush(Palette.Text), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(box);
        row.Children.Add(remove);
        var entry = (stat, box, (Control)row);
        _rows.Add(entry);
        _weights.Children.Add(row);
        remove.Click += (_, _) =>
        {
            _rows.Remove(entry);
            _weights.Children.Remove(row);
        };
    }

    private async Task BuildAsync()
    {
        if (_editor is null || _slot.SelectedItem is not ComboBoxItem { Tag: string slot }) return;
        var league = string.IsNullOrWhiteSpace(_league.Text) ? "Standard" : _league.Text.Trim();
        var settings = ExileBuilderSettings.Load();
        settings.TradeLeague = league;
        settings.Save();
        _build.IsEnabled = false;
        _status.Text = "Working out what each modifier is worth to this build...";
        _result.Children.Clear();
        try
        {
            var max = (double)(_maxPrice.Value ?? 0);
            var options = new TradeOptions(
                slot,
                league,
                _rows.Select(r => new TradeWeight(r.Stat.Stat, (double)(r.Weight.Value ?? 1))).ToList(),
                (_tradeType.SelectedItem as ComboBoxItem)?.Tag as string ?? "available",
                _corrupted.IsChecked == true,
                max > 0 ? max : null,
                max > 0 ? (_currency.SelectedItem as ComboBoxItem)?.Tag as string : null);
            var query = await _editor.BuildTradeQueryAsync(options);
            if (query is null)
            {
                _status.Text = "PoB couldn't build a search for this slot.";
                return;
            }
            Show(query);
        }
        finally
        {
            _build.IsEnabled = true;
        }
    }

    private void Show(TradeQuery query)
    {
        _status.Text = "The search ranks items by these modifiers (weights per point):";
        foreach (var w in query.Weights)
        {
            _result.Children.Add(new TextBlock
            {
                Text = $"{w.Weight:0.##}   {w.Label}",
                FontSize = 12,
                Foreground = Palette.Brush(Palette.Text),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var open = new Button { Content = "Open on the trade site", Classes = { "accent" } };
        var copy = new Button { Content = "Copy link" };
        open.IsEnabled = copy.IsEnabled = query.Url is not null;
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = query.Url!, UseShellExecute = true }); }
            catch (Exception ex) { _status.Text = "Couldn't open the browser: " + ex.Message; }
        };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(query.Url!);
                _status.Text = "Link copied.";
            }
        };
        buttons.Children.Add(open);
        buttons.Children.Add(copy);
        _result.Children.Add(buttons);
    }

    internal string StatusText => _status.Text ?? "";

    internal async Task BuildForTestAsync(string slot)
    {
        _slot.SelectedItem = _slot.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == slot) ?? _slot.SelectedItem;
        await BuildAsync();
    }
}
