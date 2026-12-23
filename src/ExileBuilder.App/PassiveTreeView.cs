using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// Draws a passive tree from PoB's layout with the build's allocated nodes
/// highlighted. Drag to pan, scroll to zoom, hover a node for its stats.
///
/// Shapes are built once per tree/build as a few batched geometries in tree
/// units, then drawn every frame under a pan/zoom transform, so the view stays
/// smooth with ~3,000 nodes.
/// </summary>
public sealed class PassiveTreeView : Control
{
    private const double MinScale = 0.02, MaxScale = 1.5;

    private TreeData? _tree;
    private HashSet<int> _allocated = [];
    private Dictionary<int, AllocatedNode> _allocatedInfo = [];
    private string? _ascendancy;
    private HashSet<string> _ascendancyIds = [];
    private IReadOnlyDictionary<string, string> _jewels = new Dictionary<string, string>();
    private int? _classIndex;
    private TreeArtSet? _art;
    private readonly Dictionary<int, TreeNode> _nodes = [];
    private readonly Dictionary<(int, int), List<TreeNode>> _grid = [];
    private const double GridCell = 250;

    // Batched shapes, rebuilt when the tree, build or search changes.
    private Geometry? _links, _activeLinks, _dimLinks;
    private readonly List<(Geometry Geometry, IBrush? Fill, Color Stroke, double Thickness)> _nodeLayers = [];
    private Geometry? _searchRings;

    private HashSet<int> _searchMatches = [];
    private NodePreview? _preview;
    private HashSet<int> _previewPath = [];
    private Point? _pressPoint;
    private bool _dragging;

    /// <summary>Raised when the user clicks a node (not at the end of a drag).</summary>
    public event Action<TreeNode>? NodeClicked;

    /// <summary>Raised when the node under the mouse changes (null when it leaves a node).</summary>
    public event Action<TreeNode?>? HoveredNodeChanged;
    private TreeNode? _hovered;
    private Point _hoverPoint;

    private double _scale = 0.05;
    private Vector _offset;
    private bool _fitPending;
    private bool _autoFit;          // keep refitting on resize until the user moves the view
    private Size _fitSize;
    private Rect _fitTarget;
    private Point? _dragStart;
    private Vector _dragOffset;

    /// <summary>Tooltips stay below this (the bar over the top of the tree).</summary>
    public double TooltipTopInset { get; set; } = 8;

    /// <summary>Tooltips stay above this much of the bottom (the points bar).</summary>
    public double TooltipBottomInset { get; set; } = 62;

    private TreeData? _baseTree, _mergedTree;
    private string _clusterKey = "";
    private IReadOnlyDictionary<string, JewelRadius> _jewelRadii = new Dictionary<string, JewelRadius>();
    private IReadOnlyList<JewelRadius> _radii = [];
    private IReadOnlyDictionary<string, SocketJewel> _socketJewels = new Dictionary<string, SocketJewel>();

    /// <summary>Pictures for this build's cluster jewel passives (made per build, so not in the tree's art).</summary>
    private Dictionary<int, TreeNodeArt> _clusterArt = [];

    private bool TryGetNodeArt(TreeArtSet art, int id, out TreeNodeArt nodeArt) =>
        art.Nodes.TryGetValue(id, out nodeArt!) || _clusterArt.TryGetValue(id, out nodeArt!);

    public PassiveTreeView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>How many nodes match the current search.</summary>
    public int SearchMatchCount => _searchMatches.Count;

    /// <summary>Shows a tree and a build's allocation, then fits the view to the build.</summary>
    public void SetTree(TreeData tree, TreeState state, bool refit = true)
    {
        // Cluster jewel passives come with the build's state: add them to the tree.
        var clusterKey = state.ClusterNodes is { Count: > 0 } cn ? string.Join(",", cn.Select(n => n.Id)) : "";
        if (!ReferenceEquals(tree, _baseTree) || clusterKey != _clusterKey)
        {
            _baseTree = tree;
            _clusterKey = clusterKey;
            _mergedTree = clusterKey.Length == 0 ? tree : tree with
            {
                Nodes = tree.Nodes.Concat(state.ClusterNodes!).ToList(),
                Links = tree.Links.Concat(state.ClusterLinks ?? []).ToList(),
            };
        }
        tree = _mergedTree!;
        _jewelRadii = state.JewelRadii ?? new Dictionary<string, JewelRadius>();
        _socketJewels = state.SocketJewels ?? new Dictionary<string, SocketJewel>();
        _clusterArt = (state.ClusterArt ?? new Dictionary<string, TreeNodeArt>())
            .Where(n => int.TryParse(n.Key, out _))
            .ToDictionary(n => int.Parse(n.Key), n => n.Value);
        _radii = state.Radii ?? [];
        if (!ReferenceEquals(tree, _tree))
        {
            _tree = tree;
            _nodes.Clear();
            _grid.Clear();
            foreach (var node in tree.Nodes)
            {
                _nodes[node.Id] = node;
                var key = ((int)Math.Floor(node.X / GridCell), (int)Math.Floor(node.Y / GridCell));
                if (!_grid.TryGetValue(key, out var cell))
                {
                    _grid[key] = cell = [];
                }
                cell.Add(node);
            }
        }
        _allocated = state.Allocated.Select(a => a.Id).ToHashSet();
        _allocatedInfo = state.Allocated.ToDictionary(a => a.Id);
        _ascendancy = state.Ascendancy;
        _ascendancyIds = (state.AscendancyIds ?? []).Where(a => a is not null).ToHashSet();
        if (_ascendancyIds.Count == 0 && state.Ascendancy is { } asc) _ascendancyIds.Add(asc);
        _jewels = state.Jewels ?? new Dictionary<string, string>();
        _classIndex = tree.Classes.FirstOrDefault(c => c.Name == state.ClassName)?.Index;
        if (refit) _hovered = null;
        _preview = null;
        _previewPath = [];
        BuildShapes();
        BuildSearchRings();
        ContentChanged();
        if (!refit)
        {
            InvalidateVisual();
            return;
        }

        // Fit to the allocated main-tree nodes (or the whole tree for an empty build).
        var focus = state.Allocated
            .Select(a => _nodes.GetValueOrDefault(a.Id))
            .Where(n => n is not null && n.Ascendancy is null)
            .ToList();
        _fitTarget = focus.Count > 1
            ? RectAround(focus!)
            : new Rect(tree.Bounds.MinX, tree.Bounds.MinY, tree.Bounds.MaxX - tree.Bounds.MinX, tree.Bounds.MaxY - tree.Bounds.MinY);
        _fitPending = true;
        _autoFit = true;
        InvalidateVisual();
    }

    /// <summary>Highlights nodes whose name or stats contain <paramref name="text"/>.</summary>
    public void SetSearch(string? text)
    {
        _searchMatches = [];
        if (_tree is not null && text is { Length: >= 2 })
        {
            foreach (var node in _tree.Nodes)
            {
                var (name, stats) = Describe(node);
                if ((name?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (stats?.Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase)) ?? false))
                {
                    _searchMatches.Add(node.Id);
                }
            }
        }
        BuildSearchRings();
        ContentChanged();
        InvalidateVisual();
    }

    /// <summary>Shows what clicking the hovered node would do (path highlight and PoB's stat changes).</summary>
    public void SetPreview(NodePreview? preview)
    {
        _preview = preview;
        _previewPath = preview is null ? [] : [.. preview.Path];
        InvalidateVisual();
    }

    /// <summary>Where a node currently appears on screen (for tests and tools).</summary>
    public Point? ScreenPointOf(int nodeId) =>
        _nodes.TryGetValue(nodeId, out var n) ? new Point(n.X * _scale + _offset.X, n.Y * _scale + _offset.Y) : null;

    /// <summary>The node currently under the mouse.</summary>
    public TreeNode? HoveredNode => _hovered;

    /// <summary>Zooms out to show the whole tree.</summary>
    public void FitWholeTree()
    {
        if (_tree is null) return;
        var b = _tree.Bounds;
        _fitTarget = new Rect(b.MinX, b.MinY, b.MaxX - b.MinX, b.MaxY - b.MinY);
        _fitPending = true;
        _autoFit = true;
        InvalidateCache();
    }

    private static Rect RectAround(IEnumerable<TreeNode> nodes)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var n in nodes)
        {
            minX = Math.Min(minX, n.X); minY = Math.Min(minY, n.Y);
            maxX = Math.Max(maxX, n.X); maxY = Math.Max(maxY, n.Y);
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY).Inflate(600);
    }

    // ---- Shapes -------------------------------------------------------------

    /// <summary>
    /// Shows PoB's node icons, frames and backgrounds (null for ExileBuilder's plain circles).
    /// The art must be for the tree version being shown.
    /// </summary>
    public void SetArt(TreeArtSet? art)
    {
        _art = art;
        BuildSearchRings();
        ContentChanged();
        InvalidateVisual();
    }

    /// <summary>True when PoB's tree art is being drawn.</summary>
    public bool HasArt => _art is not null;

    // With PoB's art, a node's size is PoB's: its frame's art width x 1.33 (PassiveTree nodeOverlay).
    private double RadiusOf(TreeNode node) => _art is null ? PlainRadiusOf(node) : node.Type switch
    {
        "Keystone" => 84 * 1.33,
        "Notable" or "Socket" => 58 * 1.33,
        "Mastery" => 65 * 1.33,
        "ClassStart" => 130,
        "AscendClassStart" => 56,
        _ => 40 * 1.33,
    };

    private static double PlainRadiusOf(TreeNode node) => node.Type switch
    {
        "Keystone" => 62,
        "Notable" => 42,
        "Socket" => 42,
        "Mastery" => 40,
        "ClassStart" => 130,
        "AscendClassStart" => 56,
        _ => 27,
    };

    /// <summary>Nodes of other ascendancies are drawn faintly so the build's own stands out.</summary>
    private bool IsDimmed(TreeNode node) => node.Ascendancy is not null && !_ascendancyIds.Contains(node.Ascendancy);

    private void BuildShapes()
    {
        _nodeLayers.Clear();
        if (_tree is null) return;

        var links = new StreamGeometry();
        var active = new StreamGeometry();
        var dim = new StreamGeometry();
        using (var normalCtx = links.Open())
        using (var activeCtx = active.Open())
        using (var dimCtx = dim.Open())
        {
            foreach (var link in _tree.Links)
            {
                if (!_nodes.TryGetValue(link.A, out var a) || !_nodes.TryGetValue(link.B, out var b)) continue;
                var ctx = _allocated.Contains(a.Id) && _allocated.Contains(b.Id) ? activeCtx
                    : IsDimmed(a) ? dimCtx
                    : normalCtx;
                if (link.Arc is { } arc)
                {
                    var start = ArcPoint(arc, arc.Start);
                    var end = ArcPoint(arc, arc.Start + arc.Sweep);
                    ctx.BeginFigure(start, false);
                    ctx.ArcTo(end, new Size(arc.Radius, arc.Radius), 0, false, SweepDirection.Clockwise);
                    ctx.EndFigure(false);
                }
                else
                {
                    ctx.BeginFigure(new Point(a.X, a.Y), false);
                    ctx.LineTo(new Point(b.X, b.Y));
                    ctx.EndFigure(false);
                }
            }
        }
        _links = links;
        _activeLinks = active;
        _dimLinks = dim;

        // One geometry per look (type x allocated x dimmed).
        var groups = _tree.Nodes.GroupBy(n => (Look: LookOf(n), Allocated: _allocated.Contains(n.Id), Dimmed: IsDimmed(n)));
        foreach (var group in groups.OrderBy(g => g.Key.Allocated).ThenBy(g => g.Key.Look))
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                foreach (var node in group)
                {
                    AddCircle(ctx, node.X, node.Y, RadiusOf(node));
                }
            }
            var (look, allocated, dimmed) = group.Key;
            // Faded shapes get their transparency baked into the colour: a separate
            // opacity layer per group would cost an offscreen pass every redraw.
            Color? fillColor = look switch
            {
                "Ring" => allocated ? Palette.AccentSoft : null,
                _ => allocated ? Palette.Accent : Palette.NodeFill,
            };
            var stroke = allocated ? Palette.Accent
                : look == "Socket" ? Palette.Socket
                : look is "Notable" or "Keystone" ? Palette.NotableStroke
                : Palette.NodeStroke;
            if (dimmed)
            {
                stroke = Faded(stroke);
                fillColor = fillColor is { } f ? Faded(f) : null;
            }
            var thickness = look switch { "Keystone" => 10, "Notable" => 7, "Ring" => 8, _ => 5 };
            _nodeLayers.Add((geometry, fillColor is { } c ? Palette.Brush(c) : null, stroke, thickness));
        }
    }

    private static Color Faded(Color color) => Color.FromArgb(72, color.R, color.G, color.B);

    private static string LookOf(TreeNode node) => node.Type switch
    {
        "Mastery" or "ClassStart" or "AscendClassStart" => "Ring",
        "Notable" => "Notable",
        "Keystone" => "Keystone",
        "Socket" => "Socket",
        _ => "Normal",
    };

    // Node power (PoB's heat map): a glow under each unallocated passive, stronger the more it adds.
    private TreePower? _power;
    private Dictionary<int, NodePower> _powerById = [];
    private readonly List<(Geometry Geometry, IBrush Brush)> _powerLayers = [];
    private static readonly Color OffenceColour = Color.Parse("#FF5A3C");
    private static readonly Color DefenceColour = Color.Parse("#3C9BFF");

    /// <summary>Shows PoB's node power (null hides it).</summary>
    public void SetPower(TreePower? power)
    {
        _power = power?.Nodes is null ? null : power;
        _powerById = _power?.Nodes!.ToDictionary(n => n.Id) ?? [];
        BuildPowerLayers();
        ContentChanged();
        InvalidateVisual();
    }

    public bool HasPower => _power is not null;

    // Like PoB: colour = sqrt(value / max * 1.5), capped at full.
    private static double Intensity(double? value, double max) =>
        value is > 0 && max > 0 ? Math.Min(1, Math.Sqrt(value.Value / max * 1.5)) : 0;

    private void BuildPowerLayers()
    {
        _powerLayers.Clear();
        if (_power?.Max is not { } max || _tree is null) return;
        const int levels = 8;
        var buckets = new Dictionary<(bool Defence, int Level), StreamGeometryContext>();
        var geometries = new Dictionary<(bool, int), StreamGeometry>();
        void Add(bool defence, double intensity, TreeNode node)
        {
            var level = (int)Math.Ceiling(intensity * levels);
            if (level <= 0) return;
            var key = (defence, level);
            if (!buckets.TryGetValue(key, out var ctx))
            {
                var geometry = new StreamGeometry();
                geometries[key] = geometry;
                buckets[key] = ctx = geometry.Open();
            }
            AddCircle(ctx, node.X, node.Y, RadiusOf(node) + 34);
        }
        foreach (var node in _tree.Nodes)
        {
            if (_allocated.Contains(node.Id) || !_powerById.TryGetValue(node.Id, out var p) || IsDimmed(node)) continue;
            if (_power.Stat is null)
            {
                Add(false, Intensity(p.Offence, max.Offence), node);
                Add(true, Intensity(p.Defence, max.Defence), node);
            }
            else
            {
                Add(false, Intensity(p.Single, max.Single), node);
            }
        }
        foreach (var ctx in buckets.Values) ctx.Dispose();
        foreach (var ((defence, level), geometry) in geometries.OrderBy(g => g.Key.Item2))
        {
            var colour = defence ? DefenceColour : OffenceColour;
            var alpha = (byte)(40 + 170 * level / (double)levels);
            _powerLayers.Add((geometry, Palette.Brush(Color.FromArgb(alpha, colour.R, colour.G, colour.B))));
        }
    }

    private void DrawPower(DrawingContext context)
    {
        foreach (var (geometry, brush) in _powerLayers) context.DrawGeometry(brush, null, geometry);
    }

    /// <summary>The node power line for a tooltip, if shown.</summary>
    private string? PowerText(TreeNode node)
    {
        if (_power is null || !_powerById.TryGetValue(node.Id, out var p)) return null;
        static string Num(double v) => (v >= 0 ? "+" : "−") + (Math.Abs(v) >= 100 ? Math.Abs(v).ToString("N0") : Math.Abs(v).ToString("0.##"));
        var allocated = _allocated.Contains(node.Id);
        if (_power.Stat is null)
        {
            if (p.Offence is null && p.Defence is null) return null;
            return $"Node power: offence {(p.Offence ?? 0) * 100:0.#}%, defence {p.Defence ?? 0:0.##}";
        }
        if (p.Single is not { } single) return null;
        var label = _power.Label ?? _power.Stat;
        var verb = allocated ? "Removing it" : "Node power";
        var text = $"{verb}: {Num(allocated ? -single : single)} {label}";
        if (p.Path is { } path && Math.Abs(path - single) > 1e-9)
        {
            text += allocated ? $" ({Num(-path)} with the nodes that need it)" : $" ({Num(path)} with the path)";
        }
        return text;
    }

    // Compare overlay: the other build's tree drawn under this one, and rings on the differences.
    private HashSet<int>? _theirs;
    private bool _showUnderlay = true, _showDifferences;
    private Geometry? _missingRings, _extraRings, _underLinks, _underNodes;

    /// <summary>The passives another build allocates (null clears the comparison).</summary>
    public void SetCompareTree(IEnumerable<int>? theirs)
    {
        _theirs = theirs?.ToHashSet();
        RefreshCompare();
    }

    /// <summary>Draw the other build's tree underneath this one.</summary>
    public bool ShowUnderlay
    {
        get => _showUnderlay;
        set { _showUnderlay = value; RefreshCompare(); }
    }

    /// <summary>Ring the passives only one of the two builds has.</summary>
    public bool ShowDifferences
    {
        get => _showDifferences;
        set { _showDifferences = value; RefreshCompare(); }
    }

    public bool HasCompareTree => _theirs is not null;
    public int MissingCount { get; private set; }
    public int ExtraCount { get; private set; }

    private void RefreshCompare()
    {
        BuildCompareRings();
        ContentChanged();
        InvalidateVisual();
    }

    private static bool Counts(TreeNode node) => node.Id < 65536 && node.Type is not ("ClassStart" or "AscendClassStart");

    private void BuildCompareRings()
    {
        _missingRings = _extraRings = _underLinks = _underNodes = null;
        MissingCount = ExtraCount = 0;
        if (_theirs is null || _tree is null) return;

        var missing = new StreamGeometry();
        var extra = new StreamGeometry();
        var nodes = new StreamGeometry();
        using (var missingCtx = missing.Open())
        using (var extraCtx = extra.Open())
        using (var nodeCtx = nodes.Open())
        {
            foreach (var node in _tree.Nodes)
            {
                var theirs = _theirs.Contains(node.Id);
                var mine = _allocated.Contains(node.Id);
                if (theirs) AddCircle(nodeCtx, node.X, node.Y, RadiusOf(node) + 16);
                if (!Counts(node) || theirs == mine) continue;
                if (theirs) { MissingCount++; AddCircle(missingCtx, node.X, node.Y, RadiusOf(node) + 14); }
                else { ExtraCount++; AddCircle(extraCtx, node.X, node.Y, RadiusOf(node) + 14); }
            }
        }
        var links = new StreamGeometry();
        using (var ctx = links.Open())
        {
            foreach (var link in _tree.Links)
            {
                if (!_theirs.Contains(link.A) || !_theirs.Contains(link.B)) continue;
                if (!_nodes.TryGetValue(link.A, out var a) || !_nodes.TryGetValue(link.B, out var b)) continue;
                if (link.Arc is { } arc)
                {
                    ctx.BeginFigure(ArcPoint(arc, arc.Start), false);
                    ctx.ArcTo(ArcPoint(arc, arc.Start + arc.Sweep), new Size(arc.Radius, arc.Radius), 0, false, SweepDirection.Clockwise);
                    ctx.EndFigure(false);
                }
                else
                {
                    ctx.BeginFigure(new Point(a.X, a.Y), false);
                    ctx.LineTo(new Point(b.X, b.Y));
                    ctx.EndFigure(false);
                }
            }
        }
        _missingRings = missing;
        _extraRings = extra;
        _underLinks = links;
        _underNodes = nodes;
    }

    private static readonly Color UnderlayColour = Color.FromArgb(105, 0x4F, 0xC3, 0xF7);

    /// <summary>The other build's tree: a soft blue band along its paths, under everything else.</summary>
    private void DrawUnderlay(DrawingContext context)
    {
        if (!_showUnderlay || _underLinks is null || _underNodes is null) return;
        var width = Math.Max(30, 5 / _drawScale);
        var brush = Palette.Brush(UnderlayColour);
        context.DrawGeometry(null, new Pen(brush, width, lineCap: PenLineCap.Round), _underLinks);
        context.DrawGeometry(brush, null, _underNodes);
    }

    private void DrawCompareRings(DrawingContext context)
    {
        if (!_showDifferences) return;
        var width = Math.Max(12, 2.6 / _drawScale);
        if (_missingRings is not null) context.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#4FD1A5")), width), _missingRings);
        if (_extraRings is not null) context.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#E5736B")), width), _extraRings);
    }

    private void BuildSearchRings()
    {
        BuildCompareRings();
        BuildPowerLayers();
        if (_searchMatches.Count == 0 || _tree is null)
        {
            _searchRings = null;
            return;
        }
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            foreach (var id in _searchMatches)
            {
                if (_nodes.TryGetValue(id, out var node))
                {
                    AddCircle(ctx, node.X, node.Y, RadiusOf(node) + 22);
                }
            }
        }
        _searchRings = geometry;
    }

    private static Point ArcPoint(TreeArc arc, double angle) =>
        new(arc.CenterX + Math.Sin(angle) * arc.Radius, arc.CenterY - Math.Cos(angle) * arc.Radius);

    private static void AddCircle(StreamGeometryContext ctx, double x, double y, double r)
    {
        ctx.BeginFigure(new Point(x + r, y), true);
        ctx.ArcTo(new Point(x - r, y), new Size(r, r), 0, false, SweepDirection.Clockwise);
        ctx.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise);
        ctx.EndFigure(true);
    }

    // ---- Drawing ------------------------------------------------------------

    // ---- Cached rendering -----------------------------------------------------
    //
    // The tree is drawn into an image (with a margin around the visible area).
    // While the user drags or scrolls, that image is just moved and scaled, which
    // costs almost nothing per frame. Shortly after the view stops moving, the
    // image is redrawn sharply at the new position and zoom.

    private RenderTargetBitmap? _cache;
    private double _cacheScale;
    private Vector _cacheOffset;
    private Size _cacheSize;
    private double _cacheDpi = 1;
    private double _cacheDpiForDraw = 1;
    // The scale and visible tree area of the image being drawn (the main image or the overview).
    private double _drawScale = 0.05;
    private Rect _drawView;

    // A low-resolution image of the whole tree, drawn under the main image so that areas the
    // main image doesn't cover yet (fast panning or zooming out) show the tree, not a blank.
    private RenderTargetBitmap? _overview;
    private Rect _overviewRect;
    private bool _overviewDirty = true;
    private const double OverviewPixels = 2600;
    private bool _cacheDirty = true;
    private DateTime _lastInteraction = DateTime.MinValue;
    private DispatcherTimer? _settleTimer;
    private const double CacheMarginFraction = 0.35;
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(140);

    /// <summary>Marks the cached image out of date (tree, build, search or size changed).</summary>
    private void InvalidateCache()
    {
        _cacheDirty = true;
        InvalidateVisual();
    }

    /// <summary>The tree's content changed (allocation, search, art): both images need redrawing.</summary>
    private void ContentChanged()
    {
        _overviewDirty = true;
        _cacheDirty = true;
    }

    private void RebuildOverview(double dpi)
    {
        if (_tree is null) return;
        var b = _tree.Bounds;
        var rect = new Rect(b.MinX, b.MinY, b.MaxX - b.MinX, b.MaxY - b.MinY).Inflate(1500);
        var scale = OverviewPixels / Math.Max(rect.Width, rect.Height);
        var pixels = new PixelSize((int)Math.Ceiling(rect.Width * scale), (int)Math.Ceiling(rect.Height * scale));
        if (_overview is null || _overview.PixelSize != pixels)
        {
            _overview?.Dispose();
            _overview = new RenderTargetBitmap(pixels, new Vector(96, 96));
        }
        var (savedScale, savedView, savedDpi) = (_drawScale, _drawView, _cacheDpiForDraw);
        _drawScale = scale;
        _drawView = rect;
        _cacheDpiForDraw = 1;
        using (var ctx = _overview.CreateDrawingContext())
        {
            ctx.FillRectangle(Palette.Brush(Palette.Background), new Rect(0, 0, pixels.Width, pixels.Height));
            DrawTree(ctx, Matrix.CreateTranslation(-rect.X, -rect.Y) * Matrix.CreateScale(scale, scale));
        }
        (_drawScale, _drawView, _cacheDpiForDraw) = (savedScale, savedView, savedDpi);
        _overviewRect = rect;
        _overviewDirty = false;
    }

    /// <summary>The view moved: show the cached image transformed now, redraw sharply once it settles.</summary>
    private void ViewMoved()
    {
        _lastInteraction = DateTime.UtcNow;
        _settleTimer ??= new DispatcherTimer(SettleDelay, DispatcherPriority.Background, (_, _) =>
        {
            if (DateTime.UtcNow - _lastInteraction >= SettleDelay)
            {
                _settleTimer!.Stop();
                InvalidateCache();
            }
        });
        _settleTimer.Stop();
        _settleTimer.Start();
        InvalidateVisual();
    }

    private bool IsInteracting => DateTime.UtcNow - _lastInteraction < SettleDelay;

    /// <summary>Total time spent in Render and the number of calls (for diagnostics).</summary>
    public (double TotalMs, int Calls) RenderStats { get; private set; }

    public override void Render(DrawingContext context)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try { RenderCore(context); }
        finally
        {
            RenderStats = (RenderStats.TotalMs + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, RenderStats.Calls + 1);
        }
    }

    private void RenderCore(DrawingContext context)
    {
        var size = Bounds.Size;
        context.FillRectangle(Palette.Brush(Palette.Background), new Rect(size));

        if (_tree is null)
        {
            DrawCentredText(context, "Load a build to see its passive tree", size);
            return;
        }
        if (size.Width <= 0 || size.Height <= 0) return;

        if ((_fitPending || (_autoFit && size != _fitSize)))
        {
            FitTo(_fitTarget, size);
            _fitSize = size;
            _fitPending = false;
            _cacheDirty = true;
        }

        var dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var needRebuild = _cache is null || size != _cacheSize || dpi != _cacheDpi
            || (_cacheDirty && !IsInteracting);
        if (needRebuild)
        {
            RebuildCache(size, dpi);
        }

        // Under it, the whole-tree overview, for any area the main image doesn't cover yet.
        var margin = new Vector(size.Width * CacheMarginFraction, size.Height * CacheMarginFraction);
        var ratio = _scale / _cacheScale;
        var covered = new Rect(-margin.X, -margin.Y, size.Width + 2 * margin.X, size.Height + 2 * margin.Y)
            .TransformToAABB(Matrix.CreateTranslation(-_cacheOffset.X, -_cacheOffset.Y) * Matrix.CreateScale(ratio, ratio) * Matrix.CreateTranslation(_offset.X, _offset.Y));
        if (!covered.Contains(new Rect(size)))
        {
            if (_overviewDirty || _overview is null) RebuildOverview(dpi);
            if (_overview is not null)
            {
                var r = _overviewRect;
                var dest = new Rect(r.X * _scale + _offset.X, r.Y * _scale + _offset.Y, r.Width * _scale, r.Height * _scale);
                using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
                {
                    context.DrawImage(_overview, new Rect(_overview.Size), dest);
                }
            }
        }

        // The main image, moved and scaled from where it was drawn to where the view is now.
        var toNow = Matrix.CreateTranslation(-_cacheOffset.X, -_cacheOffset.Y)
            * Matrix.CreateScale(ratio, ratio)
            * Matrix.CreateTranslation(_offset.X, _offset.Y);
        // When the image is shown 1:1 (view settled) no filtering is needed; while
        // zooming, cheap bilinear filtering keeps every frame fast.
        var quality = Math.Abs(ratio - 1) < 1e-9 ? BitmapInterpolationMode.None : BitmapInterpolationMode.LowQuality;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = quality }))
        using (context.PushTransform(toNow))
        {
            var dest = new Rect(-margin.X, -margin.Y, size.Width + 2 * margin.X, size.Height + 2 * margin.Y);
            context.DrawImage(_cache!, new Rect(_cache!.Size), dest);
        }

        // Live overlays: cheap, drawn every frame at the current view.
        var transform = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset.X, _offset.Y);
        if (_preview is { } preview && _hovered is { } target && preview.Node == target.Id && _previewPath.Count > 0)
        {
            var color = preview.Allocated ? Color.Parse("#E5736B") : Color.Parse("#6FD38A");
            var pen = new Pen(Palette.Brush(color), Math.Max(7, 1.6 / _scale));
            using (context.PushTransform(transform))
            {
                foreach (var id in _previewPath)
                {
                    if (_nodes.TryGetValue(id, out var pathNode))
                    {
                        var r = RadiusOf(pathNode) + 8;
                        context.DrawEllipse(null, pen, new Point(pathNode.X, pathNode.Y), r, r);
                    }
                }
            }
        }
        if (_hovered is { } hovered)
        {
            using (context.PushTransform(transform))
            {
                if (hovered.Type == "Socket") DrawJewelRadius(context, hovered);
                var r = RadiusOf(hovered) + 12;
                context.DrawEllipse(null, new Pen(Brushes.White, Math.Max(6, 1.5 / _scale)), new Point(hovered.X, hovered.Y), r, r);
            }
            if (TooltipReady(hovered)) DrawTooltip(context, hovered, size);
        }
    }

    private static readonly Color[] RadiusColours = [Color.Parse("#E39A4C"), Color.Parse("#66FFCC"), Color.Parse("#6F7BFF"), Color.Parse("#C77DFF"), Color.Parse("#5FD068")];

    /// <summary>A jewel socket's radius: the socketed jewel's, or the standard radii for an empty socket.</summary>
    private void DrawJewelRadius(DrawingContext context, TreeNode socket)
    {
        var centre = new Point(socket.X, socket.Y);
        var width = Math.Max(6, 1.6 / _scale);
        if (_jewelRadii.TryGetValue(socket.Id.ToString(), out var radius))
        {
            var colour = Color.Parse("#66FFCC");
            context.DrawEllipse(Palette.Brush(Color.FromArgb(26, colour.R, colour.G, colour.B)), new Pen(Palette.Brush(colour), width), centre, radius.Outer, radius.Outer);
            if (radius.Inner > 0) context.DrawEllipse(null, new Pen(Palette.Brush(colour), width), centre, radius.Inner, radius.Inner);
            return;
        }
        for (var i = 0; i < _radii.Count && i < RadiusColours.Length; i++)
        {
            var c = RadiusColours[i];
            context.DrawEllipse(null, new Pen(Palette.Brush(Color.FromArgb(150, c.R, c.G, c.B)), width, new DashStyle([6, 4], 0)), centre, _radii[i].Outer, _radii[i].Outer);
        }
    }

    /// <summary>The radius text for a jewel socket's tooltip.</summary>
    private string? RadiusText(TreeNode node)
    {
        if (node.Type != "Socket") return null;
        if (_jewelRadii.TryGetValue(node.Id.ToString(), out var radius))
        {
            return $"{radius.Jewel}: {radius.Label} radius";
        }
        if (_socketJewels.ContainsKey(node.Id.ToString())) return null; // a jewel without a radius (cluster, abyss...)
        return _radii.Count > 0 ? "Rings: " + string.Join(", ", _radii.Select(r => r.Label)) + " radius" : null;
    }

    private void RebuildCache(Size size, double dpi)
    {
        var margin = new Vector(size.Width * CacheMarginFraction, size.Height * CacheMarginFraction);
        var logical = new Size(size.Width + 2 * margin.X, size.Height + 2 * margin.Y);
        var pixels = new PixelSize((int)Math.Ceiling(logical.Width * dpi), (int)Math.Ceiling(logical.Height * dpi));

        if (_cache is null || _cache.PixelSize != pixels || _cacheDpi != dpi)
        {
            _cache?.Dispose();
            _cache = new RenderTargetBitmap(pixels, new Vector(96 * dpi, 96 * dpi));
        }

        _cacheDpiForDraw = dpi;
        _drawScale = _scale;
        _drawView = VisibleTreeRect();
        using (var ctx = _cache.CreateDrawingContext())
        {
            ctx.FillRectangle(Palette.Brush(Palette.Background), new Rect(logical));
            var transform = Matrix.CreateScale(_scale, _scale) * Matrix.CreateTranslation(_offset.X + margin.X, _offset.Y + margin.Y);
            DrawTree(ctx, transform);
        }

        _cacheScale = _scale;
        _cacheOffset = _offset;
        _cacheSize = size;
        _cacheDpi = dpi;
        _cacheDirty = false;
        LastCacheRebuild = DateTime.UtcNow;
    }

    /// <summary>When the tree image was last redrawn (for diagnostics).</summary>
    public DateTime LastCacheRebuild { get; private set; }

    /// <summary>Draws the whole tree at a given tree-to-screen transform.</summary>
    private void DrawTree(DrawingContext context, Matrix transform)
    {
        if (_art is { } art)
        {
            DrawArtTree(context, transform, art);
            return;
        }
        // Keep lines visible when zoomed out: at least ~1.2 px wide on screen.
        var linkWidth = Math.Max(9, 1.2 / _drawScale);
        using (context.PushTransform(transform))
        {
            DrawPower(context);
            DrawUnderlay(context);
            context.DrawGeometry(null, new Pen(Palette.Brush(Faded(Palette.Link)), linkWidth), _dimLinks!);
            context.DrawGeometry(null, new Pen(Palette.Brush(Palette.Link), linkWidth), _links!);
            context.DrawGeometry(null, new Pen(Palette.Brush(Palette.Accent), linkWidth * 1.6), _activeLinks!);

            foreach (var (geometry, fill, stroke, thickness) in _nodeLayers)
            {
                context.DrawGeometry(fill, new Pen(Palette.Brush(stroke), Math.Max(thickness, 0.8 / _drawScale)), geometry);
            }
            foreach (var node in _tree!.Nodes)
            {
                if (node.Type == "Socket" && _allocated.Contains(node.Id)) DrawSocketedJewel(context, node);
            }

            DrawCompareRings(context);
            if (_searchRings is not null)
            {
                context.DrawGeometry(null, new Pen(Palette.Brush(Palette.Search), Math.Max(10, 2 / _drawScale)), _searchRings);
            }
        }
    }

    /// <summary>
    /// Draws the tree with PoB's pictures, in PoB's order: class art, group and ascendancy
    /// backgrounds, links, mastery glows, then each node's icon and frame (and socketed jewels).
    /// </summary>
    private void DrawArtTree(DrawingContext context, Matrix transform, TreeArtSet art)
    {
        var linkWidth = Math.Max(9, 1.2 / _drawScale);
        // Pictures come pre-shrunk to the nearest size (TreeArtSet), so bilinear filtering is enough.
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.LowQuality }))
        using (context.PushTransform(transform))
        {
            var view = _drawView;
            if (_classIndex is { } classIndex && art.Data.ClassArt.TryGetValue(classIndex.ToString(), out var classArt))
            {
                DrawPicture(context, art, classArt.Image, classArt.X, classArt.Y, view);
            }
            foreach (var group in art.Data.Groups)
            {
                if (group.Ascendancy is { } ascendancy && !_ascendancyIds.Contains(ascendancy))
                {
                    using (context.PushOpacity(0.5)) DrawPicture(context, art, group.Image, group.X, group.Y, view);
                }
                else
                {
                    DrawPicture(context, art, group.Image, group.X, group.Y, view, group.Half == true);
                }
            }

            DrawPower(context);
            DrawUnderlay(context);
            context.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#3A3A33")), linkWidth), _dimLinks!);
            context.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#5A5547")), linkWidth), _links!);
            context.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#D8B25A")), linkWidth * 1.6), _activeLinks!);

            foreach (var node in _tree!.Nodes)
            {
                if (_allocated.Contains(node.Id) && TryGetNodeArt(art, node.Id, out var nodeArt) && nodeArt.Effect is { } effect)
                {
                    DrawPicture(context, art, effect, node.X, node.Y, view);
                }
            }
            foreach (var node in _tree.Nodes)
            {
                if (!TryGetNodeArt(art, node.Id, out var nodeArt))
                {
                    // A cluster jewel passive without a picture: a plain circle.
                    if (node.Id >= 65536)
                    {
                        var on = _allocated.Contains(node.Id);
                        var r = RadiusOf(node);
                        context.DrawEllipse(Palette.Brush(on ? Palette.Accent : Palette.NodeFill),
                            new Pen(Palette.Brush(on ? Palette.Accent : node.Type is "Notable" ? Palette.NotableStroke : Palette.NodeStroke), Math.Max(6, 0.8 / _drawScale)),
                            new Point(node.X, node.Y), r, r);
                    }
                    continue;
                }
                var allocated = _allocated.Contains(node.Id);
                var icon = allocated ? nodeArt.Icon?.Alloc : nodeArt.Icon?.Unalloc;
                var frame = allocated ? nodeArt.Frame?.Alloc ?? nodeArt.Frame?.Unalloc : nodeArt.Frame?.Unalloc;
                DrawPicture(context, art, icon, node.X, node.Y, view);
                DrawPicture(context, art, frame, node.X, node.Y, view);
                if (allocated && node.Type == "Socket" && !DrawSocketedJewel(context, node)
                    && _jewels.TryGetValue(node.Id.ToString(), out var jewel))
                {
                    DrawPicture(context, art, jewel, node.X, node.Y, view);
                }
            }

            DrawCompareRings(context);
            if (_searchRings is not null)
            {
                context.DrawGeometry(null, new Pen(Palette.Brush(Palette.Search), Math.Max(12, 2.5 / _drawScale)), _searchRings);
            }
        }
    }

    /// <summary>
    /// The jewel in a socket, as ExileBuilder's icon for its kind (cluster by size, Timeless, Abyss,
    /// or a gem in its colour), outlined in its rarity colour; uniques also get an orange ring.
    /// Returns false when the socket is empty.
    /// </summary>
    private bool DrawSocketedJewel(DrawingContext context, TreeNode node)
    {
        if (!_socketJewels.TryGetValue(node.Id.ToString(), out var jewel)) return false;
        var rarity = jewel.Rarity switch
        {
            "UNIQUE" => Color.Parse("#E0883A"),
            "RARE" => Color.Parse("#E2D36B"),
            "MAGIC" => Color.Parse("#9A9AFF"),
            "RELIC" => Color.Parse("#7FE0A0"),
            _ => Color.Parse("#D8D8D8"),
        };
        var r = RadiusOf(node) * (_art is null ? 1.3 : 0.9);
        var centre = new Point(node.X, node.Y);
        context.DrawEllipse(Palette.Brush(Color.FromArgb(235, 18, 17, 15)), null, centre, r, r);
        if (jewel.Rarity is "UNIQUE" or "RELIC")
        {
            context.DrawEllipse(null, new Pen(Palette.Brush(rarity), Math.Max(r * 0.12, 1.2 / _drawScale)), centre, r, r);
        }
        var half = r * 0.8;
        ItemIcon.DrawJewel(context, jewel.Base, rarity, new Rect(node.X - half, node.Y - half, 2 * half, 2 * half));
        return true;
    }

    /// <summary>The part of the tree (in tree units) the cached image covers, to skip pictures outside it.</summary>
    private Rect VisibleTreeRect()
    {
        var size = Bounds.Size;
        var margin = new Vector(size.Width * CacheMarginFraction, size.Height * CacheMarginFraction);
        var topLeft = ToTree(new Point(-margin.X, -margin.Y));
        var bottomRight = ToTree(new Point(size.Width + margin.X, size.Height + margin.Y));
        return new Rect(topLeft, bottomRight);
    }

    /// <summary>Draws a picture centred at (x, y) the size PoB draws it: w x 1.33 x 2 tree units wide.</summary>
    private void DrawPicture(DrawingContext context, TreeArtSet art, string? key, double x, double y, Rect view, bool half = false)
    {
        // Screen pixels per picture pixel: PoB draws a picture pixel as 2.66 tree units.
        var pixelsPerSourcePixel = 2.66 * _drawScale * _cacheDpiForDraw;
        if (!art.TryGet(key, pixelsPerSourcePixel, out var bitmap, out var source, out var full)) return;
        var w = full.Width * 1.33;
        var h = full.Height * 1.33;
        if (half)
        {
            // The picture is the top half of a circle; the bottom half is the same picture flipped.
            var top = new Rect(x - w, y - 2 * h, 2 * w, 2 * h);
            if (!top.Inflate(2 * h).Intersects(view)) return;
            context.DrawImage(bitmap, source, top);
            using (context.PushTransform(Matrix.CreateScale(1, -1) * Matrix.CreateTranslation(0, 2 * y)))
            {
                context.DrawImage(bitmap, source, top);
            }
            return;
        }
        var dest = new Rect(x - w, y - h, 2 * w, 2 * h);
        if (!dest.Intersects(view)) return;
        context.DrawImage(bitmap, source, dest);
    }

    /// <summary>Times a full tree redraw, for checking performance.</summary>
    public TimeSpan MeasureRedraw()
    {
        var size = Bounds.Size;
        var dpi = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        RebuildCache(size, dpi);
        return timer.Elapsed;
    }

    private void DrawTooltip(DrawingContext context, TreeNode node, Size size)
    {
        var (name, stats) = Describe(node);
        var allocated = _allocated.Contains(node.Id);
        var typeface = new Typeface(FontFamily.Default);
        var boldface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

        var title = Text(name ?? node.Type, boldface, 15, allocated ? Palette.Accent : Palette.Text);
        var subtitle = Text($"{TypeLabel(node)} · {(allocated ? "allocated" : "not allocated")}", typeface, 12, Palette.TextQuiet);
        var lines = (stats ?? []).Select(s => Text(s, typeface, 13, Palette.Text, 380)).ToList();
        var extra = new List<FormattedText>();
        if (node.Type == "Socket" && _socketJewels.TryGetValue(node.Id.ToString(), out var jewel))
        {
            // The socketed jewel: name, base, then its lines. For a cluster jewel the passive it
            // grants and its notables stand out, as in the game's tooltip.
            var rarityColour = jewel.Rarity switch
            {
                "UNIQUE" => Color.Parse("#AF6025"),
                "RARE" => Color.Parse("#E2D36B"),
                "MAGIC" => Color.Parse("#8888FF"),
                _ => Palette.Text,
            };
            lines.Add(Text(jewel.Name ?? jewel.Base ?? "Jewel", boldface, 13, rarityColour, 380));
            if (jewel.Base is { } jewelBase && jewelBase != jewel.Name) lines.Add(Text(jewelBase, typeface, 12, Palette.TextQuiet, 380));
            foreach (var line in jewel.Lines ?? [])
            {
                if (jewel.Cluster == true && line.StartsWith("1 Added Passive Skill is ", StringComparison.Ordinal) && !line.Contains("Jewel Socket"))
                {
                    lines.Add(Text("Notable: " + line["1 Added Passive Skill is ".Length..], boldface, 12.5, Color.Parse("#E8C26A"), 380));
                }
                else if (jewel.Cluster == true && line.StartsWith("Added Small Passive Skills", StringComparison.Ordinal))
                {
                    lines.Add(Text(line, typeface, 12.5, Color.Parse("#B9C7FF"), 380));
                }
                else
                {
                    lines.Add(Text(line, typeface, 12, Color.Parse("#8888FF"), 380));
                }
            }
        }
        if (RadiusText(node) is { } radiusText)
        {
            lines.Add(Text(radiusText, typeface, 12, Color.Parse("#66FFCC"), 380));
        }
        if (PowerText(node) is { } powerText)
        {
            lines.Add(Text(powerText, boldface, 12.5, _allocated.Contains(node.Id) ? Palette.TextQuiet : Color.Parse("#FF8A6B"), 380));
        }
        if (_preview is { } preview && preview.Node == node.Id)
        {
            foreach (var line in preview.Lines)
            {
                var (color, face) = line.Tone switch
                {
                    "positive" => (Color.Parse("#6FD38A"), typeface),
                    "negative" => (Color.Parse("#E5736B"), typeface),
                    "header" => (Palette.Text, boldface),
                    _ => (Palette.TextQuiet, typeface),
                };
                extra.Add(Text(line.Text, face, 12.5, color, 380));
            }
            var hint = preview.Allocated ? $"Click to remove{(preview.Path.Count > 1 ? $" ({preview.Path.Count} nodes)" : "")}"
                : preview.MasteryOptions is { Count: > 0 } ? "Click to choose a mastery effect"
                : preview.CanAllocate ? $"Click to allocate ({preview.Path.Count} point{(preview.Path.Count == 1 ? "" : "s")})"
                : preview.Granted ? "Granted by an item"
                : "Not reachable from your allocated passives";
            extra.Add(Text(hint, typeface, 12, Palette.Accent, 380));
        }

        const double pad = 12;
        // Keep it on screen below the tree's top bar: if PoB's list of stat changes is too long,
        // show what fits and say how many more there are.
        var bottom = size.Height - TooltipBottomInset;
        var available = bottom - TooltipTopInset - 8;
        double Height() => pad * 2 + title.Height + subtitle.Height + (lines.Count > 0 ? 8 : 0) + lines.Sum(l => l.Height + 2)
            + (extra.Count > 0 ? 10 : 0) + extra.Sum(l => l.Height + 2);
        if (Height() > available && extra.Count > 2)
        {
            var hidden = 0;
            while (Height() > available - 20 && extra.Count > 2)
            {
                extra.RemoveAt(extra.Count - 1);
                hidden++;
            }
            extra.Add(Text($"... and {hidden} more", typeface, 12, Palette.TextQuiet, 380));
        }
        var width = Math.Max(title.Width, Math.Max(subtitle.Width, lines.Concat(extra).Select(l => l.Width).DefaultIfEmpty(0).Max())) + pad * 2;
        var height = pad * 2 + title.Height + subtitle.Height + (lines.Count > 0 ? 8 : 0) + lines.Sum(l => l.Height + 2)
            + (extra.Count > 0 ? 10 : 0) + extra.Sum(l => l.Height + 2);

        var x = _tooltipOnLeft ? _hoverPoint.X - width - 18 : _hoverPoint.X + 18;
        if (x + width > size.Width - 8) x = _hoverPoint.X - width - 18;
        if (x < 8) x = Math.Min(_hoverPoint.X + 18, size.Width - width - 8);
        x = Math.Max(8, x);
        var y = Math.Max(TooltipTopInset, _hoverPoint.Y + 18);
        if (y + height > bottom) y = Math.Max(TooltipTopInset, bottom - height);

        var box = new Rect(x, y, width, height);
        context.DrawRectangle(Palette.Brush(Color.FromArgb(240, 21, 26, 32)), new Pen(Palette.Brush(allocated ? Palette.AccentSoft : Palette.PanelBorder), 1), box, 6, 6);
        var cursor = new Point(x + pad, y + pad);
        context.DrawText(title, cursor);
        cursor = cursor.WithY(cursor.Y + title.Height);
        context.DrawText(subtitle, cursor);
        cursor = cursor.WithY(cursor.Y + subtitle.Height + 8);
        foreach (var line in lines)
        {
            context.DrawText(line, cursor);
            cursor = cursor.WithY(cursor.Y + line.Height + 2);
        }
        if (extra.Count > 0)
        {
            context.DrawLine(new Pen(Palette.Brush(Palette.PanelBorder), 1), new Point(x + pad, cursor.Y + 3), new Point(x + width - pad, cursor.Y + 3));
            cursor = cursor.WithY(cursor.Y + 10);
            foreach (var line in extra)
            {
                context.DrawText(line, cursor);
                cursor = cursor.WithY(cursor.Y + line.Height + 2);
            }
        }
    }

    private static string TypeLabel(TreeNode node) => node.Type switch
    {
        "Normal" => node.Ascendancy is null ? "Passive" : $"{node.Ascendancy} passive",
        "Notable" => node.Ascendancy is null ? "Notable" : $"{node.Ascendancy} notable",
        "Socket" => "Jewel socket",
        "ClassStart" => "Class start",
        "AscendClassStart" => "Ascendancy start",
        _ => node.Type,
    };

    /// <summary>A node's name and stats as this build gets them (mastery choices, conversions).</summary>
    private (string? Name, IReadOnlyList<string>? Stats) Describe(TreeNode node) =>
        _allocatedInfo.TryGetValue(node.Id, out var info) && info.Name is not null
            ? (info.Name, info.Stats)
            : (node.Name, node.Stats);

    private static FormattedText Text(string text, Typeface typeface, double size, Color color, double maxWidth = 0)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, Palette.Brush(color));
        if (maxWidth > 0) formatted.MaxTextWidth = maxWidth;
        return formatted;
    }

    private static void DrawCentredText(DrawingContext context, string text, Size size)
    {
        var formatted = Text(text, new Typeface(FontFamily.Default), 16, Palette.TextQuiet);
        context.DrawText(formatted, new Point((size.Width - formatted.Width) / 2, (size.Height - formatted.Height) / 2));
    }

    // ---- View and input -----------------------------------------------------

    private void FitTo(Rect target, Size size)
    {
        _scale = Math.Clamp(Math.Min(size.Width / target.Width, size.Height / target.Height) * 0.92, MinScale, MaxScale);
        _offset = new Vector(size.Width / 2 - target.Center.X * _scale, size.Height / 2 - target.Center.Y * _scale);
    }

    private Point ToTree(Point screen) => new((screen.X - _offset.X) / _scale, (screen.Y - _offset.Y) / _scale);

    private TreeNode? NodeAt(Point screen)
    {
        var p = ToTree(screen);
        var slack = 6 / _scale;
        TreeNode? best = null;
        var bestDistance = double.MaxValue;
        var cx = (int)Math.Floor(p.X / GridCell);
        var cy = (int)Math.Floor(p.Y / GridCell);
        for (var gx = cx - 1; gx <= cx + 1; gx++)
        for (var gy = cy - 1; gy <= cy + 1; gy++)
        {
            if (!_grid.TryGetValue((gx, gy), out var cell)) continue;
            foreach (var node in cell)
            {
                var d = Math.Sqrt((node.X - p.X) * (node.X - p.X) + (node.Y - p.Y) * (node.Y - p.Y));
                if (d <= RadiusOf(node) + slack && d < bestDistance)
                {
                    best = node;
                    bestDistance = d;
                }
            }
        }
        return best;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragStart = e.GetPosition(this);
            _pressPoint = _dragStart;
            _dragging = false;
            _dragOffset = _offset;
            e.Pointer.Capture(this);
            Focus();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_dragStart is { } start)
        {
            // Small movements while the button is down still count as a click.
            var moved = position - start;
            if (!_dragging && Math.Abs(moved.X) + Math.Abs(moved.Y) < 5) return;
            if (!_dragging)
            {
                _dragging = true;
                _autoFit = false;
                SetHovered(null, position);
            }
            _offset = _dragOffset + moved;
            ViewMoved();
            return;
        }
        var node = _tree is null ? null : NodeAt(position);
        if (node is null && _hovered is not null)
        {
            LeaveHoveredSoon(position);
            return;
        }
        _unhoverTimer?.Stop();
        if (node != _hovered || (node is not null && position != _hoverPoint))
        {
            SetHovered(node, position);
        }
    }

    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private bool _tooltipOnLeft;
    private DateTime _hoverStarted;
    private DispatcherTimer? _tooltipTimer;

    // How long to wait for PoB's stat changes before showing a node's tooltip without them. Showing
    // it at once and then growing it when they arrive (a moment later) made it jump about.
    private static readonly TimeSpan TooltipWait = TimeSpan.FromMilliseconds(220);

    /// <summary>
    /// Whether to show the hovered node's tooltip now: once its stat changes are in, or after a
    /// short wait (they might not come, for example while PoB is busy).
    /// </summary>
    private bool TooltipReady(TreeNode hovered)
    {
        if (_preview?.Node == hovered.Id) return true;
        var waited = DateTime.UtcNow - _hoverStarted;
        if (waited >= TooltipWait) return true;
        _tooltipTimer ??= new DispatcherTimer(DispatcherPriority.Normal);
        _tooltipTimer.Stop();
        _tooltipTimer.Interval = TooltipWait - waited + TimeSpan.FromMilliseconds(5);
        _tooltipTimer.Tick -= TooltipTimerTick;
        _tooltipTimer.Tick += TooltipTimerTick;
        _tooltipTimer.Start();
        return false;
    }

    private void TooltipTimerTick(object? sender, EventArgs e)
    {
        _tooltipTimer?.Stop();
        InvalidateVisual();
    }
    private DispatcherTimer? _unhoverTimer;

    private void SetHovered(TreeNode? node, Point position)
    {
        var changed = node != _hovered;
        // Set the cursor only when it changes: setting it on every move makes it flicker on Windows.
        var cursor = node is null ? Cursor.Default : HandCursor;
        if (!ReferenceEquals(Cursor, cursor)) Cursor = cursor;
        _hovered = node;
        _hoverPoint = position;
        if (changed)
        {
            _preview = null;
            _previewPath = [];
            // Keep the tooltip on the same side of the pointer from node to node, and switch only when
            // it wouldn't fit there: switching back and forth looks like flicker.
            if (_tooltipOnLeft ? position.X - 18 - 420 < 8 : position.X + 18 + 420 > Bounds.Width - 8)
            {
                _tooltipOnLeft = !_tooltipOnLeft;
            }
            _hoverStarted = DateTime.UtcNow;
            HoveredNodeChanged?.Invoke(node);
        }
        InvalidateVisual();
    }

    /// <summary>
    /// The pointer left a node: keep its tooltip for a moment, so slipping across the gap to a
    /// neighbouring node doesn't make the tooltip blink off and on.
    /// </summary>
    private void LeaveHoveredSoon(Point position)
    {
        _unhoverTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Normal, (_, _) =>
        {
            _unhoverTimer!.Stop();
            SetHovered(null, _hoverPoint);
        });
        _hoverPoint = position;
        if (!_unhoverTimer.IsEnabled) _unhoverTimer.Start();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var wasDragging = _dragging;
        if (_dragStart is not null)
        {
            _dragStart = null;
            _dragging = false;
            if (wasDragging) ViewMoved();
        }
        e.Pointer.Capture(null);
        if (!wasDragging && _pressPoint is not null && _tree is not null && e.InitialPressMouseButton == MouseButton.Left)
        {
            var position = e.GetPosition(this);
            if (NodeAt(position) is { } node)
            {
                NodeClicked?.Invoke(node);
            }
            SetHovered(NodeAt(position), position);
        }
        _pressPoint = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _unhoverTimer?.Stop();
        if (_hovered is not null)
        {
            SetHovered(null, _hoverPoint);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_tree is null) return;
        var position = e.GetPosition(this);
        _autoFit = false;
        var before = ToTree(position);
        _scale = Math.Clamp(_scale * Math.Pow(1.18, e.Delta.Y), MinScale, MaxScale);
        // Keep the point under the cursor fixed while zooming.
        _offset = new Vector(position.X - before.X * _scale, position.Y - before.Y * _scale);
        SetHovered(NodeAt(position), position);
        ViewMoved();
        e.Handled = true;
    }
}
