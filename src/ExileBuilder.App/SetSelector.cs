using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Picks the active tree, item, skill or config set, with a ⋯ menu to add, copy, rename and
/// delete sets (as PoB's set managers do).
/// </summary>
public sealed class SetSelector : StackPanel
{
    private readonly ComboBox _combo = new() { MinWidth = 170, MaxWidth = 280 };
    private readonly Button _menu = new() { Content = "⋯", Padding = new Thickness(10, 4), FontWeight = FontWeight.Bold };
    private readonly MenuItem _delete = new() { Header = "Delete..." };
    private SetGroup? _group;
    private bool _updating;

    public SetKind Kind { get; }

    /// <summary>Raised with the id of the set the user picked.</summary>
    public event Action<SetKind, int>? Chosen;

    /// <summary>Raised when the user asks to add, copy, rename or delete (the current set).</summary>
    public event Action<SetKind, SetAction, SetEntry?>? Manage;

    public SetSelector(SetKind kind, string label)
    {
        Kind = kind;
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center });
        Children.Add(_combo);
        Children.Add(_menu);
        ToolTip.SetTip(_combo, $"Switch {label.ToLowerInvariant()}: a build can hold several, for example leveling and endgame");
        ToolTip.SetTip(_menu, $"New, copy, rename or delete {label.ToLowerInvariant()}s");

        var add = new MenuItem { Header = "New" };
        var copy = new MenuItem { Header = "Copy this one" };
        var rename = new MenuItem { Header = "Rename..." };
        add.Click += (_, _) => Manage?.Invoke(Kind, SetAction.New, null);
        copy.Click += (_, _) => Manage?.Invoke(Kind, SetAction.Copy, Current);
        rename.Click += (_, _) => Manage?.Invoke(Kind, SetAction.Rename, Current);
        _delete.Click += (_, _) => Manage?.Invoke(Kind, SetAction.Delete, Current);
        _menu.Flyout = new MenuFlyout { Items = { add, copy, rename, new Separator(), _delete } };

        _combo.SelectionChanged += (_, _) =>
        {
            if (!_updating && _combo.SelectedItem is ComboBoxItem { Tag: int id } && id != _group?.Active) Chosen?.Invoke(Kind, id);
        };
        IsEnabled = false;
    }

    /// <summary>The active set.</summary>
    public SetEntry? Current => _group?.List.FirstOrDefault(s => s.Id == _group.Active);

    public void Show(SetGroup? group)
    {
        _group = group;
        _updating = true;
        try
        {
            IsEnabled = group is not null;
            if (group is null)
            {
                _combo.ItemsSource = null;
                return;
            }
            var items = group.List.Select(s => new ComboBoxItem
            {
                Content = s.TreeVersion is { } version ? $"[{version}] {s.Title}" : s.Title,
                Tag = s.Id,
            }).ToList();
            _combo.ItemsSource = items;
            _combo.SelectedItem = items.FirstOrDefault(i => (int)i.Tag! == group.Active);
            _delete.IsEnabled = group.List.Count > 1;
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Puts the dropdown back to the active set (after a failed switch).</summary>
    public void Revert() => Show(_group);
}
