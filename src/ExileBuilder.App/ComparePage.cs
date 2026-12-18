using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Compare page asks the window to do.</summary>
public interface ICompareHost
{
    BuildSummary? CurrentSummary { get; }
    string BuildsFolder { get; }
    /// <summary>Loads the build to compare with from a code, link or file; returns an error message or null.</summary>
    Task<string?> LoadCompareAsync(string input);
    CompareBuild? Compared { get; }
    string? ComparedName { get; }
    Task<CompareReport?> CompareReportAsync(string stat);
    Task ApplySuggestionAsync(CompareSuggestion suggestion);
    void ShowTreeComparison();
    void ClearCompare();
}

/// <summary>
/// Compare the open build with another (a guide's build code, say): the key numbers side by
/// side, and PoB's power report, every difference ranked by what adopting it would change,
/// with a button to adopt it. Differences on the passive tree can be shown on the Tree page.
/// </summary>
public sealed class ComparePage : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    private static readonly (string Stat, string Label)[] RankStats =
    [
        ("CombinedDPS", "Combined DPS"), ("FullDPS", "Full DPS"), ("TotalDPS", "Hit DPS"), ("TotalDot", "DoT DPS"),
        ("Life", "Life"), ("EnergyShield", "Energy Shield"), ("TotalEHP", "Effective Hit Pool"),
        ("SecondMinimalMaximumHitTaken", "Max hit taken"), ("Armour", "Armour"), ("Evasion", "Evasion"),
        ("LifeRegen", "Life regen"), ("Mana", "Mana"), ("Speed", "Attack/cast speed"),
    ];

    // The rows of the side-by-side summary, when either build has them.
    private static readonly string[] SummaryStats =
    [
        "FullDPS", "CombinedDPS", "TotalDPS", "TotalDot", "AverageDamage", "Speed", "CritChance",
        "Life", "EnergyShield", "Mana", "Ward", "TotalEHP", "PhysicalMaximumHitTaken",
        "Armour", "Evasion", "BlockChance", "SpellBlockChance", "SpellSuppressionChance",
        "FireResist", "ColdResist", "LightningResist", "ChaosResist", "LifeRegenRecovery",
    ];

    private static readonly (string Label, string[] Categories)[] Filters =
    [
        ("All", []), ("Passives", ["Tree"]), ("Items", ["Item"]), ("Gems", ["Skill gem", "Support gem"]), ("Config", ["Config"]),
    ];

    private readonly StackPanel _root = new() { Margin = new Thickness(20, 16, 20, 28), Spacing = 14 };
    private readonly TextBox _input = new() { PlaceholderText = "Paste the original build's code or pobb.in / pastebin link", MinWidth = 0, MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button _load = new() { Content = "Compare", Classes = { "accent" }, MinHeight = 40, Padding = new Thickness(20, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox _saved = new() { MinWidth = 280, PlaceholderText = "or pick one of your saved builds" };
    private readonly TextBlock _status = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Brush(Palette.TextQuiet) };
    private readonly StackPanel _results = new() { Spacing = 14, IsVisible = false };
    private readonly StackPanel _summary = new() { Spacing = 0 };
    private readonly TextBlock _heading = new() { FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly Button _treeButton = new() { Content = "Show their tree under yours" };
    private readonly ComboBox _rank = new() { MinWidth = 200 };
    private readonly StackPanel _filterRow = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _list = new() { Spacing = 6 };
    private readonly TextBlock _reportStatus = new() { FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private ICompareHost? _host;
    private CompareReport? _report;
    private int _filter;
    private bool _busy;
    private bool _stale = true;

    public ComparePage()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        Background = Palette.Brush(Palette.Background);
        Content = _root;

        // Choosing the build to compare with.
        var inputRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        inputRow.Children.Add(_input);
        Grid.SetColumn(_load, 1);
        inputRow.Children.Add(_load);
        var savedRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        savedRow.Children.Add(_saved);
        var clear = new Button { Content = "Clear comparison" };
        clear.Click += (_, _) =>
        {
            _host?.ClearCompare();
            _results.IsVisible = false;
            _report = null;
            SetStatus("");
        };
        savedRow.Children.Add(clear);
        var chooser = Card(
            Title("Compare your build with another"),
            Quiet("Paste the build you're following (a guide's or a friend's) to see the differences, and what each would change for your build, ranked. Your build only changes when you click a suggestion's button, and Undo works as usual."),
            inputRow, savedRow, _status);
        _root.Children.Add(chooser);

        // Summary and suggestions.
        ToolTip.SetTip(_treeButton, "Open the Tree page with the original's passive tree drawn in blue underneath yours");
        _treeButton.Click += (_, _) => _host?.ShowTreeComparison();
        var headingRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        headingRow.Children.Add(_heading);
        Grid.SetColumn(_treeButton, 1);
        headingRow.Children.Add(_treeButton);
        _results.Children.Add(Card(headingRow, _summary));

        foreach (var (stat, label) in RankStats) _rank.Items.Add(new ComboBoxItem { Content = "Rank by " + label, Tag = stat });
        _rank.SelectedIndex = 0;
        _rank.SelectionChanged += async (_, _) => await RefreshReportAsync();
        for (var i = 0; i < Filters.Length; i++)
        {
            var index = i;
            var button = new Button { Content = Filters[i].Label, FontSize = 12.5, Padding = new Thickness(12, 4) };
            button.Click += (_, _) => { _filter = index; ShowReport(); };
            _filterRow.Children.Add(button);
        }
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        controls.Children.Add(_rank);
        controls.Children.Add(_filterRow);
        _results.Children.Add(Card(
            Title("Where your build can improve"),
            Quiet("Each thing the original has that you don't, and what adopting it would change for you. Passives are valued on their own; the other nodes on the path to them can add more."),
            controls, _reportStatus, _list));
        _root.Children.Add(_results);

        _load.Click += async (_, _) => await LoadAsync(_input.Text ?? "");
        _input.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; await LoadAsync(_input.Text ?? ""); }
        };
        _saved.SelectionChanged += async (_, _) =>
        {
            if (_saved.SelectedItem is ComboBoxItem { Tag: string path }) await LoadAsync(path);
        };
    }

    /// <summary>Shown (or the build changed): fill the saved-build list and refresh the comparison.</summary>
    public async Task ShowAsync(ICompareHost host)
    {
        _host = host;
        if (_saved.Items.Count == 0)
        {
            foreach (var build in BuildLibrary.ListBuilds(host.BuildsFolder).OrderBy(b => b.Name))
            {
                _saved.Items.Add(new ComboBoxItem { Content = $"{build.Name}  ({build.Ascendancy ?? build.ClassName}, level {build.Level})", Tag = build.Path });
            }
        }
        if (host.Compared is not null && _stale)
        {
            ShowSummary();
            await RefreshReportAsync();
        }
    }

    /// <summary>The open build changed: the comparison is redone next time the page is shown.</summary>
    public void BuildChanged() => _stale = true;

    private async Task LoadAsync(string input)
    {
        if (_host is null || _busy || string.IsNullOrWhiteSpace(input)) return;
        _busy = true;
        _load.IsEnabled = false;
        SetStatus("Loading the build to compare with...");
        try
        {
            var error = await _host.LoadCompareAsync(input);
            if (error is not null)
            {
                SetStatus(error, error: true);
                return;
            }
            SetStatus("");
            ShowSummary();
            await RefreshReportAsync();
        }
        finally
        {
            _busy = false;
            _load.IsEnabled = true;
        }
    }

    private void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.IsVisible = text.Length > 0;
        _status.Foreground = Palette.Brush(error ? Color.Parse("#E5736B") : Palette.TextQuiet);
    }

    private void ShowSummary()
    {
        if (_host?.Compared is not { } other) return;
        _results.IsVisible = true;
        var mine = _host.CurrentSummary;
        var who = $"{other.Ascendancy ?? other.ClassName}, level {other.Level}{(other.MainSkill is { } skill ? " · " + skill : "")}";
        _heading.Text = $"Yours vs {_host.ComparedName ?? "the original"} ({who})";

        _summary.Children.Clear();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,130,130,130"), Margin = new Thickness(0, 8, 0, 4) };
        AddCells(header, Palette.TextQuiet, FontWeight.SemiBold, "", "Yours", "Original", "Difference");
        _summary.Children.Add(header);
        foreach (var stat in SummaryStats)
        {
            var a = mine?.Stats.FirstOrDefault(s => s.Stat == stat && !s.IsMinion);
            var b = other.Stats.FirstOrDefault(s => s.Stat == stat && !s.IsMinion);
            if (a is null && b is null) continue;
            var label = a?.Label ?? b?.Label ?? stat;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,130,130,130"), Margin = new Thickness(0, 1) };
            var diffText = "";
            var diffColour = Palette.TextQuiet;
            if (Number(a) is { } x && Number(b) is { } y && Math.Abs(x - y) > 1e-9)
            {
                var d = x - y;
                var percentStat = (b!.Display ?? "").EndsWith('%') || (a!.Display ?? "").Contains('%');
                diffText = (d > 0 ? "+" : "−") + Format(Math.Abs(d), a!.Format)
                    + (percentStat ? "%" : Math.Abs(y) > 1e-9 ? $"  ({(d > 0 ? "+" : "−")}{Math.Abs(d / y * 100):0.#}%)" : "");
                diffColour = d > 0 ? Color.Parse("#7FD18B") : Color.Parse("#E5736B");
            }
            AddCells(row, Palette.Text, FontWeight.Normal, label, a?.Display ?? "–", b?.Display ?? "–", diffText);
            ((TextBlock)row.Children[3]).Foreground = Palette.Brush(diffColour);
            ((TextBlock)row.Children[0]).Foreground = Palette.Brush(Palette.TextQuiet);
            _summary.Children.Add(row);
        }
    }

    private static double? Number(StatRow? row) =>
        row is not null && row.Value.ValueKind == System.Text.Json.JsonValueKind.Number ? row.Value.GetDouble() : null;

    private static string Format(double value, string? fmt) =>
        fmt is { } f && f.Contains('d') ? value.ToString("N0") : value >= 1000 ? value.ToString("N0") : value.ToString("0.##");

    private static void AddCells(Grid row, Color colour, FontWeight weight, params string[] texts)
    {
        for (var i = 0; i < texts.Length; i++)
        {
            var cell = new TextBlock
            {
                Text = texts[i],
                FontSize = 13,
                FontWeight = weight,
                Foreground = Palette.Brush(colour),
                TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(cell, i);
            row.Children.Add(cell);
        }
    }

    private string SelectedStat => (_rank.SelectedItem as ComboBoxItem)?.Tag as string ?? "CombinedDPS";

    private async Task RefreshReportAsync()
    {
        if (_host?.Compared is null) return;
        _reportStatus.Text = "Working out what each difference would change...";
        _list.Children.Clear();
        _report = await _host.CompareReportAsync(SelectedStat);
        _stale = false;
        ShowReport();
    }

    private void ShowReport()
    {
        for (var i = 0; i < _filterRow.Children.Count; i++)
        {
            ((Button)_filterRow.Children[i]).Classes.Set("accent", i == _filter);
        }
        _list.Children.Clear();
        if (_report is null)
        {
            _reportStatus.Text = "Couldn't work out the differences.";
            return;
        }
        var categories = Filters[_filter].Categories;
        var rows = _report.Results.Where(r => categories.Length == 0 || categories.Contains(r.Category)).ToList();
        var gains = rows.Count(r => r.Impact > 0);
        _reportStatus.Text = rows.Count == 0
            ? $"No differences that change {_report.Label}."
            : $"{gains} change{(gains == 1 ? "" : "s")} would raise your {_report.Label}, best first." + (rows.Count > gains ? $" {rows.Count - gains} would lower it (listed last)." : "");
        foreach (var suggestion in rows) _list.Children.Add(SuggestionRow(suggestion));
    }

    private Control SuggestionRow(CompareSuggestion s)
    {
        var (chip, chipColour) = s.Category switch
        {
            "Tree" => ("Passive", Color.Parse("#D8B25A")),
            "Item" => ("Item", Color.Parse("#AF6025")),
            "Skill gem" => ("Skill", Color.Parse("#5FB3A8")),
            "Support gem" => ("Support", Color.Parse("#5FB3A8")),
            _ => ("Config", Color.Parse("#8B93A0")),
        };
        var chipBox = new Border
        {
            Background = Palette.Brush(Color.FromArgb(40, chipColour.R, chipColour.G, chipColour.B)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 2),
            Width = 70,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = chip, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(chipColour), HorizontalAlignment = HorizontalAlignment.Center },
        };

        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = s.Name, FontSize = 13.5, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap });
        var detail = s.Category switch
        {
            "Tree" when s.Points is { } p => $"{p} point{(p == 1 ? "" : "s")} away" + (s.PerPoint is { Length: > 0 } pp ? $" · {pp} per point" : ""),
            "Item" when s.Slot is null => "A jewel: try it in your sockets on the Items page",
            "Skill gem" => "A socket group the original uses: add it in the Skills page",
            "Support gem" => "A support in the original's main skill",
            _ => null,
        };
        if (detail is not null) text.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet) });

        var impact = new TextBlock
        {
            Text = (s.ImpactText ?? s.Impact.ToString("N0")) + (s.ImpactPercent is { } pc ? $"  ({(pc >= 0 ? "+" : "")}{pc:0.#}%)" : ""),
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(s.Impact > 0 ? Color.Parse("#7FD18B") : Color.Parse("#E5736B")),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0),
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        grid.Children.Add(chipBox);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(impact, 2);
        grid.Children.Add(impact);
        var actionLabel = s.Category switch
        {
            "Tree" when s.NodeId is not null => "Allocate",
            "Item" when s.ItemText is not null => s.Slot is null ? "Try it" : "Equip",
            "Support gem" when s.GemId is not null && s.Group is not null => "Add to main skill",
            "Config" when s.ConfigVar is not null => "Use their setting",
            _ => null,
        };
        if (actionLabel is not null)
        {
            var action = new Button { Content = actionLabel, MinWidth = 130, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(action, s.Category switch
            {
                "Tree" => "Allocate it in your tree, with the path to it (you can undo this)",
                "Item" => s.Slot is null ? "Open it in Try an item on the Items page to pick a socket" : $"Equip it in your {s.Slot} (you can undo this)",
                "Support gem" => "Add this support to your main skill's socket group (you can undo this)",
                _ => "Set this option as the original has it (you can undo this)",
            });
            action.Click += async (_, _) =>
            {
                if (_host is null) return;
                action.IsEnabled = false;
                await _host.ApplySuggestionAsync(s);
                if (s.Category != "Item" || s.Slot is not null) await RefreshAfterChangeAsync();
            };
            Grid.SetColumn(action, 3);
            grid.Children.Add(action);
        }
        return new Border
        {
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 9),
            Opacity = s.Impact > 0 ? 1 : 0.7,
            Child = grid,
        };
    }

    private async Task RefreshAfterChangeAsync()
    {
        ShowSummary();
        await RefreshReportAsync();
    }

    private static Border Card(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 10 };
        foreach (var child in children) panel.Children.Add(child);
        return new Border
        {
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 16),
            Child = panel,
        };
    }

    private static TextBlock Title(string text) => new() { Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) };

    private static TextBlock Quiet(string text) => new() { Text = text, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };

    /// <summary>For the snapshot tool.</summary>
    internal Task LoadForTestAsync(string input) => LoadAsync(input);

    internal Task ApplyFirstAsync(string category) =>
        _report?.Results.FirstOrDefault(r => r.Category == category && r.Impact > 0) is { } s && _host is not null
            ? _host.ApplySuggestionAsync(s).ContinueWith(_ => RefreshAfterChangeAsync(), TaskScheduler.FromCurrentSynchronizationContext()).Unwrap()
            : Task.CompletedTask;

    internal IReadOnlyList<string> ShownSuggestions =>
        _report?.Results.Select(r => $"{r.Category} | {r.Name} | {r.ImpactText}").ToList() ?? [];
}
