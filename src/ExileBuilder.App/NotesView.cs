using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ExileBuilder.App;

/// <summary>
/// The build's notes, as in PoB's Notes tab: shown with PoB's colours, and editable as text
/// where colour codes (^1 to ^9, ^xRRGGBB) are kept as typed.
/// </summary>
public sealed partial class NotesView : DockPanel
{
    private readonly SelectableTextBlock _preview = new() { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 14), LineHeight = 20 };
    private readonly TextBox _editor = new()
    {
        AcceptsReturn = true,
        AcceptsTab = true,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"),
        FontSize = 13,
        Margin = new Thickness(16, 8, 16, 16),
        MinWidth = 0,
    };
    private readonly ScrollViewer _previewScroll;
    private readonly Button _edit = new() { Content = "Edit", Classes = { "accent" } };
    private readonly TextBlock _hint = new() { FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private string _text = "";
    private bool _editing;
    private bool _loading;

    /// <summary>Raised with the notes' new text after the user edits them.</summary>
    public event Action<string>? Changed;

    public NotesView()
    {
        Background = Palette.Brush(Palette.Background);
        var bar = new DockPanel { Margin = new Thickness(16, 12, 16, 0) };
        DockPanel.SetDock(_edit, Dock.Left);
        bar.Children.Add(_edit);
        _hint.Margin = new Thickness(12, 0, 0, 0);
        bar.Children.Add(_hint);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        _previewScroll = new ScrollViewer { Content = _preview, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Children.Add(_previewScroll);
        Children.Add(_editor);
        _edit.Click += (_, _) => SetEditing(!_editing);
        _editor.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _saveTimer.Stop();
            _saveTimer.Start();
        };
        _saveTimer.Tick += (_, _) => Commit();
        SetEditing(false);
        IsEnabled = false;
    }

    public void Show(string? text)
    {
        _saveTimer.Stop();
        _text = text ?? "";
        IsEnabled = text is not null;
        _loading = true;
        _editor.Text = _text;
        _loading = false;
        RenderPreview();
    }

    private void SetEditing(bool editing)
    {
        if (!editing) Commit();
        _editing = editing;
        _editor.IsVisible = editing;
        _previewScroll.IsVisible = !editing;
        _edit.Content = editing ? "Done" : "Edit";
        _hint.Text = editing
            ? "Colour codes are kept: ^1 to ^9, or ^x followed by a colour such as ^xE05030. ^7 goes back to normal text."
            : "Notes are saved with the build.";
        if (editing) _editor.Focus();
        else RenderPreview();
    }

    private void Commit()
    {
        _saveTimer.Stop();
        var text = _editor.Text ?? "";
        if (text == _text) return;
        _text = text;
        Changed?.Invoke(text);
    }

    [GeneratedRegex(@"\^x([0-9A-Fa-f]{6})|\^([0-9])")]
    private static partial Regex ColourCode();

    // PoB's numbered colours (SimpleGraphic): ^0 to ^9.
    private static readonly Color[] Numbered =
    [
        Color.Parse("#000000"), Color.Parse("#FF0000"), Color.Parse("#00FF00"), Color.Parse("#0000FF"), Color.Parse("#FFFF00"),
        Color.Parse("#FF00FF"), Color.Parse("#00FFFF"), Color.Parse("#E6E8EB"), Color.Parse("#B3B3B3"), Color.Parse("#666666"),
    ];

    private void RenderPreview()
    {
        var inlines = new InlineCollection();
        if (_text.Trim().Length == 0)
        {
            inlines.Add(new Run("This build has no notes yet. Click Edit to add some.") { Foreground = Palette.Brush(Palette.TextQuiet) });
        }
        else
        {
            var colour = Palette.Text;
            var position = 0;
            foreach (Match match in ColourCode().Matches(_text))
            {
                if (match.Index > position) inlines.Add(new Run(_text[position..match.Index]) { Foreground = Palette.Brush(colour) });
                colour = match.Groups[1].Success ? Color.Parse("#" + match.Groups[1].Value) : Numbered[match.Groups[2].Value[0] - '0'];
                if (colour == Numbered[0]) colour = Palette.TextQuiet; // black would vanish on the dark background
                position = match.Index + match.Length;
            }
            if (position < _text.Length) inlines.Add(new Run(_text[position..]) { Foreground = Palette.Brush(colour) });
        }
        _preview.Inlines = inlines;
    }
}
