using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// The equipped gear laid out like the in-game equipment screen: weapons either side,
/// helmet, body armour and belt down the middle, rings and amulet beside the body,
/// gloves and boots below, grafts by the weapons and flasks along the bottom. Each slot
/// shows the item's name in its rarity colour and its sockets and links. Pointing at a
/// slot previews it; clicking selects it.
/// </summary>
public sealed class PaperDoll : Canvas
{
    private const double Unit = 56;   // one inventory cell
    private const double Gap = 4;

    // Slot positions in inventory cells: x, y, width, height.
    private static readonly (string Slot, string Label, double X, double Y, double W, double H)[] Layout =
    [
        ("Weapon 1", "Main hand", 0, 0.55, 2, 4),
        ("Graft 1", "Graft", 2.35, 0.55, 0.85, 1.6),
        ("Helmet", "Helmet", 4, 0, 2, 2),
        ("Graft 2", "Graft", 6.8, 0.55, 0.85, 1.6),
        ("Weapon 2", "Off hand", 8, 0.55, 2, 4),
        ("Amulet", "Amulet", 6.45, 2.3, 1, 1),
        ("Body Armour", "Body armour", 4, 2.2, 2, 3),
        ("Ring 1", "Ring", 2.55, 3.45, 1, 1),
        ("Ring 2", "Ring", 6.45, 3.45, 1, 1),
        ("Gloves", "Gloves", 1.55, 4.75, 2, 2),
        ("Belt", "Belt", 4, 5.4, 2, 1),
        ("Boots", "Boots", 6.45, 4.75, 2, 2),
        ("Flask 1", "Flask", 2.25, 7.05, 1, 2),
        ("Flask 2", "Flask", 3.35, 7.05, 1, 2),
        ("Flask 3", "Flask", 4.45, 7.05, 1, 2),
        ("Flask 4", "Flask", 5.55, 7.05, 1, 2),
        ("Flask 5", "Flask", 6.65, 7.05, 1, 2),
    ];

    /// <summary>The slots this figure shows (weapon swap slots included).</summary>
    public static readonly HashSet<string> Slots =
        Layout.Select(l => l.Slot).Concat(["Weapon 1 Swap", "Weapon 2 Swap"]).ToHashSet();

    private IReadOnlyList<EquippedItem> _items = [];
    private string? _selected;
    private bool _swap;

    /// <summary>Raised with the item under the pointer, or null when the pointer leaves the figure.</summary>
    public event Action<EquippedItem?>? Hovered;

    /// <summary>Raised with the clicked slot's name (an empty slot gives its name with a null item).</summary>
    public event Action<string, EquippedItem?>? Clicked;

    public PaperDoll()
    {
        Width = 10 * Unit;
        Height = 9.05 * Unit;
        Background = Brushes.Transparent;
        PointerExited += (_, _) => Hovered?.Invoke(null);
    }

    /// <summary>True when showing the second weapon set.</summary>
    public bool ShowingSwap => _swap;

    public void Show(IReadOnlyList<EquippedItem> items, string? selectedSlot)
    {
        _items = items;
        _selected = selectedSlot;
        Rebuild();
    }

    /// <summary>The item in a slot (weapon slots follow the weapon set shown).</summary>
    public EquippedItem? ItemIn(string slot) => _items.FirstOrDefault(i => i.Slot == SlotName(slot));

    private string SlotName(string slot) =>
        _swap && slot is "Weapon 1" or "Weapon 2" ? slot + " Swap" : slot;

    private void Rebuild()
    {
        Children.Clear();
        foreach (var (slot, label, x, y, w, h) in Layout)
        {
            var name = SlotName(slot);
            var equipped = _items.FirstOrDefault(i => i.Slot == name);
            var tile = Tile(name, label, equipped, w * Unit - Gap, h * Unit - Gap);
            SetLeft(tile, x * Unit);
            SetTop(tile, y * Unit);
            Children.Add(tile);
        }
        AddSwapToggle(0);
        AddSwapToggle(8);
    }

    /// <summary>The I / II weapon set buttons above a weapon, as in game.</summary>
    private void AddSwapToggle(double x)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var (text, swap) in new[] { ("I", false), ("II", true) })
        {
            var active = swap == _swap;
            var button = new Border
            {
                Width = 30,
                Height = 20,
                CornerRadius = new CornerRadius(3),
                Background = Palette.Brush(active ? Palette.AccentSoft : Color.Parse("#1B2028")),
                BorderBrush = Palette.Brush(active ? Palette.Accent : Palette.PanelBorder),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 11,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Palette.Brush(active ? Palette.Text : Palette.TextQuiet),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTip.SetTip(button, swap ? "Show weapon set II (weapon swap)" : "Show weapon set I");
            button.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (_swap == swap) return;
                _swap = swap;
                Rebuild();
            };
            row.Children.Add(button);
        }
        SetLeft(row, x * Unit + (2 * Unit - Gap - 63) / 2);
        SetTop(row, 2);
        Children.Add(row);
    }

    private Control Tile(string slot, string label, EquippedItem? equipped, double width, double height)
    {
        var item = equipped?.Item;
        var rarity = item is null ? Palette.PanelBorder : ItemsView.RarityColor(item.Rarity);
        var selected = slot == _selected;
        var small = width < 1.5 * Unit;

        var content = new Grid();
        if (item is null)
        {
            // A faint outline of what belongs here, as the game shows in empty slots.
            if (ItemIcon.TypeForSlot(slot) is { } slotType)
            {
                var outline = ItemIcon.Create(slotType, null, Palette.TextQuiet, Math.Min(width, height) * 0.62, opacity: 0.16);
                outline.HorizontalAlignment = HorizontalAlignment.Center;
                outline.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(outline);
            }
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = small ? 9.5 : 11,
                Foreground = Palette.Brush(Color.Parse("#4D5560")),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = small ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, small ? 3 : 0),
            });
        }
        else
        {
            content.RowDefinitions = new RowDefinitions("*,Auto");
            var hasSockets = item.Sockets is { Count: > 0 };
            // The item's type icon, faded behind sockets as the game draws sockets over item art.
            var iconSize = item.Type == "Belt"
                ? Math.Min((width - 12) / 2, height - 20)
                : Math.Min(width - 6, height - (small ? 16 : 24)) * (small ? 0.95 : 0.78);
            var icon = ItemIcon.Create(item.Type, item.Base, rarity, Math.Max(12, iconSize), opacity: hasSockets ? 0.4 : 0.95);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(icon);
            if (item.Sockets is { Count: > 0 } sockets)
            {
                content.Children.Add(Sockets(sockets, width, height - (small ? 30 : 22)));
            }
            var name = new TextBlock
            {
                // Magic items' names are their affixes around the base, too long for a small slot.
                Text = (small && item.Rarity == "MAGIC" ? item.Base : null) ?? item.Name ?? item.Base ?? label,
                FontSize = small ? 9 : 10.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = Palette.Brush(rarity),
                TextAlignment = TextAlignment.Center,
                TextWrapping = small && height > 1.5 * Unit ? TextWrapping.WrapWithOverflow : TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = small && height > 1.5 * Unit ? 2 : 1,
            };
            var nameBox = new Border
            {
                Background = Palette.Brush(Color.Parse("#D90D1014")),
                Padding = new Thickness(small ? 1 : 3, 2),
                CornerRadius = new CornerRadius(0, 0, 4, 4),
                Child = name,
            };
            Grid.SetRow(nameBox, 1);
            content.Children.Add(nameBox);
            if (item.Defence is { } defence)
            {
                // Its defence type (AR, EV, ES, AR/ES...) in the top corner.
                var badge = ItemsView.DefenceBadge(defence, compact: true);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.Margin = new Thickness(0, 3, 3, 0);
                content.Children.Add(badge);
            }
        }

        var tile = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(5),
            Background = Palette.Brush(item is null ? Color.Parse("#10141A")
                : Color.FromArgb(255, (byte)(0x12 + rarity.R / 40), (byte)(0x16 + rarity.G / 40), (byte)(0x1C + rarity.B / 40))),
            BorderBrush = Palette.Brush(selected ? Palette.Accent : item is null ? Palette.PanelBorder : Color.FromArgb(150, rarity.R, rarity.G, rarity.B)),
            BorderThickness = new Thickness(selected ? 2 : 1),
            ClipToBounds = true,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = content,
        };
        ToolTip.SetTip(tile, item is null ? $"{label}: empty" : null);
        tile.PointerEntered += (_, _) => Hovered?.Invoke(equipped);
        tile.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) return;
            Clicked?.Invoke(slot, equipped);
        };
        return tile;
    }

    /// <summary>Sockets and links drawn as in game: two columns, zig-zagging down.</summary>
    private static Control Sockets(IReadOnlyList<ItemSocket> sockets, double width, double height)
    {
        const double size = 19;
        const double step = 27;
        var columns = sockets.Count == 1 ? 1 : 2;
        var rows = (sockets.Count + 1) / 2;
        var canvas = new Canvas
        {
            Width = (columns - 1) * step + size,
            Height = (rows - 1) * step + size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Point Centre(int i)
        {
            var row = i / 2;
            var col = columns == 1 ? 0 : row % 2 == 0 ? i % 2 : 1 - i % 2;
            return new Point(col * step + size / 2, row * step + size / 2);
        }
        for (var i = 1; i < sockets.Count; i++)
        {
            if (sockets[i].Group != sockets[i - 1].Group) continue;
            canvas.Children.Add(new Line
            {
                StartPoint = Centre(i - 1),
                EndPoint = Centre(i),
                Stroke = Palette.Brush(Color.Parse("#C9A85C")),
                StrokeThickness = 5,
                StrokeLineCap = PenLineCap.Round,
            });
        }
        for (var i = 0; i < sockets.Count; i++)
        {
            var c = Centre(i);
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = Palette.Brush(ItemsView.SocketColor(sockets[i].Color)),
                Stroke = Palette.Brush(Color.Parse("#2A2418")),
                StrokeThickness = 2,
            };
            SetLeft(dot, c.X - size / 2);
            SetTop(dot, c.Y - size / 2);
            canvas.Children.Add(dot);
        }
        // Scale down if the tile is too small for the sockets (it shouldn't be, but be safe).
        var scale = Math.Min(1, Math.Min((width - 8) / canvas.Width, (height - 4) / canvas.Height));
        if (scale < 1) canvas.RenderTransform = new ScaleTransform(scale, scale);
        return canvas;
    }
}
