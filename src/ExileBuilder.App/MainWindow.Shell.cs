using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// The window's frame in the "guided" layout: the navigation rail, the header with the build's
/// name, and the stats sidebar with headline cards, resistance bars and collapsible groups.
/// </summary>
public partial class MainWindow
{
    private readonly List<(Button Button, int Tab)> _navButtons = [];
    private readonly HashSet<string> _collapsedGroups = ["Attributes", "Charges", "Other"];
    private BuildSummary? _headerSummary;

    // 24 x 24 stroke icons for the rail and header buttons.
    private const string IconBuilds = "M4 5h16M4 12h16M4 19h10";
    private const string IconTree = "M12 2.5a2.5 2.5 0 1 1 0 5a2.5 2.5 0 1 1 0-5z M5 15.5a2.5 2.5 0 1 1 0 5a2.5 2.5 0 1 1 0-5z M19 15.5a2.5 2.5 0 1 1 0 5a2.5 2.5 0 1 1 0-5z M11 7l-5 9M13 7l5 9M7.5 18h9";
    private const string IconItems = "M7 4h10l3 5-8 11L4 9z";
    private const string IconSkills = "M7 9a3 3 0 1 1 0 6a3 3 0 1 1 0-6z M17 4a3 3 0 1 1 0 6a3 3 0 1 1 0-6z M17 14a3 3 0 1 1 0 6a3 3 0 1 1 0-6z M10 12h4M14 8l-4 3M14 16l-4-3";
    private const string IconConfig = "M4 7h10M18 7h2M4 17h4M12 17h8 M16 5a2 2 0 1 1 0 4a2 2 0 1 1 0-4z M10 15a2 2 0 1 1 0 4a2 2 0 1 1 0-4z";
    private const string IconNotes = "M6 3h9l4 4v14H6z M9 11h7M9 15h7";
    private const string IconSettings = "M12 9a3 3 0 1 0 0 6a3 3 0 1 0 0-6M12 2v3M12 19v3M2 12h3M19 12h3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M4.9 19.1l2.1-2.1M17 7l2.1-2.1";
    private const string IconCalcs = "M5 3h14v18H5zM8 7h8M8 11h2M12 11h2M16 11h0M8 15h2M12 15h2M8 18h2M12 18h4";
    private const string IconCompare = "M7 4v16M17 4v16M3 8l4-4 4 4M13 16l4 4 4-4";
    private const string IconImport = "M12 4v12M6 10l6 6 6-6M5 20h14";
    private const string IconUndo = "M9 14L4 9l5-5 M4 9h10a6 6 0 0 1 0 12h-3";
    private const string IconRedo = "M15 14l5-5-5-5 M20 9H10a6 6 0 0 0 0 12h3";

    private static Control LineIcon(string data, double size = 22) => new Viewbox
    {
        Width = size,
        Height = size,
        Child = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            StrokeThickness = 1.8,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            [!Shape.StrokeProperty] = new Avalonia.Data.Binding("Foreground") { RelativeSource = new Avalonia.Data.RelativeSource(Avalonia.Data.RelativeSourceMode.FindAncestor) { AncestorType = typeof(ContentControl) } },
        },
    };

    /// <summary>Builds the rail and the header's icon buttons. Called once from the constructor.</summary>
    private void SetUpShell()
    {
        foreach (var (label, icon, tab, tip) in new[]
        {
            ("Builds", IconBuilds, 0, "Your builds: open, create, import"),
            ("Tree", IconTree, 1, "Passive tree"),
            ("Items", IconItems, 2, "Items and gear"),
            ("Skills", IconSkills, 3, "Skills and gems"),
            ("Config", IconConfig, 4, "Configuration: enemy, buffs, charges"),
            ("Calcs", IconCalcs, 7, "Calculations: every number PoB works out, with breakdowns"),
            ("Compare", IconCompare, 6, "Compare with another build and see where yours can improve"),
            ("Notes", IconNotes, 5, "Notes"),
        })
        {
            var button = NavButton(label, icon, tip);
            button.Click += (_, _) => MainTabs.SelectedIndex = tab;
            _navButtons.Add((button, tab));
            NavItems.Children.Add(button);
        }
        var import = NavButton("Import", IconImport, "Import a character from your Path of Exile profile (Ctrl+I)");
        import.Click += (_, _) => ImportPanel.Open();
        NavBottom.Children.Add(import);
        var settings = NavButton("Settings", IconSettings, "Settings, updates and About");
        settings.Click += (_, _) => MainTabs.SelectedIndex = 8;
        _navButtons.Add((settings, 8));
        NavBottom.Children.Add(settings);

        UndoButton.Content = LineIcon(IconUndo, 18);
        RedoButton.Content = LineIcon(IconRedo, 18);
        MainTabs.SelectionChanged += (_, _) => UpdateNav();
        UpdateNav();
    }

    private static Button NavButton(string label, string icon, string tip)
    {
        var content = new StackPanel { Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(LineIcon(icon));
        content.Children.Add(new TextBlock { Text = label, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new Button
        {
            Content = content,
            Width = 72,
            Padding = new Thickness(0, 9),
            CornerRadius = new CornerRadius(10),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Palette.Brush(Palette.TextQuiet),
        };
        ToolTip.SetTip(button, tip);
        ToolTip.SetPlacement(button, PlacementMode.Right);
        return button;
    }

    private void UpdateNav()
    {
        foreach (var (button, tab) in _navButtons)
        {
            var active = MainTabs.SelectedIndex == tab;
            button.Background = active ? Palette.Brush(Color.Parse("#2A2113")) : Brushes.Transparent;
            button.Foreground = Palette.Brush(active ? Color.Parse("#F3C277") : Palette.TextQuiet);
            button.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    /// <summary>The header: build name, unsaved marker, class and main skill.</summary>
    private void UpdateHeader(BuildSummary? summary = null)
    {
        if (summary is not null) _headerSummary = summary;
        var s = _headerSummary;
        BuildTitle.Text = _buildName.Length > 0 ? _buildName : s is null ? "No build open" : "Unsaved build";
        UnsavedMark.IsVisible = _dirty;
        if (s is null) return;
        var ascendancy = s.Ascendancy is { Length: > 0 } a && a != "None" ? a : null;
        var parts = new List<string> { $"Level {s.Level} {ascendancy ?? s.ClassName}" };
        if (ascendancy is not null && s.ClassName is { } cls) parts.Add(cls);
        if (s.MainSkill is { } skill) parts.Add(skill);
        BuildSubtitle.Text = string.Join(" · ", parts);
        var name = ascendancy ?? s.ClassName ?? "N";
        AvatarText.Text = name.Length >= 2 ? name[..2].ToUpperInvariant() : name.ToUpperInvariant();
    }

    // ---- Stats sidebar ---------------------------------------------------------

    /// <summary>The four big numbers at the top: damage, life, hit pool and energy shield (or what the build has).</summary>
    private static readonly (string[] Stats, string Label, string Colour)[] HeadlineCards =
    [
        (["FullDPS", "CombinedDPS", "TotalDPS", "TotalDotDPS", "TotalDot", "AverageDamage"], "Damage", "#F3C277"),
        (["Life"], "Life", "#E5736B"),
        (["TotalEHP"], "Effective Hit Pool", "#E6E8EB"),
        (["EnergyShield", "Mana", "Ward"], "Energy Shield", "#8FB8F0"),
    ];

    private static readonly (string Stat, string Label, string Colour)[] Resistances =
    [
        ("FireResist", "Fire", "#D9583B"),
        ("ColdResist", "Cold", "#4E8FD9"),
        ("LightningResist", "Lightning", "#E0C246"),
        ("ChaosResist", "Chaos", "#A66BD6"),
    ];

    /// <summary>A name for one of PoB's sidebar groups, from the stats in it.</summary>
    private static string GroupName(IReadOnlyList<StatRow> stats)
    {
        bool Has(params string[] keys) => stats.Any(s => keys.Any(k => s.Stat.Contains(k, StringComparison.Ordinal)));
        if (Has("DPS", "AverageDamage", "AverageHit", "Speed", "CritChance")) return "Offence";
        if (Has("Cost")) return "Costs";
        if (Has("Str", "Dex", "Int", "Devotion")) return "Attributes";
        if (Has("TotalEHP", "MaximumHitTaken")) return "Hit pool";
        if (Has("EnergyShield")) return "Energy Shield";
        if (Has("Life")) return "Life";
        if (Has("Mana")) return "Mana";
        if (Has("Ward")) return "Ward";
        if (Has("Rage", "Charges", "Charge")) return "Charges";
        if (Has("Degen", "Recovery")) return "Recovery";
        if (Has("Resist")) return "Resistances";
        if (Has("Evasion", "Armour", "Block", "Suppression", "Avoid", "Dodge", "DamageReduction")) return "Defences";
        return "Other";
    }

    private void BuildSidebar(BuildSummary summary)
    {
        StatsPanel.Children.Clear();
        var player = summary.Stats.Where(s => !s.IsMinion).ToList();
        var minion = summary.Stats.Where(s => s.IsMinion).ToList();

        // Headline cards (minion builds: the minion's damage).
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 10, Margin = new Thickness(0, 0, 0, 16) };
        var index = 0;
        foreach (var (keys, label, colour) in HeadlineCards)
        {
            var source = index == 0 && minion.Count > 0 ? minion : player;
            var stat = keys.Select(k => source.FirstOrDefault(s => s.Stat == k)).FirstOrDefault(s => s is not null && s.Display != "0");
            var card = HeadlineCard(stat, index == 0 && minion.Count > 0 ? "Minion damage" : stat?.Label ?? label, colour);
            Grid.SetColumn(card, index % 2);
            Grid.SetRow(card, index / 2);
            cards.Children.Add(card);
            index++;
        }
        StatsPanel.Children.Add(cards);

        // Resistances as bars.
        var resists = Resistances.Select(r => (Def: r, Row: player.FirstOrDefault(s => s.Stat == r.Stat))).Where(r => r.Row is not null).ToList();
        if (resists.Count > 0)
        {
            StatsPanel.Children.Add(SectionLabel("RESISTANCES"));
            foreach (var (def, row) in resists) StatsPanel.Children.Add(ResistBar(def.Label, def.Colour, row!));
            StatsPanel.Children.Add(new Border { Height = 10 });
        }

        // PoB's groups, named and collapsible; consecutive groups with one name are merged.
        var groups = new List<(string Name, List<StatRow> Stats)>();
        foreach (var block in player.GroupBy(s => s.Group))
        {
            var name = GroupName(block.ToList());
            if (groups.Count > 0 && groups[^1].Name == name) groups[^1].Stats.AddRange(block);
            else groups.Add((name, block.ToList()));
        }
        if (minion.Count > 0) groups.Insert(0, ("Minion", minion));
        foreach (var (name, stats) in groups) StatsPanel.Children.Add(StatGroup(name, stats));
    }

    private Control HeadlineCard(StatRow? stat, string label, string colour)
    {
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(new TextBlock
        {
            Text = stat is null ? "–" : Compact(stat),
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = Palette.Brush(Color.Parse(colour)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var card = new Border
        {
            Background = Palette.Brush(Color.Parse("#1B2028")),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10),
            Child = content,
        };
        if (stat is { CanBreakDown: true })
        {
            card.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(card, $"{stat.Label}: {stat.Display}\nClick to see how PoB calculates this");
            card.PointerEntered += (_, _) => card.Background = Palette.Brush(Color.Parse("#232A33"));
            card.PointerExited += (_, _) => card.Background = Palette.Brush(Color.Parse("#1B2028"));
            card.PointerPressed += async (_, _) => await ShowBreakdownAsync(stat);
        }
        else if (stat is not null)
        {
            ToolTip.SetTip(card, $"{stat.Label}: {stat.Display}");
        }
        return card;
    }

    /// <summary>A big number shortened for a card: 3,806,313 becomes 3.81M; small numbers stay as PoB shows them.</summary>
    private static string Compact(StatRow stat)
    {
        if (stat.Value.ValueKind != System.Text.Json.JsonValueKind.Number) return stat.Display;
        var v = stat.Value.GetDouble();
        if (Math.Abs(v) >= 1e9) return (v / 1e9).ToString("0.##") + "B";
        if (Math.Abs(v) >= 1e6) return (v / 1e6).ToString("0.##") + "M";
        if (Math.Abs(v) >= 1e5) return (v / 1e3).ToString("0.#") + "k";
        return stat.Display;
    }

    private static TextBlock SectionLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = Palette.Brush(Palette.TextQuiet),
        Margin = new Thickness(0, 0, 0, 6),
        LetterSpacing = 0.6,
    };

    private Control ResistBar(string label, string colour, StatRow row)
    {
        var value = row.Value.ValueKind == System.Text.Json.JsonValueKind.Number ? row.Value.GetDouble() : 0;
        var fill = Math.Clamp(value / 75.0, 0, 1);
        var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
        track.Children.Add(new Border { Background = Palette.Brush(Color.Parse("#2A3038")), CornerRadius = new CornerRadius(4) });
        var bar = new Border { Background = Palette.Brush(Color.Parse(colour)), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, e) => bar.Width = e.NewSize.Width * fill;
        track.Children.Add(bar);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("74,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 3) };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Palette.Brush(Palette.Text), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(track, 1);
        grid.Children.Add(track);
        var text = new TextBlock
        {
            Text = row.Display,
            FontSize = 13,
            Foreground = Palette.Brush(value < 75 && label != "Chaos" ? Color.Parse("#E5736B") : Palette.Text),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 44,
            TextAlignment = TextAlignment.Right,
        };
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);
        var holder = new Border { Child = grid, Background = Brushes.Transparent, Padding = new Thickness(0) };
        if (row.CanBreakDown)
        {
            holder.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(holder, $"{row.Label}: {row.Display}\nClick to see how PoB calculates this");
            holder.PointerPressed += async (_, _) => await ShowBreakdownAsync(row);
        }
        return holder;
    }

    private Control StatGroup(string name, List<StatRow> stats)
    {
        var body = new StackPanel { Spacing = 1, Margin = new Thickness(0, 2, 0, 8) };
        foreach (var stat in stats) body.Children.Add(StatRowControl(stat));
        var collapsed = _collapsedGroups.Contains(name);
        body.IsVisible = !collapsed;

        var arrow = new TextBlock { Text = collapsed ? "▸" : "▾", FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        headerGrid.Children.Add(new TextBlock
        {
            Text = name == "Minion" ? "Minion" : name,
            FontSize = 13.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(name == "Minion" ? Palette.Minion : Palette.Text),
        });
        Grid.SetColumn(arrow, 1);
        headerGrid.Children.Add(arrow);
        var header = new Border
        {
            Child = headerGrid,
            Padding = new Thickness(4, 9),
            Margin = new Thickness(-4, 0),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(header, collapsed ? "Show these stats" : "Hide these stats");
        header.PointerPressed += (_, _) =>
        {
            var hide = body.IsVisible;
            body.IsVisible = !hide;
            arrow.Text = hide ? "▸" : "▾";
            ToolTip.SetTip(header, hide ? "Show these stats" : "Hide these stats");
            if (hide) _collapsedGroups.Add(name); else _collapsedGroups.Remove(name);
        };
        var group = new StackPanel();
        group.Children.Add(header);
        group.Children.Add(body);
        return group;
    }
}
