using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Configuration tab can ask the window to do.</summary>
public interface IConfigEditor
{
    /// <summary>Sets an option: a bool, an int/double (null to clear) or a list value.</summary>
    Task SetConfigAsync(string var, object? value);
}

/// <summary>
/// PoB's Configuration options relevant to this build (PoB's own rules decide
/// which ones), grouped in PoB's sections, with a search box. Options changed
/// from PoB's default are marked.
/// </summary>
public sealed class ConfigView : DockPanel
{
    private readonly TextBox _search = new() { PlaceholderText = "Search options", Width = 300 };
    private readonly CheckBox _changedOnly = new() { Content = new TextBlock { Text = "Only show changed options", FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet) } };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private ConfigState? _state;
    private IConfigEditor? _editor;

    public ConfigView()
    {
        Background = Palette.Brush(Palette.Background);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(16, 12, 16, 6) };
        header.Children.Add(_search);
        header.Children.Add(_changedOnly);
        SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(_scroll);
        _search.TextChanged += (_, _) => Render();
        _changedOnly.IsCheckedChanged += (_, _) => Render();
        _scroll.Content = new TextBlock { Text = "Load a build to see its configuration.", Foreground = Palette.Brush(Palette.TextQuiet), Margin = new Thickness(20) };
    }

    public void Show(ConfigState state, IConfigEditor editor)
    {
        _state = state;
        _editor = editor;
        Render();
    }

    private void Render()
    {
        if (_state is null || _editor is null) return;
        var scroll = _scroll.Offset;
        var filter = _search.Text?.Trim() ?? "";
        var changedOnly = _changedOnly.IsChecked == true;
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 4, 16, 24) };
        var any = false;
        foreach (var section in _state.Sections)
        {
            var options = section.Options
                .Where(o => o.Shown && o.Type != "text")
                .Where(o => !changedOnly || o.Changed == true)
                .Where(o => filter.Length == 0
                    || (o.Label?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (o.Tooltip?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
                    || section.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (options.Count == 0) continue;
            any = true;
            wrap.Children.Add(SectionCard(section.Name, options));
        }
        _scroll.Content = any ? wrap : new TextBlock
        {
            Text = changedOnly ? "No options are changed from PoB's defaults." : "No options match your search.",
            Foreground = Palette.Brush(Palette.TextQuiet),
            Margin = new Thickness(20),
        };
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _scroll.Offset = scroll, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private Control SectionCard(string name, List<ConfigOption> options)
    {
        var rows = new StackPanel { Spacing = 4 };
        rows.Children.Add(new TextBlock
        {
            Text = name.ToUpperInvariant(),
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(Palette.TextQuiet),
            Margin = new Thickness(0, 0, 0, 6),
        });
        foreach (var option in options)
        {
            rows.Children.Add(OptionRow(option));
        }
        return new Border
        {
            Width = 440,
            Margin = new Thickness(0, 0, 10, 10),
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12),
            Child = rows,
        };
    }

    private Control OptionRow(ConfigOption option)
    {
        var changed = option.Changed == true;
        var label = new TextBlock
        {
            Text = option.Label ?? option.Var,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Palette.Brush(changed ? Palette.Text : Color.Parse("#B9C0CA")),
            FontWeight = changed ? FontWeight.SemiBold : FontWeight.Normal,
        };
        var marker = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Background = changed ? Palette.Brush(Palette.Accent) : Brushes.Transparent,
            Margin = new Thickness(0, 2, 8, 2),
        };
        ToolTip.SetTip(marker, changed ? "Changed from PoB's default" : null);
        var input = InputFor(option);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 28 };
        row.Children.Add(marker);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        Grid.SetColumn(input, 2);
        input.Margin = new Thickness(10, 0, 0, 0);
        input.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(input);
        if (option.Tooltip is { Length: > 0 } tip)
        {
            ToolTip.SetTip(label, tip);
        }
        return row;
    }

    private Control InputFor(ConfigOption option)
    {
        switch (option.Type)
        {
            case "check":
            {
                var box = new CheckBox
                {
                    IsChecked = option.Value.ValueKind == JsonValueKind.True,
                    MinHeight = 24,
                    Padding = new Thickness(0),
                };
                box.IsCheckedChanged += async (_, _) => await _editor!.SetConfigAsync(option.Var, box.IsChecked == true);
                return box;
            }
            case "list":
            {
                var choices = option.List ?? [];
                var combo = new ComboBox
                {
                    ItemsSource = choices.Select(c => c.Label).ToList(),
                    MinWidth = 170,
                    MaxWidth = 220,
                    FontSize = 12.5,
                };
                var current = option.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? option.Default : option.Value;
                var index = choices.ToList().FindIndex(c => JsonEquals(c.Value, current));
                combo.SelectedIndex = index;
                combo.SelectionChanged += async (_, _) =>
                {
                    if (combo.SelectedIndex >= 0 && combo.SelectedIndex != index)
                    {
                        await _editor!.SetConfigAsync(option.Var, choices[combo.SelectedIndex].Value);
                    }
                };
                return combo;
            }
            default:
            {
                var isNumber = option.Value.ValueKind == JsonValueKind.Number;
                var placeholder = option.Placeholder.ValueKind == JsonValueKind.Number ? option.Placeholder.GetRawText()
                    : option.Default.ValueKind == JsonValueKind.Number && option.Default.GetDouble() != 0 ? option.Default.GetRawText()
                    : "";
                var box = new TextBox
                {
                    Text = isNumber ? option.Value.GetRawText() : "",
                    PlaceholderText = placeholder,
                    Width = 90,
                    MinWidth = 0,
                    FontSize = 12.5,
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                };
                var committed = box.Text;
                async Task Commit()
                {
                    var text = box.Text?.Trim() ?? "";
                    if (text == committed) return;
                    if (text.Length == 0)
                    {
                        committed = text;
                        await _editor!.SetConfigAsync(option.Var, null);
                    }
                    else if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
                    {
                        committed = text;
                        await _editor!.SetConfigAsync(option.Var, option.Type == "float" ? number : Math.Round(number));
                    }
                    else
                    {
                        box.Text = committed;
                    }
                }
                box.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Commit(); } };
                box.LostFocus += async (_, _) => await Commit();
                return box;
            }
        }
    }

    private static bool JsonEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number) return a.GetDouble() == b.GetDouble();
        return a.ValueKind == b.ValueKind && a.GetRawText() == b.GetRawText();
    }
}
