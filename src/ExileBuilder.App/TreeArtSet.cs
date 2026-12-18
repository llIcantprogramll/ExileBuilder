using Avalonia;
using Avalonia.Media.Imaging;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// PoB's passive tree pictures for one tree version, loaded from PoB's own files (the art
/// GGG publishes for tree tools, which PoB ships in its TreeData folder). ExileBuilder doesn't
/// bundle any of it.
/// </summary>
public sealed class TreeArtSet : IDisposable
{
    // Each file at full size, then at 1/2, 1/4, 1/8 and 1/16: drawing from the nearest size
    // with cheap bilinear filtering looks as smooth as mipmapping and is several times faster.
    private const int Levels = 5;
    private readonly Dictionary<string, Bitmap[]> _files = [];
    private readonly Dictionary<string, (Bitmap[] Bitmaps, Rect Source)> _pictures = [];

    public TreeArt Data { get; }

    /// <summary>Each node's art by node id.</summary>
    public IReadOnlyDictionary<int, TreeNodeArt> Nodes { get; }

    /// <summary>How many image files couldn't be read (0 when all is well).</summary>
    public int MissingFiles { get; private set; }

    private TreeArtSet(TreeArt data)
    {
        Data = data;
        Nodes = data.Nodes
            .Where(n => int.TryParse(n.Key, out _))
            .ToDictionary(n => int.Parse(n.Key), n => n.Value);
    }

    /// <summary>Loads the pictures from PoB's src folder, off the UI thread.</summary>
    public static Task<TreeArtSet> LoadAsync(TreeArt data, string pobSourceFolder) => Task.Run(() =>
    {
        var set = new TreeArtSet(data);
        foreach (var file in data.Images.Values.Select(i => i.File).Distinct())
        {
            try
            {
                var full = new Bitmap(Path.Combine(pobSourceFolder, file));
                var levels = new Bitmap[Levels];
                levels[0] = full;
                for (var i = 1; i < Levels; i++)
                {
                    var previous = levels[i - 1];
                    var size = new PixelSize(Math.Max(1, previous.PixelSize.Width / 2), Math.Max(1, previous.PixelSize.Height / 2));
                    levels[i] = size == previous.PixelSize ? previous : previous.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
                }
                set._files[file] = levels;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                set.MissingFiles++;
            }
        }
        foreach (var (key, image) in data.Images)
        {
            if (!set._files.TryGetValue(image.File, out var bitmaps)) continue;
            var source = image is { X: { } x, Y: { } y, W: { } w, H: { } h }
                ? new Rect(x, y, w, h)
                : new Rect(0, 0, bitmaps[0].PixelSize.Width, bitmaps[0].PixelSize.Height);
            set._pictures[key] = (bitmaps, source);
        }
        return set;
    });

    /// <summary>
    /// The picture to draw at <paramref name="pixelsPerSourcePixel"/> screen pixels per picture
    /// pixel: the copy nearest that size, with its rectangle on that copy. Size is the picture's
    /// full-size pixel size (for working out where to draw it).
    /// </summary>
    public bool TryGet(string? key, double pixelsPerSourcePixel, out Bitmap bitmap, out Rect source, out Size size)
    {
        if (key is not null && _pictures.TryGetValue(key, out var picture))
        {
            var level = 0;
            while (level < Levels - 1 && pixelsPerSourcePixel * (1 << (level + 1)) <= 1.0) level++;
            var bitmaps = picture.Bitmaps;
            var full = bitmaps[0].PixelSize;
            bitmap = bitmaps[level];
            var fx = (double)bitmap.PixelSize.Width / full.Width;
            var fy = (double)bitmap.PixelSize.Height / full.Height;
            var s = picture.Source;
            source = new Rect(s.X * fx, s.Y * fy, s.Width * fx, s.Height * fy);
            size = s.Size;
            return true;
        }
        size = default;
        bitmap = null!;
        source = default;
        return false;
    }

    public void Dispose()
    {
        foreach (var bitmap in _files.Values.SelectMany(l => l).Distinct()) bitmap.Dispose();
        _files.Clear();
        _pictures.Clear();
    }
}
