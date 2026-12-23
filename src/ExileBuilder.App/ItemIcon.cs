using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace ExileBuilder.App;

/// <summary>
/// ExileBuilder's own simple icons for item types (helmet, ring, sword, flask...), drawn as vector
/// shapes and tinted by rarity. Flasks show their liquid and jewels their gem colour. No game
/// artwork is used.
/// </summary>
public static class ItemIcon
{
    private enum Style
    {
        Body,    // filled with the tint, outlined
        Line,    // outline only
        Accent,  // filled with the accent colour (liquid, gem)
    }

    private sealed record Part(string Data, Style Style = Style.Body);

    // Wide shapes (belts) are drawn in the middle half of the box and shown twice as wide as tall.
    private sealed record Shape(Part[] Parts, double Rotate = 0, bool Wide = false);

    // All shapes are drawn in a 100 x 100 box.
    private static readonly Shape Helmet = new([
        new("M20,64 C20,30 35,12 50,12 C65,12 80,30 80,64 L80,84 L62,84 L62,62 C62,54 57,49 50,49 C43,49 38,54 38,62 L38,84 L20,84 Z"),
        new("M46,49 L54,49 L54,74 L46,74 Z", Style.Accent),
        new("M27,40 C33,26 42,21 50,21", Style.Line),
    ]);

    private static readonly Shape BodyArmour = new([
        new("M31,14 L43,20 L50,28 L57,20 L69,14 L88,28 L79,48 L72,43 L72,88 L28,88 L28,43 L21,48 L12,28 Z"),
        new("M40,44 L60,44 M38,58 L62,58 M38,72 L62,72", Style.Line),
    ]);

    private static readonly Shape Gloves = new([
        new("M30,90 L30,56 L22,40 C19,33 28,28 32,35 L38,46 L38,22 C38,15 47,15 47,22 L47,42 L49,17 C49,10 58,10 58,17 L57,42 L61,22 C62,15 70,16 69,23 L66,47 L71,35 C74,28 82,31 79,38 L72,60 L70,90 Z"),
        new("M30,76 L70,76", Style.Line),
    ]);

    private static readonly Shape Boots = new([
        new("M32,10 L60,10 L60,56 L83,67 C91,71 91,88 81,88 L27,88 C24,88 24,81 27,78 L32,72 Z"),
        new("M32,22 L60,22 M27,80 L88,80", Style.Line),
    ]);

    private static readonly Shape Belt = new([
        new("M6,40 L94,40 L94,60 L6,60 Z"),
        new("M38,31 L62,31 L62,69 L38,69 Z M45,39 L55,39 L55,61 L45,61 Z", Style.Accent),
    ], Wide: true);

    private static readonly Shape Ring = new([
        new("M50,30 A30,30 0 1,1 49.9,30 Z M50,41 A19,19 0 1,0 50.1,41 Z"),
        new("M50,10 L62,24 L50,38 L38,24 Z", Style.Accent),
    ]);

    private static readonly Shape Amulet = new([
        new("M20,8 L50,54 L80,8", Style.Line),
        new("M50,48 L66,66 L50,92 L34,66 Z", Style.Accent),
        new("M50,48 L66,66 L50,92 L34,66 Z", Style.Line),
    ]);

    private static readonly Shape Quiver = new([
        new("M32,32 L68,32 L61,92 L39,92 Z"),
        new("M42,32 L37,6 M50,32 L50,4 M58,32 L63,6", Style.Line),
        new("M33,12 L37,6 L41,12 Z M46,10 L50,4 L54,10 Z M59,12 L63,6 L67,12 Z", Style.Accent),
    ]);

    private static readonly Shape Shield = new([
        new("M50,8 L86,21 C86,57 73,80 50,94 C27,80 14,57 14,21 Z"),
        new("M50,38 A12,12 0 1,1 49.9,38 Z", Style.Accent),
    ]);

    private static readonly Shape Sword = new([
        new("M50,2 L57,13 L57,64 L43,64 L43,13 Z"),
        new("M29,64 L71,64 L71,71 L29,71 Z", Style.Accent),
        new("M46,71 L54,71 L54,90 L46,90 Z"),
        new("M50,90 A5,5 0 1,1 49.9,90 Z", Style.Accent),
    ], Rotate: 45);

    private static readonly Shape Dagger = new([
        new("M50,8 L58,22 L56,60 L44,60 L42,22 Z"),
        new("M32,60 L68,60 L68,66 L32,66 Z", Style.Accent),
        new("M46,66 L54,66 L54,88 L46,88 Z"),
    ], Rotate: 45);

    private static readonly Shape Axe = new([
        new("M47,8 L53,8 L53,94 L47,94 Z"),
        new("M53,14 C72,8 88,22 90,44 C80,38 66,40 53,46 Z", Style.Accent),
    ], Rotate: 30);

    private static readonly Shape TwoHandedAxe = new([
        new("M47,6 L53,6 L53,96 L47,96 Z"),
        new("M53,12 C72,6 88,20 90,44 C80,38 66,40 53,46 Z M47,12 C28,6 12,20 10,44 C20,38 34,40 47,46 Z", Style.Accent),
    ], Rotate: 30);

    private static readonly Shape Mace = new([
        new("M47,42 L53,42 L53,94 L47,94 Z"),
        new("M50,6 L67,16 L67,36 L50,46 L33,36 L33,16 Z", Style.Accent),
        new("M50,6 L50,0 M67,16 L73,12 M67,36 L73,40 M33,16 L27,12 M33,36 L27,40", Style.Line),
    ], Rotate: 30);

    private static readonly Shape Sceptre = new([
        new("M47,38 L53,38 L53,94 L47,94 Z"),
        new("M50,8 A14,14 0 1,1 49.9,8 Z", Style.Accent),
        new("M36,22 L64,22 M50,8 L50,36", Style.Line),
    ], Rotate: 30);

    private static readonly Shape Staff = new([
        new("M47,24 L53,24 L53,98 L47,98 Z"),
        new("M50,4 C63,4 67,17 58,26 L53,24 C59,17 57,10 50,10 C43,10 41,17 47,24 L42,26 C33,17 37,4 50,4 Z", Style.Accent),
    ], Rotate: 25);

    private static readonly Shape Bow = new([
        new("M30,6 C74,24 74,76 30,94", Style.Line),
        new("M30,6 L30,94", Style.Line),
        new("M27,6 L33,6 L33,12 L27,12 Z M27,88 L33,88 L33,94 L27,94 Z M62,44 L70,44 L70,56 L62,56 Z", Style.Accent),
    ], Rotate: 30);

    private static readonly Shape Wand = new([
        new("M47,30 L53,30 L54,96 L46,96 Z"),
        new("M50,4 L55,17 L68,17 L58,25 L62,38 L50,30 L38,38 L42,25 L32,17 L45,17 Z", Style.Accent),
    ], Rotate: 30);

    private static readonly Shape Claw = new([
        new("M38,92 L38,62 L64,62 L64,92 Z"),
        new("M40,62 C38,40 30,22 20,8 C40,18 50,38 50,62 Z M50,62 C52,40 50,20 46,4 C60,18 64,40 60,62 Z M60,62 C64,44 70,28 80,14 C80,32 74,50 66,64 Z", Style.Accent),
    ]);

    private static readonly Shape Flask = new([
        new("M42,6 L58,6 L58,22 C74,30 80,44 80,62 C80,80 66,94 50,94 C34,94 20,80 20,62 C20,44 26,30 42,22 Z"),
        new("M22,64 C22,80 35,92 50,92 C65,92 78,80 78,64 Z", Style.Accent),
        new("M38,6 L62,6", Style.Line),
    ]);

    private static readonly Shape Tincture = new([
        new("M43,6 L57,6 L57,30 L66,42 L66,90 L34,90 L34,42 L43,30 Z"),
        new("M36,58 L64,58 L64,88 L36,88 Z", Style.Accent),
    ]);

    private static readonly Shape Jewel = new([
        new("M50,8 L84,28 L84,72 L50,92 L16,72 L16,28 Z", Style.Accent),
        new("M50,8 L84,28 L84,72 L50,92 L16,72 L16,28 Z M50,8 L50,92 M16,28 L84,72 M84,28 L16,72", Style.Line),
    ]);

    // Jewels by kind, so a socket shows what's in it.
    private static readonly Shape AbyssJewel = new([
        new("M8,50 C28,16 72,16 92,50 C72,84 28,84 8,50 Z"),
        new("M50,33 A17,17 0 1,1 49.9,33 Z", Style.Accent),
        new("M50,40 L50,60", Style.Line),
    ]);

    private static readonly Shape TimelessJewel = new([
        new("M26,12 L74,12 L74,18 L56,46 L56,54 L74,82 L74,88 L26,88 L26,82 L44,54 L44,46 L26,18 Z"),
        new("M35,24 L65,24 L52,42 L48,42 Z M50,66 L66,84 L34,84 Z", Style.Accent),
        new("M20,10 L80,10 M20,90 L80,90", Style.Line),
    ]);

    private static Shape ClusterJewel(int dots)
    {
        // A centre gem on a ring with one dot per size step: small 1, medium 2, large 3.
        var at = dots switch
        {
            1 => new[] { (50.0, 16.0) },
            2 => new[] { (16.0, 50.0), (84.0, 50.0) },
            _ => new[] { (50.0, 16.0), (20.6, 67.0), (79.4, 67.0) },
        };
        var dotPath = string.Join(" ", at.Select(p => FormattableString.Invariant($"M{p.Item1},{p.Item2 - 10} A10,10 0 1,1 {p.Item1 - 0.1},{p.Item2 - 10} Z")));
        return new([
            new("M50,16 A34,34 0 1,1 49.9,16", Style.Line),
            new("M50,32 A18,18 0 1,1 49.9,32 Z", Style.Accent),
            new(dotPath),
        ]);
    }

    private static readonly Shape LargeCluster = ClusterJewel(3);
    private static readonly Shape MediumCluster = ClusterJewel(2);
    private static readonly Shape SmallCluster = ClusterJewel(1);

    private static Shape JewelShapeFor(string? baseName)
    {
        var name = baseName ?? "";
        if (name.Contains("Large Cluster")) return LargeCluster;
        if (name.Contains("Medium Cluster")) return MediumCluster;
        if (name.Contains("Small Cluster")) return SmallCluster;
        if (name.Contains("Timeless")) return TimelessJewel;
        if (IsAbyss(name)) return AbyssJewel;
        return Jewel;
    }

    private static bool IsAbyss(string name) =>
        name.Contains("Eye Jewel") || name.Contains("Searching") || name.Contains("Murderous") || name.Contains("Hypnotic") || name.Contains("Ghastly");

    private static readonly Shape Graft = new([
        new("M30,22 C48,2 82,18 72,44 C92,58 74,96 46,86 C22,96 4,66 24,52 C8,36 18,24 30,22 Z"),
        new("M50,50 A10,10 0 1,1 49.9,50 Z", Style.Accent),
    ]);

    private static readonly Shape FishingRod = new([
        new("M14,92 L80,10", Style.Line),
        new("M80,10 C90,30 88,52 80,70", Style.Line),
        new("M76,70 C76,80 86,80 86,72", Style.Line),
    ]);

    private static readonly Shape Generic = new([
        new("M22,22 L78,22 L78,78 L22,78 Z"),
    ]);

    private static Shape ShapeFor(string? type, string? baseName) => type switch
    {
        "Jewel" or "Abyss Jewel" => JewelShapeFor(baseName),
        "Helmet" => Helmet,
        "Body Armour" => BodyArmour,
        "Gloves" => Gloves,
        "Boots" => Boots,
        "Belt" => Belt,
        "Ring" => Ring,
        "Amulet" => Amulet,
        "Quiver" => Quiver,
        "Shield" => Shield,
        "One Handed Sword" or "Two Handed Sword" or "Thrusting One Handed Sword" => Sword,
        "Dagger" or "Rune Dagger" => Dagger,
        "One Handed Axe" => Axe,
        "Two Handed Axe" => TwoHandedAxe,
        "One Handed Mace" or "Two Handed Mace" => Mace,
        "Sceptre" => Sceptre,
        "Staff" or "Warstaff" => Staff,
        "Bow" => Bow,
        "Wand" => Wand,
        "Claw" => Claw,
        "Flask" => Flask,
        "Tincture" => Tincture,
        "Graft" => Graft,
        "Fishing Rod" => FishingRod,
        _ => Generic,
    };

    /// <summary>The colour of a flask's liquid or a jewel's gem, from its base name.</summary>
    private static Color? AccentFor(string? type, string? baseName)
    {
        var name = baseName ?? "";
        if (type == "Flask")
        {
            if (name.Contains("Hybrid")) return Color.Parse("#A05AC8");
            if (name.Contains("Life")) return Color.Parse("#C8302C");
            if (name.Contains("Mana")) return Color.Parse("#2F62C8");
            return Color.Parse("#C9A85C"); // utility flasks
        }
        if (type == "Tincture") return Color.Parse("#5FAF6A");
        if (type is "Jewel" or "Abyss Jewel")
        {
            if (name.Contains("Crimson")) return Color.Parse("#C8302C");
            if (name.Contains("Viridian")) return Color.Parse("#3FA35A");
            if (name.Contains("Cobalt")) return Color.Parse("#3A6FD0");
            if (name.Contains("Prismatic")) return Color.Parse("#D8D8E8");
            if (name.Contains("Cluster")) return Color.Parse("#9A6AD8");
            if (name.Contains("Timeless")) return Color.Parse("#D8B25A");
            if (IsAbyss(name)) return Color.Parse("#2E9E9A"); // abyss jewels
            return Color.Parse("#B0B6C0");
        }
        return null;
    }

    private static readonly Dictionary<string, Geometry> Geometries = [];

    private static Geometry GeometryOf(string data)
    {
        if (!Geometries.TryGetValue(data, out var geometry)) Geometries[data] = geometry = Geometry.Parse(data);
        return geometry;
    }

    /// <summary>
    /// Draws a jewel's icon (its kind, its gem colour, outlined in <paramref name="tint"/>) into
    /// <paramref name="box"/>, for the passive tree's jewel sockets.
    /// </summary>
    public static void DrawJewel(DrawingContext context, string? baseName, Color tint, Rect box)
    {
        var shape = JewelShapeFor(baseName);
        var accent = AccentFor("Jewel", baseName) ?? tint;
        var stroke = Palette.Brush(tint);
        var bodyFill = Palette.Brush(Color.FromArgb(110, tint.R, tint.G, tint.B));
        var accentFill = Palette.Brush(Color.FromArgb(230, accent.R, accent.G, accent.B));
        var scale = Math.Min(box.Width, box.Height) / 100;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(box.X, box.Y)))
        {
            foreach (var part in shape.Parts)
            {
                var pen = new Pen(stroke, part.Style == Style.Line ? 7 : 6) { LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round };
                IBrush? fill = part.Style switch
                {
                    Style.Body => bodyFill,
                    Style.Accent => accentFill,
                    _ => null,
                };
                context.DrawGeometry(fill, pen, GeometryOf(part.Data));
            }
        }
    }

    /// <summary>
    /// An icon for an item type, sized to <paramref name="size"/> pixels, tinted with
    /// <paramref name="tint"/> (usually the rarity colour).
    /// </summary>
    public static Control Create(string? type, string? baseName, Color tint, double size, double opacity = 1)
    {
        var shape = ShapeFor(type, baseName);
        var accent = AccentFor(type, baseName) ?? tint;
        var canvas = new Canvas { Width = 100, Height = 100 };
        var stroke = Palette.Brush(tint);
        var bodyFill = Palette.Brush(Color.FromArgb(70, tint.R, tint.G, tint.B));
        var accentFill = Palette.Brush(Color.FromArgb(200, accent.R, accent.G, accent.B));
        foreach (var part in shape.Parts)
        {
            canvas.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(part.Data),
                Stroke = stroke,
                StrokeThickness = part.Style == Style.Line ? 4 : 3,
                StrokeJoin = PenLineJoin.Round,
                StrokeLineCap = PenLineCap.Round,
                Fill = part.Style switch
                {
                    Style.Body => bodyFill,
                    Style.Accent => accentFill,
                    _ => null,
                },
            });
        }
        if (shape.Rotate != 0)
        {
            canvas.RenderTransform = new RotateTransform(shape.Rotate);
            canvas.RenderTransformOrigin = RelativePoint.Center;
        }
        Control child = canvas;
        if (shape.Wide)
        {
            // Show only the middle band of the box (y 25 to 75).
            canvas.Margin = new Thickness(0, -25, 0, -25);
            child = new Border { Width = 100, Height = 50, ClipToBounds = true, Child = canvas };
        }
        return new Viewbox
        {
            Width = shape.Wide ? size * 2 : size,
            Height = size,
            Stretch = Stretch.Uniform,
            Opacity = opacity,
            IsHitTestVisible = false,
            Child = child,
        };
    }

    /// <summary>The kind of item a slot holds, for drawing an empty slot's outline.</summary>
    public static string? TypeForSlot(string slot) => slot switch
    {
        "Weapon 1" or "Weapon 1 Swap" => "One Handed Sword",
        "Weapon 2" or "Weapon 2 Swap" => "Shield",
        "Helmet" => "Helmet",
        "Body Armour" => "Body Armour",
        "Gloves" => "Gloves",
        "Boots" => "Boots",
        "Belt" => "Belt",
        "Amulet" => "Amulet",
        _ when slot.StartsWith("Ring", StringComparison.Ordinal) => "Ring",
        _ when slot.StartsWith("Flask", StringComparison.Ordinal) => "Flask",
        _ when slot.StartsWith("Graft", StringComparison.Ordinal) => "Graft",
        _ => null,
    };
}
