using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace ExileBuilder.App;

/// <summary>
/// A simple in-window dialog: a dimmed backdrop with a title, a message, an
/// optional text box and a row of buttons. <see cref="AskAsync"/> returns the id
/// of the button pressed, or null if the dialog was cancelled with Escape.
/// </summary>
public sealed class DialogOverlay : Border
{
    private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _message = new() { FontSize = 13, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _input = new() { FontSize = 14 };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private TaskCompletionSource<string?>? _pending;
    private string? _defaultButton;

    public DialogOverlay()
    {
        Background = Palette.Brush(Color.FromArgb(150, 0, 0, 0));
        IsVisible = false;
        Child = new Border
        {
            Width = 480,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(20, 18),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 32, OffsetY = 8, Color = Color.FromArgb(160, 0, 0, 0) }),
            Child = new StackPanel { Spacing = 12, Children = { _title, _message, _input, _buttons } },
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Finish(null); e.Handled = true; }
            else if (e.Key == Key.Enter && _defaultButton is not null) { Finish(_defaultButton); e.Handled = true; }
        };
    }

    /// <summary>The text box's contents when the dialog closed.</summary>
    public string InputText => _input.Text ?? "";

    public bool IsOpen => IsVisible;

    /// <param name="input">Show a text box with this initial text (null for no text box).</param>
    /// <param name="buttons">Buttons left to right: id, label, and whether it's the main action (also chosen by Enter).</param>
    public Task<string?> AskAsync(string title, string message, string? input, params (string Id, string Label, bool Main)[] buttons)
    {
        _pending?.TrySetResult(null);
        _pending = new TaskCompletionSource<string?>();
        _title.Text = title;
        _message.Text = message;
        _message.IsVisible = message.Length > 0;
        _input.IsVisible = input is not null;
        _input.Text = input ?? "";
        _buttons.Children.Clear();
        _defaultButton = buttons.FirstOrDefault(b => b.Main).Id;
        foreach (var (id, label, main) in buttons)
        {
            var button = new Button { Content = label, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (main) button.Classes.Add("accent");
            button.Click += (_, _) => Finish(id);
            _buttons.Children.Add(button);
        }
        IsVisible = true;
        if (input is not null)
        {
            _input.Focus();
            _input.SelectAll();
        }
        else
        {
            Focus();
        }
        return _pending.Task;
    }

    private void Finish(string? result)
    {
        IsVisible = false;
        var pending = _pending;
        _pending = null;
        pending?.TrySetResult(result);
    }
}
