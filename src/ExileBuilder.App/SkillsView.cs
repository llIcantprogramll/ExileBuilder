using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Skills tab can ask the window to do. Group and gem numbers are 1-based, as in PoB.</summary>
public interface ISkillEditor
{
    IReadOnlyList<GemListEntry> GemList { get; }
    Task SetMainSkillAsync(int group);
    Task SetMainSkillAsync(int group, int? skill, int? part, int? stages);
    Task SetGemAsync(int group, int gem, int? level = null, int? quality = null, bool? enabled = null);
    Task AddGemAsync(int group, string gemId);
    Task RemoveGemAsync(int group, int gem);
    Task SetGroupAsync(int group, bool? enabled = null, bool? includeInFullDps = null);
    Task AddGroupAsync();
    Task RemoveGroupAsync(int group);
}

/// <summary>
/// The build's socket groups and gems, editable: gem level and quality, turning
/// gems and groups on and off, adding and removing gems and groups, and choosing
/// the main skill. Groups granted by items are shown but can't be edited.
/// </summary>
public sealed class SkillsView : ScrollViewer
{
    // Use the standard ScrollViewer look and behaviour (its template provides the
    // scrolling). Without this, a ScrollViewer subclass gets no template in
    // Avalonia 12 and its content can't be scrolled.
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public SkillsView()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        Background = Palette.Brush(Palette.Background);
        ShowEmpty("Load a build to see its skills.");
    }

    public void ShowEmpty(string message) =>
        Content = new TextBlock { Text = message, Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(20) };

    public void Show(BuildSkills skills, ISkillEditor editor)
    {
        var scroll = Offset;
        var root = new StackPanel { Margin = new Thickness(16, 12, 16, 24), Spacing = 8 };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new TextBlock
        {
            Text = "SOCKET GROUPS",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(Palette.TextQuiet),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        });
        var addGroup = new Button { Content = "New socket group", FontSize = 12, Padding = new Thickness(10, 4) };
        addGroup.Click += async (_, _) => await editor.AddGroupAsync();
        Grid.SetColumn(addGroup, 1);
        header.Children.Add(addGroup);
        root.Children.Add(header);

        if (skills.Groups.Count == 0)
        {
            root.Children.Add(new TextBlock { Text = "This build has no socket groups yet.", Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(2, 8) });
        }
        // Grouped by the item the gems are socketed in, in equipment order.
        foreach (var section in skills.Groups
            .GroupBy(g => g.Slot ?? (g.Source is not null ? "~granted" : "~none"))
            .OrderBy(g => SlotOrder(g.Key)))
        {
            root.Children.Add(SectionHeader(section.Key, section.First()));
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var group in section.OrderByDescending(g => g.IsMain)) wrap.Children.Add(GroupCard(group, editor));
            root.Children.Add(wrap);
        }
        Content = root;
        // Keep the scroll position when the list is rebuilt after an edit.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => Offset = scroll, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private static readonly string[] EquipmentOrder =
        ["Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Ring 3", "Belt", "Weapon 1 Swap", "Weapon 2 Swap"];

    private static int SlotOrder(string slot) => slot switch
    {
        "~granted" => 200,
        "~none" => 300,
        _ => Array.IndexOf(EquipmentOrder, slot) is var i and >= 0 ? i : 100,
    };

    /// <summary>"BODY ARMOUR  Rift Keep   R-W-W-B-W W  (5-link)".</summary>
    private static Control SectionHeader(string slot, SkillGroup first)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 12, 0, 2) };
        var title = slot switch
        {
            "~granted" => "GRANTED BY ITEMS",
            "~none" => "NOT IN AN ITEM",
            _ => slot.ToUpperInvariant(),
        };
        row.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Accent), VerticalAlignment = VerticalAlignment.Center });
        if (first.SlotItem is { } item)
        {
            row.Children.Add(new TextBlock { Text = item, FontSize = 12.5, Foreground = Palette.Brush(Palette.Text), VerticalAlignment = VerticalAlignment.Center });
        }
        if (first.SlotSockets is { } sockets)
        {
            var text = new TextBlock { FontSize = 12.5, FontFamily = new FontFamily("Consolas, Menlo, monospace"), VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in sockets)
            {
                text.Inlines!.Add(new Avalonia.Controls.Documents.Run(c.ToString())
                {
                    Foreground = Palette.Brush(c switch
                    {
                        'R' => Color.Parse("#E0605A"),
                        'G' => Color.Parse("#6CC46A"),
                        'B' => Color.Parse("#5C9BE8"),
                        'W' => Color.Parse("#E6E6E6"),
                        'A' => Color.Parse("#8A8F99"),
                        _ => Palette.TextQuiet,
                    }),
                });
            }
            row.Children.Add(text);
            var links = sockets.Split(' ').Max(part => part.Split('-').Length);
            if (links > 1)
            {
                row.Children.Add(new TextBlock { Text = $"{links}-link", FontSize = 11.5, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center });
            }
        }
        return row;
    }

    private static Control GroupCard(SkillGroup group, ISkillEditor editor)
    {
        var editable = group.Source is null;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 10, 12, 4) };
        var titles = new StackPanel { Spacing = 1 };
        titles.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(group.Label) ? "New socket group" : group.Label,
            Foreground = Palette.Brush(group.IsMain ? Palette.Accent : Palette.Text),
            FontWeight = FontWeight.SemiBold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        });
        var where = new List<string>();
        if (!editable) where.Add("granted by an item");
        if (where.Count > 0)
        {
            titles.Children.Add(new TextBlock { Text = string.Join(" · ", where), Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 11 });
        }
        header.Children.Add(titles);

        Control? action = null;
        if (group.IsMain)
        {
            action = new Border
            {
                Background = Palette.Brush(Palette.AccentSoft),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 3),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = "MAIN SKILL", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Accent) },
            };
        }
        else if (group.Enabled && group.ActiveSkills is { Count: > 0 })
        {
            var button = new Button { Content = "Make main skill", FontSize = 12, Padding = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Top };
            button.Click += async (_, _) => { button.IsEnabled = false; await editor.SetMainSkillAsync(group.Index); };
            action = button;
        }
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            action.Margin = new Thickness(8, 0, 0, 0);
            header.Children.Add(action);
        }

        // The main skill's options, as PoB's sidebar has them: which of the group's skills to
        // count (e.g. Blight or Vaal Blight), its part (e.g. "Maximum Sustainable Stacks") and stages.
        Control? options = group.IsMain ? MainSkillOptions(group, editor) : null;

        // Group switches: enabled, Full DPS, remove.
        var switches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(12, 0, 12, 6) };
        var enabled = SmallCheck("Enabled", group.Enabled);
        enabled.IsCheckedChanged += async (_, _) => await editor.SetGroupAsync(group.Index, enabled: enabled.IsChecked == true);
        switches.Children.Add(enabled);
        var fullDps = SmallCheck("Include in Full DPS", group.IncludeInFullDps);
        fullDps.IsCheckedChanged += async (_, _) => await editor.SetGroupAsync(group.Index, includeInFullDps: fullDps.IsChecked == true);
        switches.Children.Add(fullDps);
        if (editable)
        {
            var remove = LinkButton("Remove group");
            remove.Click += async (_, _) => await editor.RemoveGroupAsync(group.Index);
            switches.Children.Add(remove);
        }

        var gems = new StackPanel { Spacing = 3, Margin = new Thickness(12, 4, 12, 8) };
        if (editable && group.Gems.Count > 0) gems.Children.Add(ColumnHeadings());
        for (var i = 0; i < group.Gems.Count; i++)
        {
            gems.Children.Add(GemRow(group, i + 1, group.Gems[i], editor, editable));
        }
        if (editable)
        {
            gems.Children.Add(AddGemBox(group, editor));
        }

        return new Border
        {
            Width = 420,
            Margin = new Thickness(0, 0, 10, 10),
            CornerRadius = new CornerRadius(6),
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(group.IsMain ? Palette.AccentSoft : Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            Opacity = group.Enabled ? 1 : 0.6,
            Child = options is null
                ? new StackPanel { Children = { header, switches, gems } }
                : new StackPanel { Children = { header, options, switches, gems } },
        };
    }

    /// <summary>
    /// The main group's skill choices: which skill is counted, its part, and its stage count.
    /// Null when the group has none of these.
    /// </summary>
    private static Control? MainSkillOptions(SkillGroup group, ISkillEditor editor)
    {
        var skills = group.ActiveSkills ?? [];
        if (skills.Count <= 1 && group.Parts is not { Count: > 1 } && group.Stages is null) return null;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(12, 2, 12, 6),
            RowSpacing = 4,
            ColumnSpacing = 8,
        };
        var row = 0;
        void Add(string label, Control control)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(text);
            grid.Children.Add(control);
            row++;
        }
        ComboBox Choice(IReadOnlyList<string> items, int selected) => new()
        {
            ItemsSource = items.ToList(),
            SelectedIndex = Math.Clamp(selected - 1, 0, items.Count - 1),
            FontSize = 12,
            MinHeight = 28,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        if (skills.Count > 1)
        {
            var skill = Choice(skills, group.MainActiveSkill);
            ToolTip.SetTip(skill, "Which of this group's skills the stats are for (Path of Building's \"Main skill\").");
            skill.SelectionChanged += async (_, _) =>
            {
                if (skill.SelectedIndex >= 0 && skill.SelectedIndex + 1 != group.MainActiveSkill)
                    await editor.SetMainSkillAsync(group.Index, skill.SelectedIndex + 1, null, null);
            };
            Add("Count", skill);
        }
        if (group.Parts is { Count: > 1 } parts)
        {
            var part = Choice(parts, group.Part ?? 1);
            ToolTip.SetTip(part, "The skill's mode, as Path of Building calculates it.");
            part.SelectionChanged += async (_, _) =>
            {
                if (part.SelectedIndex >= 0 && part.SelectedIndex + 1 != (group.Part ?? 1))
                    await editor.SetMainSkillAsync(group.Index, null, part.SelectedIndex + 1, null);
            };
            Add("Mode", part);
        }
        if (group.Stages is { } stages)
        {
            var box = new TextBox { Text = stages.ToString(), FontSize = 12, MinHeight = 28, Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
            ToolTip.SetTip(box, "Stages or stacks to calculate with. Press Enter to apply.");
            async Task Apply()
            {
                if (int.TryParse(box.Text, out var value) && value > 0 && value != stages)
                    await editor.SetMainSkillAsync(group.Index, null, null, value);
            }
            box.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await Apply(); };
            box.LostFocus += async (_, _) => await Apply();
            Add("Stages", box);
        }
        return grid;
    }

    private static CheckBox SmallCheck(string label, bool isChecked) => new()
    {
        Content = new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet) },
        IsChecked = isChecked,
        MinHeight = 24,
        Padding = new Thickness(4, 0, 0, 0),
    };

    private static Button LinkButton(string label) => new()
    {
        Content = label,
        FontSize = 12,
        Padding = new Thickness(6, 2),
        Background = Brushes.Transparent,
        Foreground = Palette.Brush(Color.Parse("#E5736B")),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Color GemColor(int? color) => color switch
    {
        1 => Color.Parse("#C85050"),
        2 => Color.Parse("#6FB35F"),
        3 => Color.Parse("#5C8FD6"),
        _ => Color.Parse("#C8C8C8"),
    };

    // Widths shared by the gem rows and their column headings, so the headings sit over the boxes.
    private const double LevelWidth = 44, QualityWidth = 56, RemoveWidth = 26, BoxGap = 4;

    /// <summary>"Level" and "Quality" over the two number boxes of each gem.</summary>
    private static Control ColumnHeadings()
    {
        TextBlock Heading(string text, double width, string tip)
        {
            var heading = new TextBlock
            {
                Text = text,
                Width = width,
                FontSize = 10.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(Palette.TextQuiet),
                TextAlignment = TextAlignment.Center,
            };
            ToolTip.SetTip(heading, tip);
            return heading;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = BoxGap };
        row.Children.Add(Heading("LEVEL", LevelWidth, "Gem level"));
        row.Children.Add(Heading("QUALITY", QualityWidth, "Gem quality, in percent"));
        row.Children.Add(new Border { Width = RemoveWidth });
        return row;
    }

    private static Control GemRow(SkillGroup group, int index, GemInfo gem, ISkillEditor editor, bool editable)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            Margin = new Thickness(gem.Support ? 14 : 0, 0, 0, 0),
        };
        var enabled = new CheckBox { IsChecked = gem.Enabled, IsEnabled = editable, MinHeight = 22, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0) };
        ToolTip.SetTip(enabled, gem.Enabled ? "Turn this gem off" : "Turn this gem on");
        enabled.IsCheckedChanged += async (_, _) => await editor.SetGemAsync(group.Index, index, enabled: enabled.IsChecked == true);
        row.Children.Add(enabled);

        var dot = new Ellipse
        {
            Width = gem.Support ? 7 : 9,
            Height = gem.Support ? 7 : 9,
            Fill = Palette.Brush(GemColor(gem.Color)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        Grid.SetColumn(dot, 1);
        row.Children.Add(dot);

        var name = new TextBlock
        {
            Text = gem.Name ?? "?",
            Foreground = Palette.Brush(gem.Error is not null ? Color.Parse("#E5736B") : gem.Support ? Palette.TextQuiet : Palette.Text),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextDecorations = gem.Enabled ? null : TextDecorations.Strikethrough,
            Opacity = gem.Enabled ? 1 : 0.5,
        };
        if (gem.Error is not null) ToolTip.SetTip(name, gem.Error);
        Grid.SetColumn(name, 2);
        row.Children.Add(name);

        if (editable)
        {
            var level = NumberBox(gem.Level, "Lv", gem.MaxLevel is { } max ? $"Gem level (1 to {max})" : "Gem level", LevelWidth);
            level.Commit += async value => await editor.SetGemAsync(group.Index, index, level: value);
            Grid.SetColumn(level.Box, 3);
            row.Children.Add(level.Box);

            var quality = NumberBox(gem.Quality ?? 0, "0", "Gem quality, in percent", QualityWidth, suffix: "%");
            quality.Commit += async value => await editor.SetGemAsync(group.Index, index, quality: value);
            quality.Box.Margin = new Thickness(BoxGap, 0, 0, 0);
            Grid.SetColumn(quality.Box, 4);
            row.Children.Add(quality.Box);

            var remove = new Button
            {
                Content = "×",
                FontSize = 14,
                Width = RemoveWidth,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(BoxGap, 0, 0, 0),
                Background = Brushes.Transparent,
                Foreground = Palette.Brush(Palette.TextQuiet),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(remove, "Remove this gem");
            remove.Click += async (_, _) => await editor.RemoveGemAsync(group.Index, index);
            Grid.SetColumn(remove, 5);
            row.Children.Add(remove);
        }
        else
        {
            var levels = new TextBlock
            {
                Text = gem.Quality is > 0 ? $"Level {gem.Level} · {gem.Quality}% quality" : $"Level {gem.Level}",
                Foreground = Palette.Brush(Palette.TextQuiet),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            Grid.SetColumn(levels, 3);
            row.Children.Add(levels);
        }
        return row;
    }

    /// <summary>A small number box that reports a new value when the user presses Enter or leaves the box.</summary>
    private sealed class NumberField
    {
        public required TextBox Box { get; init; }
        public event Func<int, Task>? Commit;
        public async Task RaiseAsync(int value) { if (Commit is not null) await Commit(value); }
    }

    private static NumberField NumberBox(int? value, string placeholder, string tip, double width, string? suffix = null)
    {
        var box = new TextBox
        {
            Text = value?.ToString() ?? "",
            PlaceholderText = placeholder,
            Width = width,
            InnerRightContent = suffix is null ? null : new TextBlock
            {
                Text = suffix,
                FontSize = 11,
                Foreground = Palette.Brush(Palette.TextQuiet),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            },
            MinWidth = 0,
            MinHeight = 24,
            Height = 26,
            Padding = new Thickness(6, 2),
            FontSize = 12,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(box, tip);
        var field = new NumberField { Box = box };
        var original = value;
        async Task CommitIfChanged()
        {
            if (int.TryParse(box.Text, out var parsed) && parsed != original)
            {
                original = parsed;
                await field.RaiseAsync(parsed);
            }
            else if (!int.TryParse(box.Text, out _))
            {
                box.Text = original?.ToString() ?? "";
            }
        }
        box.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await CommitIfChanged(); }
            else if (e.Key == Key.Escape) { box.Text = original?.ToString() ?? ""; }
        };
        box.LostFocus += async (_, _) => await CommitIfChanged();
        return field;
    }

    private static Control AddGemBox(SkillGroup group, ISkillEditor editor)
    {
        var byName = new Dictionary<string, GemListEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var gem in editor.GemList)
        {
            var label = gem.Support ? $"{gem.Name} Support" : gem.Name;
            byName.TryAdd(label, gem);
        }
        var box = new AutoCompleteBox
        {
            ItemsSource = byName.Keys.ToList(),
            FilterMode = AutoCompleteFilterMode.Contains,
            MinimumPrefixLength = 2,
            MaxDropDownHeight = 260,
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = 12.5,
        };
        box.PlaceholderText = "Add a gem: type its name";
        var adding = false;
        async Task AddSelected()
        {
            // Enter and closing the drop-down can both fire for one pick; add the gem once.
            if (adding) return;
            var text = (box.SelectedItem as string) ?? box.Text;
            if (text is not null && byName.TryGetValue(text.Trim(), out var gem))
            {
                adding = true;
                await editor.AddGemAsync(group.Index, gem.Id);
            }
        }
        box.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await AddSelected(); }
        };
        box.DropDownClosed += async (_, _) =>
        {
            if (box.SelectedItem is string) await AddSelected();
        };
        return box;
    }
}
