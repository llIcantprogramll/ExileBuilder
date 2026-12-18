using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ExileBuilder.App;

/// <summary>ExileBuilder's colours: dark slate with an amber accent.</summary>
public static class Palette
{
    public static readonly Color Background = Color.Parse("#0D1014");
    public static readonly Color Panel = Color.Parse("#151A20");
    public static readonly Color PanelBorder = Color.Parse("#232A33");
    public static readonly Color Text = Color.Parse("#E6E8EB");
    public static readonly Color TextQuiet = Color.Parse("#8B93A0");
    public static readonly Color Accent = Color.Parse("#E8A33D");      // amber: allocated
    public static readonly Color AccentSoft = Color.Parse("#7A5520");
    public static readonly Color Link = Color.Parse("#343B45");
    public static readonly Color NodeFill = Color.Parse("#1B2028");
    public static readonly Color NodeStroke = Color.Parse("#5B6370");
    public static readonly Color NotableStroke = Color.Parse("#9AA3B0");
    public static readonly Color Socket = Color.Parse("#4FB3A9");
    public static readonly Color Search = Color.Parse("#5CC8FF");
    public static readonly Color Minion = Color.Parse("#B9A3E8");

    public static IBrush Brush(Color color) => new ImmutableSolidColorBrush(color);
}
