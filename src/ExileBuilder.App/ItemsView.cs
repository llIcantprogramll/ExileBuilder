using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Items tab can ask the window to do.</summary>
public interface IItemEditor
{
    Task<ItemPreview?> PreviewItemAsync(string text, bool exact = false);
    Task EquipItemAsync(string text, string slot, bool exact = false);
    Task<ItemEditResult?> EditItemAsync(string text, IEnumerable<ItemEdit> ops);
    Task<ItemEditOptions?> GetItemEditOptionsAsync(string text, string kind, string? source, string? skill);
    Task<ItemEditRanking?> RankItemEditsAsync(string text, string? slot, string stat, IEnumerable<ItemEdit> candidates);
    Task<TradeSlots?> GetTradeSlotsAsync();
    Task<TradeQuery?> BuildTradeQueryAsync(TradeOptions options);
    Task UnequipItemAsync(string slot);
    Task EquipSavedItemAsync(int id, string slot);
    Task<string?> ReadClipboardTextAsync();
    Task<UniqueDatabase?> GetUniqueDatabaseAsync();
    Task<UniqueRanking?> RankUniquesAsync(IEnumerable<string> names, string stat);
    Task<CraftBases?> GetCraftBasesAsync();
    Task<CraftResult?> CraftAsync(CraftRecipe recipe);
    Task<CraftRanking?> RankCraftModsAsync(CraftRecipe recipe, string stat, IEnumerable<string> mods);
}

/// <summary>
/// The build's equipped items as cards, grouped into equipment, weapon swap,
/// flasks, jewels and other, with a "Try an item" panel at the top for pasting
/// an item, seeing what it would change in each slot, and equipping it.
/// </summary>
public sealed class ItemsView : ScrollViewer
{
    // Use the standard ScrollViewer look and behaviour (its template provides the
    // scrolling). Without this, a ScrollViewer subclass gets no template in
    // Avalonia 12 and its content can't be scrolled.
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    private readonly StackPanel _root = new() { Margin = new Thickness(16, 12, 16, 24), Spacing = 6 };
    private readonly StackPanel _sections = new() { Spacing = 6 };
    private readonly StackPanel _preview = new() { Spacing = 8 };
    private readonly TextBox _pasteBox = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 96,
        FontSize = 12,
        FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"),
        PlaceholderText = "Paste an item here: copy it in game with Ctrl+C, or copy its text from a trade site",
    };
    private readonly PaperDoll _doll = new();
    private readonly StackPanel _details = new() { Width = 350, Margin = new Thickness(18, 0, 0, 0) };
    private IReadOnlyList<EquippedItem> _slots = [];
    private string? _selectedSlot;
    private bool _figure = true;
    private Border? _tryPanel;
    private readonly UniqueBrowser _uniques = new() { IsVisible = false };
    private string _previewLabel = "Pasted item";
    private readonly RareCrafter _crafter = new() { IsVisible = false };
    private readonly ItemEditor _itemEditor = new() { IsVisible = false };
    private readonly TradePanel _trade = new() { IsVisible = false };

    internal TradePanel Trade => _trade;

    /// <summary>Switches to the trade search (for the snapshot tool).</summary>
    internal async Task ShowTradeAsync()
    {
        _setMode?.Invoke(4);
        if (_editor is not null) await _trade.OpenAsync(_editor);
    }
    private bool _previewExact;

    internal ItemEditor Editor => _itemEditor;

    /// <summary>The items shown.</summary>
    internal BuildItems? Items { get; private set; }

    /// <summary>Opens an equipped item in the item editor (Try an item panel).</summary>
    internal async void EditEquipped(EquippedItem equipped)
    {
        if (_editor is null || equipped.Item.Raw is null) return;
        _setMode?.Invoke(3);
        _tryPanel?.BringIntoView();
        var stats = (await _editor.GetCraftBasesAsync())?.SortStats ?? [];
        await _itemEditor.OpenAsync(_editor, equipped.Slot, equipped.Item.Raw, stats);
    }
    private Action<int>? _setMode;

    /// <summary>Switches to the unique database (for the snapshot tool).</summary>
    internal async Task ShowUniquesAsync()
    {
        _setMode?.Invoke(1);
        if (_editor is not null) await _uniques.OpenAsync(_editor);
    }

    /// <summary>Switches to crafting a rare (for the snapshot tool).</summary>
    internal async Task ShowCrafterAsync()
    {
        _setMode?.Invoke(2);
        if (_editor is not null) await _crafter.OpenAsync(_editor);
    }

    internal RareCrafter Crafter => _crafter;
    private IItemEditor? _editor;
    private string? _previewText;
    private static readonly HashSet<string> EquipmentSlots =
        ["Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Amulet", "Ring 1", "Ring 2", "Ring 3", "Belt"];

    public ItemsView()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        Background = Palette.Brush(Palette.Background);
        ShowEmpty("Load a build to see its items.");
        _doll.Hovered += hovered => ShowDetails(hovered ?? _doll.ItemIn(_selectedSlot ?? ""), hovered is null ? _selectedSlot : hovered.Slot);
        _doll.Clicked += (slot, equipped) =>
        {
            _selectedSlot = slot.Replace(" Swap", "");
            _doll.Show(_slots, slot);
            ShowDetails(equipped, slot);
        };
    }

    /// <summary>The item card for the selected (or pointed-at) slot, beside the figure.</summary>
    private void ShowDetails(EquippedItem? equipped, string? slot)
    {
        _details.Children.Clear();
        if (equipped is not null)
        {
            var card = ItemCard(equipped, _editor, EditEquipped);
            card.Margin = new Thickness(0);
            _details.Children.Add(card);
            return;
        }
        _details.Children.Add(new TextBlock
        {
            Text = slot is null ? "Point at an item to see its details; click to keep it here."
                : $"{slot.Replace(" Swap", " (weapon swap)")} is empty. To fill it, paste an item in Try an item above and choose Equip here.",
            Foreground = Palette.Brush(Palette.TextQuiet),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8),
        });
    }

    /// <summary>The "Figure | Cards" switch for how equipment is shown.</summary>
    private Control LayoutSwitch(IItemEditor? editor, BuildItems items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 4, 0, 2) };
        row.Children.Add(new TextBlock { Text = _figure ? "EQUIPMENT" : "LAYOUT", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) });
        foreach (var (label, figure) in new[] { ("Figure", true), ("Cards", false) })
        {
            var button = new Button { Content = label, FontSize = 11.5, Padding = new Thickness(10, 2) };
            if (_figure == figure) button.Classes.Add("accent");
            ToolTip.SetTip(button, figure ? "Show the gear laid out like the in-game equipment screen" : "Show every item as a full card");
            button.Click += (_, _) =>
            {
                if (_figure == figure) return;
                _figure = figure;
                Show(items, editor);
            };
            row.Children.Add(button);
        }
        return row;
    }

    public void ShowEmpty(string message) =>
        Content = new TextBlock { Text = message, Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(20) };

    /// <summary>Shows the equipped items. With an editor, also offers pasting, previewing and removing items.</summary>
    public void Show(BuildItems items, IItemEditor? editor = null)
    {
        _editor = editor;
        Items = items;
        _uniques.BuildChanged();
        _ = _crafter.BuildChangedAsync();
        if (Content != _root)
        {
            _root.Children.Clear();
            if (editor is not null)
            {
                _tryPanel = TryItemPanel();
                _root.Children.Add(_tryPanel);
            }
            _root.Children.Add(_sections);
            Content = _root;
        }
        _sections.Children.Clear();
        if (items.Slots.Count == 0)
        {
            _sections.Children.Add(new TextBlock { Text = "This build has no items yet.", Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(2, 8) });
            return;
        }

        _slots = items.Slots;
        _sections.Children.Add(LayoutSwitch(editor, items));
        var used = new HashSet<EquippedItem>();
        if (_figure)
        {
            if (_selectedSlot is null || _doll.ItemIn(_selectedSlot) is null && items.Slots.All(i => i.Slot != _selectedSlot))
            {
                _selectedSlot = items.Slots.FirstOrDefault(i => i.Slot == "Body Armour")?.Slot
                    ?? items.Slots.FirstOrDefault(i => PaperDoll.Slots.Contains(i.Slot))?.Slot;
            }
            var shownSlot = _selectedSlot is "Weapon 1" or "Weapon 2" && _doll.ShowingSwap ? _selectedSlot + " Swap" : _selectedSlot;
            _doll.Show(items.Slots, shownSlot);
            ShowDetails(_doll.ItemIn(_selectedSlot ?? ""), _selectedSlot);
            var figureRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            (_doll.Parent as Panel)?.Children.Remove(_doll);
            (_details.Parent as Panel)?.Children.Remove(_details);
            figureRow.Children.Add(_doll);
            figureRow.Children.Add(_details);
            _sections.Children.Add(figureRow);
            used.UnionWith(items.Slots.Where(i => PaperDoll.Slots.Contains(i.Slot)));
        }

        var sections = new (string Title, Func<EquippedItem, bool> Match)[]
        {
            ("Equipment", s => s.WeaponSwap != true && EquipmentSlots.Contains(s.Slot)),
            ("Weapon swap", s => s.WeaponSwap == true),
            ("Flasks and tinctures", s => s.Slot.StartsWith("Flask", StringComparison.Ordinal)),
            ("Jewels", s => s.JewelNodeId is not null),
        };

        foreach (var (title, match) in sections)
        {
            var slots = items.Slots.Where(s => !used.Contains(s) && match(s)).ToList();
            AddSection(_sections, title, slots, used, editor);
        }
        AddSection(_sections, "Other", items.Slots.Where(s => !used.Contains(s)).ToList(), used, editor);
        AddSpareSection(items.Spare, editor);
    }

    /// <summary>
    /// Items saved in the build that aren't equipped. Path of Building lists these on the right of its
    /// Items tab: an imported character's own gear often ends up here when the build's author swapped
    /// in a different (often planned or crafted) item.
    /// </summary>
    private void AddSpareSection(IReadOnlyList<SpareItem>? spare, IItemEditor? editor)
    {
        if (spare is not { Count: > 0 }) return;
        _sections.Children.Add(new TextBlock
        {
            Text = $"SAVED IN THE BUILD, NOT EQUIPPED ({spare.Count})",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(Palette.TextQuiet),
            Margin = new Thickness(2, 14, 0, 0),
        });
        _sections.Children.Add(new TextBlock
        {
            Text = "These items are in the build but no slot holds them, so they don't count in the stats. Equip one to swap it in (you can undo this).",
            FontSize = 12,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 0, 0, 4),
        });
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var entry in spare)
        {
            var card = ItemCard(new EquippedItem("Not equipped", "Not equipped", null, null, entry.Item), null);
            if (editor is not null && entry.Fits is { Count: > 0 } fits
                && card.Child is StackPanel { Children.Count: 2 } panel && panel.Children[1] is StackPanel body)
            {
                var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                foreach (var slot in fits)
                {
                    var button = new Button { Content = $"Equip in {slot}", FontSize = 11.5, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 4, 4) };
                    button.Click += async (_, _) => { button.IsEnabled = false; await editor.EquipSavedItemAsync(entry.Item.Id, slot); };
                    row.Children.Add(button);
                }
                body.Children.Add(row);
            }
            wrap.Children.Add(card);
        }
        _sections.Children.Add(wrap);
    }

    /// <summary>Clears the pasted item and its preview (after equipping, or when a new build loads).</summary>
    public void ClearPreview()
    {
        _pasteBox.Text = "";
        _previewText = null;
        _preview.Children.Clear();
    }

    private Border TryItemPanel()
    {
        var paste = new Button { Content = "Paste from clipboard" };
        var preview = new Button { Content = "Compare", Classes = { "accent" } };
        var clear = new Button { Content = "Clear" };
        paste.Click += async (_, _) =>
        {
            if (_editor is null) return;
            var text = await _editor.ReadClipboardTextAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                _pasteBox.Text = text;
                await RunPreviewAsync();
            }
        };
        preview.Click += async (_, _) => await RunPreviewAsync();
        clear.Click += (_, _) => ClearPreview();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { paste, preview, clear } };
        var pasteHelp = new TextBlock
        {
            Text = "Copy an item in game (hover it and press Ctrl+C) or from a trade site, then paste it to see what it would change in each slot.",
            FontSize = 12.5,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
        };
        var pasteArea = new StackPanel { Spacing = 8, Children = { pasteHelp, _pasteBox, buttons } };

        // "Paste an item", "Unique database" or "Craft a rare": all feed the same comparison below.
        var pasteMode = new Button { Content = "Paste an item", Classes = { "accent" }, FontSize = 12 };
        var uniqueMode = new Button { Content = "Unique database", FontSize = 12 };
        var craftMode = new Button { Content = "Craft a rare", FontSize = 12 };
        var tradeMode = new Button { Content = "Trade search", FontSize = 12 };
        void SetMode(int mode)
        {
            pasteArea.IsVisible = mode == 0;
            _uniques.IsVisible = mode == 1;
            _crafter.IsVisible = mode == 2;
            _itemEditor.IsVisible = mode == 3;
            _trade.IsVisible = mode == 4;
            tradeMode.Classes.Set("accent", mode == 4);
            if (mode != 3) _preview.Children.Clear();
            pasteMode.Classes.Set("accent", mode == 0);
            uniqueMode.Classes.Set("accent", mode == 1);
            craftMode.Classes.Set("accent", mode == 2);
        }
        _setMode = SetMode;
        pasteMode.Click += (_, _) => SetMode(0);
        uniqueMode.Click += async (_, _) =>
        {
            SetMode(1);
            if (_editor is not null) await _uniques.OpenAsync(_editor);
        };
        tradeMode.Click += async (_, _) =>
        {
            SetMode(4);
            if (_editor is not null) await _trade.OpenAsync(_editor);
        };
        ToolTip.SetTip(tradeMode, "Build PoB's weighted trade site search for a slot");
        craftMode.Click += async (_, _) =>
        {
            SetMode(2);
            if (_editor is not null) await _crafter.OpenAsync(_editor);
        };
        ToolTip.SetTip(uniqueMode, "Browse every unique PoB knows, sorted by what it would do for this build");
        ToolTip.SetTip(craftMode, "Make a rare from any base with the prefixes and suffixes you choose");
        _uniques.Picked += async unique => await PreviewRawAsync(unique.Raw, "From the unique database");
        _crafter.Crafted += async raw => await PreviewRawAsync(raw, "Crafted rare");
        _itemEditor.Changed += async raw => await PreviewRawAsync(raw, "Edited item", exact: true);
        _itemEditor.Closed += () => SetMode(0);

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        header.Children.Add(new TextBlock { Text = "TRY AN ITEM", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        header.Children.Add(pasteMode);
        header.Children.Add(uniqueMode);
        header.Children.Add(craftMode);
        header.Children.Add(tradeMode);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(header);
        panel.Children.Add(pasteArea);
        panel.Children.Add(_uniques);
        panel.Children.Add(_crafter);
        panel.Children.Add(_itemEditor);
        panel.Children.Add(_trade);
        panel.Children.Add(_preview);
        return new Border
        {
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            Child = panel,
        };
    }

    /// <summary>Parses the pasted text and shows the item plus what it would do in each slot.</summary>
    public Task RunPreviewAsync() =>
        string.IsNullOrWhiteSpace(_pasteBox.Text) ? Task.CompletedTask : PreviewRawAsync(_pasteBox.Text, "Pasted item");

    /// <summary>Shows an item (pasted or from the database) and what it would do in each slot.</summary>
    public async Task PreviewRawAsync(string text, string label, bool exact = false)
    {
        if (_editor is null) return;
        _previewText = text;
        _previewLabel = label;
        _previewExact = exact;
        var result = await _editor.PreviewItemAsync(text, exact);
        _preview.Children.Clear();
        if (result is null) return;
        ShowPreview(result);
    }

    /// <summary>The unique browser (for the snapshot tool).</summary>
    internal UniqueBrowser Uniques => _uniques;

    /// <summary>Puts item text in the paste box (for tools and tests).</summary>
    public void SetPasteText(string text) => _pasteBox.Text = text;

    private void ShowPreview(ItemPreview result)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 6, 0, 0) };
        var card = ItemCard(new EquippedItem("Pasted", _previewLabel, null, null, result.Item), null);
        card.Margin = new Thickness(0, 0, 12, 0);
        card.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(card);

        var options = new StackPanel { Spacing = 8 };
        if (result.Slots.Count == 0)
        {
            options.Children.Add(new TextBlock
            {
                Text = "This item doesn't fit any slot this build can use right now (for example a jewel with no free allocated socket).",
                Foreground = Palette.Brush(Palette.TextQuiet),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        foreach (var slot in result.Slots)
        {
            options.Children.Add(SlotOption(slot));
        }
        Grid.SetColumn(options, 1);
        row.Children.Add(options);
        _preview.Children.Add(row);
    }

    private Control SlotOption(ItemSlotPreview slot)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        title.Inlines!.Add(new Avalonia.Controls.Documents.Run(slot.Label) { FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) });
        if (slot.Replacing is { } replacing)
        {
            title.Inlines.Add(new Avalonia.Controls.Documents.Run("  replacing ") { Foreground = Palette.Brush(Palette.TextQuiet) });
            title.Inlines.Add(new Avalonia.Controls.Documents.Run(replacing) { Foreground = Palette.Brush(RarityColor(slot.ReplacingRarity)) });
        }
        else
        {
            title.Inlines.Add(new Avalonia.Controls.Documents.Run("  empty slot") { Foreground = Palette.Brush(Palette.TextQuiet) });
        }
        header.Children.Add(title);
        var equip = new Button { Content = "Equip here", FontSize = 12, Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Top };
        equip.Click += async (_, _) =>
        {
            if (_editor is null || _previewText is null) return;
            equip.IsEnabled = false;
            await _editor.EquipItemAsync(_previewText, slot.Slot, _previewExact);
        };
        Grid.SetColumn(equip, 1);
        header.Children.Add(equip);

        var lines = new StackPanel { Spacing = 1, Margin = new Thickness(0, 6, 0, 0) };
        var shown = slot.Lines.Where(l => l.Text.Length > 0).ToList();
        if (shown.Count == 0)
        {
            lines.Children.Add(new TextBlock { Text = "No change to your stats.", FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet) });
        }
        foreach (var line in shown)
        {
            lines.Children.Add(new TextBlock
            {
                Text = line.Text,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = line.Tone == "header" ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = Palette.Brush(line.Tone switch
                {
                    "positive" => Color.Parse("#6FD38A"),
                    "negative" => Color.Parse("#E5736B"),
                    "header" => Palette.Text,
                    _ => Palette.TextQuiet,
                }),
            });
        }
        return new Border
        {
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 9),
            Child = new StackPanel { Children = { header, lines } },
        };
    }

    private void AddSection(StackPanel root, string title, List<EquippedItem> slots, HashSet<EquippedItem> used, IItemEditor? editor)
    {
        if (slots.Count == 0) return;
        used.UnionWith(slots);
        root.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(Palette.TextQuiet),
            Margin = new Thickness(2, root.Children.Count == 0 ? 0 : 14, 0, 2),
        });
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var slot in slots)
        {
            wrap.Children.Add(ItemCard(slot, editor, EditEquipped));
        }
        root.Children.Add(wrap);
    }

    internal static Color RarityColor(string? rarity) => rarity switch
    {
        "UNIQUE" => Color.Parse("#AF6025"),
        "RELIC" => Color.Parse("#60C060"),
        "RARE" => Color.Parse("#FFFF77"),
        "MAGIC" => Color.Parse("#8888FF"),
        _ => Color.Parse("#C8C8C8"),
    };

    private static Color ModColor(ModLine mod) => mod.Unsupported == true ? Color.Parse("#E06060") : mod.Kind switch
    {
        "enchant" or "crafted" => Color.Parse("#B8DAF1"),
        "fractured" => Color.Parse("#A29160"),
        "scourge" => Color.Parse("#FF6E25"),
        "crucible" => Color.Parse("#F78A3A"),
        "mutated" => Color.Parse("#DCA0DC"),
        "custom" => Color.Parse("#5CF0BB"),
        _ => Color.Parse("#8888FF"),
    };

    /// <summary>"Prefixes 3 / 3 · Suffixes 2 / 3", with open affixes picked out.</summary>
    private static Control AffixSummary(AffixCounts counts)
    {
        var text = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        void Part(string label, int count, int? limit)
        {
            if (text.Inlines!.Count > 0) text.Inlines.Add(new Run(" · ") { Foreground = Palette.Brush(Palette.TextQuiet) });
            var open = limit is { } l && count < l && counts.Unknown == 0;
            text.Inlines.Add(new Run($"{label} {count}{(limit is { } max ? $" / {max}" : "")}")
            {
                Foreground = Palette.Brush(open ? Color.Parse("#7FD18B") : Palette.TextQuiet),
            });
            if (open) text.Inlines.Add(new Run($" ({limit - count} open)") { Foreground = Palette.Brush(Color.Parse("#7FD18B")) });
        }
        text.Inlines = [];
        Part("Prefixes", counts.Prefixes, counts.PrefixLimit);
        Part("Suffixes", counts.Suffixes, counts.SuffixLimit);
        if (counts.Unknown > 0)
        {
            text.Inlines.Add(new Run($" · {counts.Unknown} unclear") { Foreground = Palette.Brush(Palette.TextQuiet) });
        }
        ToolTip.SetTip(text, counts.Unknown > 0
            ? "Some lines couldn't be counted for certain: two mods can add to the same stat, so one line may be one affix or two."
            : "How many prefixes and suffixes this item has, and how many it can have.");
        return text;
    }

    /// <summary>
    /// One mod line: a P/S badge with the tier (explicit lines of rare and magic items),
    /// the text, and the roll range in a quieter colour.
    /// </summary>
    private static Control ModRow(ModLine mod, bool showBadge, int? itemLevel)
    {
        var text = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines = [new Run(mod.Text) { Foreground = Palette.Brush(ModColor(mod)) }];
        if (mod.Range is { Count: > 0 } range)
        {
            text.Inlines.Add(new Run("  " + string.Join(" / ", range))
            {
                Foreground = Palette.Brush(Palette.TextQuiet),
                FontSize = 11.5,
            });
        }
        if (!showBadge)
        {
            if (mod.Range is { Count: > 0 }) ToolTip.SetTip(text, "Roll range");
            return text;
        }

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30,*") };
        if (mod.Affix is { } affix)
        {
            var (fill, fore) = TierColours(mod);
            var badge = new Border
            {
                Background = Palette.Brush(fill),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(3, 0),
                Height = 16,
                MinWidth = 24,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0),
                Child = new TextBlock
                {
                    Text = affix[..1] + (mod.Tier?.ToString() ?? ""),
                    FontSize = 10.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Palette.Brush(fore),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            row.Children.Add(badge);
        }
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        ToolTip.SetTip(row, AffixTooltip(mod, itemLevel));
        return row;
    }

    private static (Color Fill, Color Text) TierColours(ModLine mod)
    {
        if (mod.Kind == "crafted") return (Color.Parse("#24394A"), Color.Parse("#B8DAF1"));
        return mod.Tier switch
        {
            1 => (Palette.Accent, Color.Parse("#1A1206")),
            2 or 3 => (Color.Parse("#6B5226"), Color.Parse("#F3D9A6")),
            null => (Color.Parse("#2A3038"), Palette.TextQuiet),
            _ => (Color.Parse("#2A3038"), Palette.Text),
        };
    }

    private static string AffixTooltip(ModLine mod, int? itemLevel)
    {
        if (mod.Affix is null)
        {
            return "ExileBuilder couldn't tell which affix this is. Two mods may add to the same stat, or the value may be changed by something else on the item.";
        }
        var lines = new List<string>();
        var head = mod.Affix + (mod.AffixName is { Length: > 0 } name && name != "None" ? $" \"{name}\"" : "");
        lines.Add(head + (mod.Hybrid == true ? " (hybrid: one affix giving several lines)" : ""));
        if (mod.Kind == "crafted") lines.Add("Crafted at the crafting bench.");
        else if (mod.Tier is { } tier) lines.Add($"Tier {tier} of {mod.Tiers} that can roll on this base (tier 1 is the best).");
        else lines.Add("No tier: this mod doesn't roll naturally on this base (for example an essence or influence mod), or its value is outside every tier.");
        if (mod.Range is { Count: > 0 } range) lines.Add("Roll range: " + string.Join(" / ", range));
        if (itemLevel is > 0) lines.Add($"Item level {itemLevel}.");
        lines.Add("Worked out by ExileBuilder from PoB's mod data.");
        return string.Join("\n", lines);
    }

    /// <summary>The card's title block with the item type's icon on its left.</summary>
    private static Control WithIcon(Control header, ItemInfo item, Color rarity)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        var icon = ItemIcon.Create(item.Type, item.Base, rarity, 34);
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        Grid.SetColumn(header, 1);
        grid.Children.Add(header);
        return grid;
    }

    /// <summary>A small badge with an armour piece's defence type, such as "Armour/Energy Shield".</summary>
    internal static Border DefenceBadge(ItemDefence defence, bool compact = false)
    {
        var colour = DefenceColour(defence.Short);
        var badge = new Border
        {
            Background = Palette.Brush(Color.FromArgb(48, colour.R, colour.G, colour.B)),
            BorderBrush = Palette.Brush(Color.FromArgb(110, colour.R, colour.G, colour.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = compact ? new Thickness(3, 0) : new Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = compact ? defence.Short : defence.Type,
                FontSize = compact ? 8.5 : 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(colour),
            },
        };
        ToolTip.SetTip(badge, defence.Type + (defence.Values is { Length: > 0 } v ? "\n" + v : ""));
        return badge;
    }

    // Strength/dexterity/intelligence colours, as the game uses for these bases; hybrids blend.
    private static Color DefenceColour(string kind) => kind switch
    {
        "AR" => Color.Parse("#D9735B"),
        "EV" => Color.Parse("#7FC97A"),
        "ES" => Color.Parse("#6FA8E8"),
        "WD" => Color.Parse("#D8B25A"),
        "AR/EV" => Color.Parse("#C9A055"),
        "AR/ES" => Color.Parse("#B88AC9"),
        "EV/ES" => Color.Parse("#6FC4C0"),
        _ => Color.Parse("#C9CED6"),
    };

    internal static Border ItemCard(EquippedItem slot, IItemEditor? editor, Action<EquippedItem>? onEdit = null)
    {
        var item = slot.Item;
        var rarity = RarityColor(item.Rarity);

        var header = new StackPanel { Spacing = 1 };
        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        titleRow.Children.Add(new TextBlock
        {
            Text = item.Name ?? item.Base ?? "Item",
            Foreground = Palette.Brush(rarity),
            FontWeight = FontWeight.SemiBold,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var slotLabel = new TextBlock
        {
            Text = SlotLabel(slot),
            Foreground = Palette.Brush(Palette.TextQuiet),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        Grid.SetColumn(slotLabel, 1);
        titleRow.Children.Add(slotLabel);
        header.Children.Add(titleRow);
        if (item.Base is { } baseName && baseName != item.Name)
        {
            header.Children.Add(new TextBlock { Text = baseName, Foreground = Palette.Brush(Palette.Text), FontSize = 12 });
        }
        if (item.Defence is { } defence)
        {
            // The base's defence type (as the game groups bases), then the item's defences.
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 3, 0, 0) };
            line.Children.Add(DefenceBadge(defence));
            if (defence.Values is { Length: > 0 } values)
            {
                line.Children.Add(new TextBlock { Text = values, Foreground = Palette.Brush(Palette.Text), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            }
            header.Children.Add(line);
        }

        var body = new StackPanel { Spacing = 2, Margin = new Thickness(12, 8, 12, 12) };
        if (item.Sockets is { Count: > 0 } sockets)
        {
            body.Children.Add(SocketRow(sockets));
        }
        var meta = new List<string>();
        if (item.ItemLevel is > 0) meta.Add($"Item level {item.ItemLevel}");
        if (item.Quality is > 0) meta.Add($"Quality +{item.Quality}%");
        if (item.LevelRequirement is > 1) meta.Add($"Level {item.LevelRequirement}");
        if (item.Influences is { Count: > 0 } influences) meta.Add(string.Join(", ", influences));
        if (meta.Count > 0)
        {
            body.Children.Add(new TextBlock { Text = string.Join(" · ", meta), Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 11, TextWrapping = TextWrapping.Wrap });
        }
        if (item.Affixes is { } counts)
        {
            body.Children.Add(AffixSummary(counts));
        }

        var sections = new[] { item.Enchants, item.Scourge, item.Implicits, item.Explicits, item.Crucible }
            .Where(s => s is { Count: > 0 })
            .ToList();
        foreach (var section in sections)
        {
            body.Children.Add(new Rectangle { Height = 1, Fill = Palette.Brush(Palette.PanelBorder), Margin = new Thickness(0, 5, 0, 4) });
            var showBadges = section == item.Explicits && item.Affixes is not null;
            foreach (var mod in section!)
            {
                body.Children.Add(ModRow(mod, showBadges, item.ItemLevel));
            }
        }
        if (editor is not null)
        {
            var remove = new Button
            {
                Content = "Remove",
                FontSize = 11.5,
                Padding = new Thickness(6, 1),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent,
                Foreground = Palette.Brush(Palette.TextQuiet),
            };
            ToolTip.SetTip(remove, "Take this item off (you can undo this)");
            remove.Click += async (_, _) => await editor.UnequipItemAsync(slot.Slot);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
            if (onEdit is not null && item.Raw is not null)
            {
                var edit = new Button
                {
                    Content = "Edit",
                    FontSize = 11.5,
                    Padding = new Thickness(6, 1),
                    Margin = new Thickness(0, 8, 0, 0),
                    Background = Brushes.Transparent,
                    Foreground = Palette.Brush(Palette.Accent),
                };
                ToolTip.SetTip(edit, "Anoint, enchant, corrupt, or add and remove modifiers");
                edit.Click += (_, _) => onEdit(slot);
                actions.Children.Add(edit);
            }
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            actions.Children.Add(remove);
            body.Children.Add(actions);
        }
        if (item.Corrupted == true || item.Mirrored == true)
        {
            body.Children.Add(new TextBlock
            {
                Text = item.Corrupted == true ? "Corrupted" : "Mirrored",
                Foreground = Palette.Brush(Color.Parse("#D20000")),
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        return new Border
        {
            Width = 340,
            Margin = new Thickness(0, 0, 10, 10),
            CornerRadius = new CornerRadius(6),
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Color.FromArgb(110, rarity.R, rarity.G, rarity.B)),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Children =
                {
                    new Border
                    {
                        Background = Palette.Brush(Color.FromArgb(28, rarity.R, rarity.G, rarity.B)),
                        CornerRadius = new CornerRadius(6, 6, 0, 0),
                        Padding = new Thickness(10, 8, 12, 8),
                        Child = WithIcon(header, item, rarity),
                    },
                    body,
                },
            },
        };
    }

    private static string SlotLabel(EquippedItem slot) =>
        slot.JewelNodeId is not null ? "Jewel" : (slot.Label ?? slot.Slot).Replace(" Swap", "");

    internal static Color SocketColor(string? colour) => colour switch
    {
        "R" => Color.Parse("#C85050"),
        "G" => Color.Parse("#6FB35F"),
        "B" => Color.Parse("#5C8FD6"),
        "A" => Color.Parse("#3A3F47"),
        _ => Color.Parse("#E6E6E6"),
    };

    private static Control SocketRow(IReadOnlyList<ItemSocket> sockets)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
        for (var i = 0; i < sockets.Count; i++)
        {
            if (i > 0)
            {
                var linked = sockets[i].Group == sockets[i - 1].Group;
                row.Children.Add(new Rectangle
                {
                    Width = 7,
                    Height = 2,
                    Fill = linked ? Palette.Brush(Color.Parse("#B0B6C0")) : Brushes.Transparent,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            var color = SocketColor(sockets[i].Color);
            row.Children.Add(new Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = Palette.Brush(color),
                Stroke = Palette.Brush(Color.FromArgb(160, 0, 0, 0)),
                StrokeThickness = 1,
            });
        }
        return row;
    }
}
