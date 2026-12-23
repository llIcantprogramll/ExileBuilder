using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Shown when ExileBuilder starts: pick Path of Exile 1 or Path of Exile 2, and ExileBuilder starts
/// (downloading first, if needed) only that game's Path of Building.
/// </summary>
public sealed class GameChooserOverlay : Border
{
    private readonly CheckBox _remember = new()
    {
        Content = new TextBlock { Text = "Remember my choice (you can change it in Settings)", FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet) },
        HorizontalAlignment = HorizontalAlignment.Center,
    };
    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal, Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center };
    private TaskCompletionSource<(Game Game, bool Remember)>? _done;

    public GameChooserOverlay()
    {
        IsVisible = false;
        Background = Palette.Brush(Palette.Background);
        var logo = new Image
        {
            Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://ExileBuilder/Assets/exilebuilder.png"))),
            Width = 56,
            Height = 56,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var title = new TextBlock
        {
            Text = "Which game are you building for?",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            Foreground = Palette.Brush(Palette.Text),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var help = new TextBlock
        {
            Text = "ExileBuilder starts the matching Path of Building engine. You can switch at any time on the Builds page, "
                + "and opening a build for the other game switches by itself.",
            FontSize = 13,
            Foreground = Palette.Brush(Palette.TextQuiet),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Child = new StackPanel
        {
            Spacing = 16,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { logo, title, help, new Border { Height = 6 }, _cards, _remember },
        };
    }

    /// <summary>Shows the choice; returns the game picked and whether to remember it.</summary>
    public Task<(Game Game, bool Remember)> ChooseAsync(string poe1Status, string poe2Status, Game? highlighted = null)
    {
        _cards.Children.Clear();
        _cards.Children.Add(Card(Game.Poe1, "Path of Exile 1", "Path of Building Community", poe1Status, "#E8A33D", "#2A2010", highlighted == Game.Poe1));
        _cards.Children.Add(Card(Game.Poe2, "Path of Exile 2", "Path of Building (PoE2)", poe2Status, "#A98BF0", "#1E1830", highlighted == Game.Poe2));
        _remember.IsChecked = false;
        IsVisible = true;
        _done = new TaskCompletionSource<(Game, bool)>();
        return _done.Task;
    }

    /// <summary>Picks a game as if its card were clicked (snapshot tool).</summary>
    internal void ChooseForTest(Game game)
    {
        IsVisible = false;
        _done?.TrySetResult((game, false));
    }

    private Control Card(Game game, string name, string engine, string status, string accent, string tint, bool last)
    {
        var accentColour = Color.Parse(accent);
        var badge = new Border
        {
            Width = 64,
            Height = 64,
            CornerRadius = new CornerRadius(32),
            Background = Palette.Brush(Color.Parse(tint)),
            BorderBrush = Palette.Brush(accentColour),
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = game == Game.Poe2 ? "2" : "1",
                FontSize = 30,
                FontWeight = FontWeight.Bold,
                Foreground = Palette.Brush(accentColour),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var body = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                badge,
                new TextBlock { Text = name, FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) },
                new TextBlock { Text = engine, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = status, FontSize = 12, Foreground = Palette.Brush(Palette.TextQuiet), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            },
        };
        if (last)
        {
            body.Children.Add(new TextBlock { Text = "Last used", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(accentColour), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
        }
        var card = new Button
        {
            Width = 280,
            Height = 250,
            Padding = new Thickness(18),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Palette.Brush(Palette.Panel),
            BorderBrush = Palette.Brush(last ? accentColour : Palette.PanelBorder),
            BorderThickness = new Thickness(last ? 2 : 1),
            CornerRadius = new CornerRadius(12),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = body,
        };
        ToolTip.SetTip(card, $"Build for {name}");
        card.Click += (_, _) =>
        {
            IsVisible = false;
            _done?.TrySetResult((game, _remember.IsChecked == true));
        };
        return card;
    }
}
