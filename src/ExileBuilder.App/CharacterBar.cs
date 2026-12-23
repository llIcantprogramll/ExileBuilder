using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// The character controls above the passive tree, as in PoB's top bar: class, ascendancy,
/// Bloodline (when the tree has them) and level with PoB's Auto mode.
/// </summary>
public sealed class CharacterBar : Border
{
    private readonly ComboBox _class = new() { MinWidth = 120 };
    private readonly ComboBox _ascendancy = new() { MinWidth = 150 };
    private readonly ComboBox _secondary = new() { MinWidth = 170 };
    private readonly TextBlock _secondaryLabel = Label("Bloodline");
    private readonly TextBox _level = new() { Width = 56, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly ToggleButton _auto = new() { Content = "Auto" };
    private CharacterInfo? _info;
    private bool _updating;

    /// <summary>The "Whole tree" button sits at the start of the bar.</summary>
    public Button FitButton { get; } = new() { Content = "Whole tree" };

    private readonly ToggleButton _art = new() { Content = "Tree art", IsChecked = true };
    private readonly ComboBox _power = new() { Width = 250 };
    private bool _powerFilled;

    /// <summary>Node power chosen: null off, "" PoB's offence/defence score, or a stat.</summary>
    public event Action<string?>? NodePowerChosen;

    /// <summary>Raised when the node power list is opened before it's filled.</summary>
    public event Action? PowerListNeeded;

    /// <summary>Fills the node power choices (once).</summary>
    public void SetPowerStats(IEnumerable<PowerStat> stats)
    {
        if (_powerFilled) return;
        _powerFilled = true;
        _updating = true;
        _power.Items.Clear();
        _power.Items.Add(new ComboBoxItem { Content = "Node power: off", Tag = null });
        _power.Items.Add(new ComboBoxItem { Content = "Node power: offence/defence", Tag = "" });
        foreach (var stat in stats) _power.Items.Add(new ComboBoxItem { Content = "Node power: " + stat.Label, Tag = stat.Stat });
        _power.SelectedIndex = 0;
        _updating = false;
    }

    /// <summary>The node power choice (null: off).</summary>
    public string? PowerStat => (_power.SelectedItem as ComboBoxItem)?.Tag as string;

    internal void ChoosePowerForTest(string stat)
    {
        foreach (var item in _power.Items.OfType<ComboBoxItem>())
        {
            if ((item.Tag as string) == stat) _power.SelectedItem = item;
        }
    }

    /// <summary>The passive tree set picker (a build can hold several trees).</summary>
    public SetSelector TreeSets { get; } = new(SetKind.Tree, "Tree");

    /// <summary>Whether to draw PoB's node icons and backgrounds (otherwise plain circles).</summary>
    public bool ShowArt => _art.IsChecked == true;

    /// <summary>Sets the Tree art toggle (from Settings) without announcing a change.</summary>
    public void SetShowArt(bool show) => _art.IsChecked = show;

    public event Action<bool>? ShowArtChanged;

    /// <summary>
    /// Whether the open build's tree has pictures ExileBuilder can draw (not yet for Path of Exile 2,
    /// whose tree pictures are in a different format). Without them the toggle is greyed out.
    /// </summary>
    public void SetArtAvailable(bool available)
    {
        _art.IsEnabled = available;
        ToolTip.SetTip(_art, available
            ? "Draw Path of Building's passive tree pictures (from your Path of Building download)"
            : "Path of Exile 2 tree pictures aren't supported yet, so the tree is drawn plain");
    }

    public event Action<int>? ClassChosen;
    public event Action<int>? AscendancyChosen;
    public event Action<int>? SecondaryAscendancyChosen;
    /// <summary>A manual level, or null for Auto.</summary>
    public event Action<int?>? LevelChosen;

    public CharacterBar()
    {
        Background = Palette.Brush(Color.Parse("#E6151A20"));
        BorderBrush = Palette.Brush(Palette.PanelBorder);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(8, 6);
        Margin = new Thickness(12);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;

        ToolTip.SetTip(_art, "Show the passive icons and frames from PoB (off: plain circles)");
        _art.IsCheckedChanged += (_, _) => ShowArtChanged?.Invoke(ShowArt);
        _power.Items.Add(new ComboBoxItem { Content = "Node power: off", Tag = null });
        _power.SelectedIndex = 0;
        ToolTip.SetTip(_power, "Colour the passives by what each would add to this stat (PoB's node power). Red: offence, blue: defence.");
        _power.DropDownOpened += (_, _) => PowerListNeeded?.Invoke();
        _power.SelectionChanged += (_, _) => { if (!_updating) NodePowerChosen?.Invoke(PowerStat); };
        ToolTip.SetTip(_class, "Class. Your tree is kept if it connects to the new class's start.");
        ToolTip.SetTip(_ascendancy, "Ascendancy class");
        ToolTip.SetTip(_secondary, "Bloodline (secondary ascendancy)");
        ToolTip.SetTip(_level, "Character level, 1 to 100. Press Enter to apply.");
        ToolTip.SetTip(_auto, "Auto: PoB estimates your level from the passive points you've used.\nTyping a level switches to manual.");

        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6 };
        row.Children.Add(FitButton);
        row.Children.Add(_art);
        row.Children.Add(_power);
        row.Children.Add(Separator());
        row.Children.Add(TreeSets);
        row.Children.Add(Separator());
        // Each label stays with its control when the bar wraps in a narrow window.
        row.Children.Add(Pair(Label("Class"), _class));
        row.Children.Add(Pair(Label("Ascendancy"), _ascendancy));
        row.Children.Add(Pair(_secondaryLabel, _secondary));
        row.Children.Add(Separator());
        row.Children.Add(Pair(Label("Level"), _level, _auto));
        Child = row;

        _class.SelectionChanged += (_, _) =>
        {
            if (!_updating && _class.SelectedItem is ComboBoxItem { Tag: int id } && id != _info?.ClassId) ClassChosen?.Invoke(id);
        };
        _ascendancy.SelectionChanged += (_, _) =>
        {
            if (!_updating && _ascendancy.SelectedItem is ComboBoxItem { Tag: int id } && id != _info?.AscendClassId) AscendancyChosen?.Invoke(id);
        };
        _secondary.SelectionChanged += (_, _) =>
        {
            if (!_updating && _secondary.SelectedItem is ComboBoxItem { Tag: int id } && id != _info?.SecondaryAscendClassId) SecondaryAscendancyChosen?.Invoke(id);
        };
        _level.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; CommitLevel(); }
            else if (e.Key == Key.Escape) { e.Handled = true; _level.Text = _info?.Level.ToString(); }
        };
        _level.LostFocus += (_, _) => CommitLevel();
        _auto.IsCheckedChanged += (_, _) =>
        {
            if (_updating || _info is null) return;
            if (_auto.IsChecked == true) LevelChosen?.Invoke(null);
            else LevelChosen?.Invoke(_info.Level); // keep the estimated level, now manual
        };
        _class.IsEnabled = _ascendancy.IsEnabled = _secondary.IsEnabled = _level.IsEnabled = _auto.IsEnabled = false;
    }

    /// <summary>Shows the build's character, or nothing (disabled) before a build is open.</summary>
    public void Show(CharacterInfo? info)
    {
        _info = info;
        _updating = true;
        try
        {
            _class.IsEnabled = _ascendancy.IsEnabled = _secondary.IsEnabled = _level.IsEnabled = _auto.IsEnabled = info is not null;
            if (info is null) return;
            Fill(_class, info.Classes.Select(c => (c.Id, c.Name)), info.ClassId);
            var current = info.Classes.FirstOrDefault(c => c.Id == info.ClassId);
            Fill(_ascendancy, (current?.Ascendancies ?? []).Select(a => (a.Id, a.Name)), info.AscendClassId);
            var hasSecondary = info.SecondaryAscendancies is { Count: > 1 };
            if (_secondary.Parent is Control pair) pair.IsVisible = hasSecondary;
            if (hasSecondary) Fill(_secondary, info.SecondaryAscendancies!.Select(a => (a.Id, a.Name)), info.SecondaryAscendClassId);
            _level.Text = info.Level.ToString();
            _auto.IsChecked = info.LevelAuto;
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Puts the class dropdown back to the build's class (after a cancelled change).</summary>
    public void Revert() => Show(_info);

    private void CommitLevel()
    {
        if (_updating || _info is null) return;
        var text = _level.Text?.Trim();
        if (!int.TryParse(text, out var level))
        {
            _level.Text = _info.Level.ToString();
            return;
        }
        level = Math.Clamp(level, 1, 100);
        _level.Text = level.ToString();
        if (level != _info.Level) LevelChosen?.Invoke(level);
    }

    private static void Fill(ComboBox combo, IEnumerable<(int Id, string Name)> choices, int selected)
    {
        var items = choices.Select(c => new ComboBoxItem { Content = c.Name, Tag = c.Id }).ToList();
        combo.ItemsSource = items;
        combo.SelectedItem = items.FirstOrDefault(i => (int)i.Tag! == selected);
    }

    private static StackPanel Pair(params Control[] controls)
    {
        var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls) pair.Children.Add(control);
        return pair;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Palette.Brush(Palette.TextQuiet),
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border Separator() => new()
    {
        Width = 1,
        Height = 24,
        Margin = new Thickness(4, 0),
        Background = Palette.Brush(Palette.PanelBorder),
    };
}
