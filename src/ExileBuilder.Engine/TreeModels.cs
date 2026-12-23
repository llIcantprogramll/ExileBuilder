using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>A passive tree version's layout, as PoB computes it (tree units, y pointing down).</summary>
public sealed record TreeData(
    [property: JsonPropertyName("treeVersion")] string TreeVersion,
    [property: JsonPropertyName("bounds")] TreeBounds Bounds,
    [property: JsonPropertyName("nodes")] IReadOnlyList<TreeNode> Nodes,
    [property: JsonPropertyName("links")] IReadOnlyList<TreeLink> Links,
    [property: JsonPropertyName("classes")] IReadOnlyList<TreeClass> Classes);

public sealed record TreeBounds(
    [property: JsonPropertyName("minX")] double MinX,
    [property: JsonPropertyName("minY")] double MinY,
    [property: JsonPropertyName("maxX")] double MaxX,
    [property: JsonPropertyName("maxY")] double MaxY);

public sealed record TreeNode(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("stats")] IReadOnlyList<string>? Stats,
    [property: JsonPropertyName("ascendancy")] string? Ascendancy,
    [property: JsonPropertyName("classStart")] int? ClassStart,
    [property: JsonPropertyName("group")] int? Group,
    [property: JsonPropertyName("orbit")] int? Orbit);

/// <summary>A link PoB draws between two nodes: a straight line, or an arc around a group centre.</summary>
public sealed record TreeLink(
    [property: JsonPropertyName("a")] int A,
    [property: JsonPropertyName("b")] int B,
    [property: JsonPropertyName("arc")] TreeArc? Arc);

/// <summary>
/// An arc on an orbit. Angles are PoB's: 0 at the top, increasing clockwise, so a
/// point is (cx + sin(angle) * r, cy - cos(angle) * r).
/// </summary>
public sealed record TreeArc(
    [property: JsonPropertyName("cx")] double CenterX,
    [property: JsonPropertyName("cy")] double CenterY,
    [property: JsonPropertyName("r")] double Radius,
    [property: JsonPropertyName("start")] double Start,
    [property: JsonPropertyName("sweep")] double Sweep);

public sealed record TreeClass(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("startNodeId")] int StartNodeId,
    [property: JsonPropertyName("ascendancies")] IReadOnlyList<string> Ascendancies);

/// <summary>The current build's allocated nodes, with the names and stats it actually gets from them.</summary>
public sealed record TreeState(
    [property: JsonPropertyName("treeVersion")] string TreeVersion,
    [property: JsonPropertyName("className")] string? ClassName,
    [property: JsonPropertyName("ascendancy")] string? Ascendancy,
    [property: JsonPropertyName("allocated")] IReadOnlyList<AllocatedNode> Allocated,
    [property: JsonPropertyName("points")] TreePoints? Points = null,
    [property: JsonPropertyName("jewels")] IReadOnlyDictionary<string, string>? Jewels = null,
    [property: JsonPropertyName("ascendancyIds")] IReadOnlyList<string>? AscendancyIds = null,
    [property: JsonPropertyName("jewelRadii")] IReadOnlyDictionary<string, JewelRadius>? JewelRadii = null,
    [property: JsonPropertyName("radii")] IReadOnlyList<JewelRadius>? Radii = null,
    [property: JsonPropertyName("socketJewels")] IReadOnlyDictionary<string, SocketJewel>? SocketJewels = null,
    [property: JsonPropertyName("clusterArt")] IReadOnlyDictionary<string, TreeNodeArt>? ClusterArt = null,
    [property: JsonPropertyName("clusterNodes")] IReadOnlyList<TreeNode>? ClusterNodes = null,
    [property: JsonPropertyName("clusterLinks")] IReadOnlyList<TreeLink>? ClusterLinks = null);

/// <summary>The jewel in a socket: its name, base and lines (for cluster jewels: the passives it adds and the notables).</summary>
public sealed record SocketJewel(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("base")] string? Base,
    [property: JsonPropertyName("rarity")] string? Rarity,
    [property: JsonPropertyName("cluster")] bool? Cluster,
    [property: JsonPropertyName("lines")] IReadOnlyList<string>? Lines);

/// <summary>A jewel's radius in tree units (inner is non-zero for ring-shaped radii such as Thread of Hope).</summary>
public sealed record JewelRadius(
    [property: JsonPropertyName("outer")] double Outer,
    [property: JsonPropertyName("inner")] double Inner,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("jewel")] string? Jewel = null);

/// <summary>Passive points used and available, and whether undo/redo are possible.</summary>
public sealed record TreePoints(
    [property: JsonPropertyName("used")] int Used,
    [property: JsonPropertyName("max")] int Max,
    [property: JsonPropertyName("ascendancyUsed")] int AscendancyUsed,
    [property: JsonPropertyName("ascendancyMax")] int AscendancyMax,
    [property: JsonPropertyName("canUndo")] bool CanUndo,
    [property: JsonPropertyName("canRedo")] bool CanRedo);

/// <summary>The build after a tree change: new stats and new allocation.</summary>
public sealed record TreeChange(
    [property: JsonPropertyName("summary")] BuildSummary Summary,
    [property: JsonPropertyName("tree")] TreeState Tree);

/// <summary>What clicking a node would do: PoB's path and PoB's stat-change lines.</summary>
public sealed record NodePreview(
    [property: JsonPropertyName("node")] int Node,
    [property: JsonPropertyName("allocated")] bool Allocated,
    [property: JsonPropertyName("canAllocate")] bool CanAllocate,
    [property: JsonPropertyName("granted")] bool Granted,
    [property: JsonPropertyName("path")] IReadOnlyList<int> Path,
    [property: JsonPropertyName("pathDistance")] int? PathDistance,
    [property: JsonPropertyName("masteryOptions")] IReadOnlyList<MasteryOption>? MasteryOptions,
    [property: JsonPropertyName("lines")] IReadOnlyList<PreviewLine> Lines);

public sealed record MasteryOption(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("text")] string Text);

/// <summary>A line of PoB's comparison text. Tone is header, positive, negative or note.</summary>
public sealed record PreviewLine(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("tone")] string Tone);

public sealed record AllocatedNode(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("stats")] IReadOnlyList<string>? Stats);

/// <summary>
/// PoB's pictures for a tree version: which picture each node shows in each state, group
/// backgrounds, ascendancy art and class art. Image files are relative to PoB's src folder;
/// sprite-sheet tiles also give their pixel rectangle. PoB draws a picture w pixels wide as
/// w * 1.33 * 2 tree units, centred on its position.
/// </summary>
public sealed record TreeArt(
    [property: JsonPropertyName("treeVersion")] string TreeVersion,
    [property: JsonPropertyName("images")] IReadOnlyDictionary<string, TreeArtImage> Images,
    [property: JsonPropertyName("nodes")] IReadOnlyDictionary<string, TreeNodeArt> Nodes,
    [property: JsonPropertyName("groups")] IReadOnlyList<TreeArtPlacement> Groups,
    [property: JsonPropertyName("classArt")] IReadOnlyDictionary<string, TreeArtPlacement> ClassArt);

public sealed record TreeArtImage(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("x")] double? X,
    [property: JsonPropertyName("y")] double? Y,
    [property: JsonPropertyName("w")] double? W,
    [property: JsonPropertyName("h")] double? H);

/// <summary>A node's icon and frame per state (unalloc, path, alloc), and the glow behind an allocated mastery.</summary>
public sealed record TreeNodeArt(
    [property: JsonPropertyName("icon")] TreeArtStates? Icon,
    [property: JsonPropertyName("frame")] TreeArtStates? Frame,
    [property: JsonPropertyName("effect")] string? Effect);

public sealed record TreeArtStates(
    [property: JsonPropertyName("unalloc")] string? Unalloc,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("alloc")] string? Alloc);

public sealed record TreeArtPlacement(
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("image")] string Image,
    [property: JsonPropertyName("half")] bool? Half,
    [property: JsonPropertyName("ascendancy")] string? Ascendancy);

/// <summary>PoB's node power: what each passive would add (or, allocated, what removing it would cost).</summary>
public sealed record TreePower(
    [property: JsonPropertyName("done")] bool Done,
    [property: JsonPropertyName("progress")] int Progress,
    [property: JsonPropertyName("stat")] string? Stat,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("max")] TreePowerMax? Max,
    [property: JsonPropertyName("nodes")] IReadOnlyList<NodePower>? Nodes);

public sealed record TreePowerMax(
    [property: JsonPropertyName("single")] double Single,
    [property: JsonPropertyName("offence")] double Offence,
    [property: JsonPropertyName("defence")] double Defence);

/// <summary>Single: the node alone. Path: with the nodes on the way. Offence/defence: PoB's combined scores.</summary>
public sealed record NodePower(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("allocated")] bool Allocated,
    [property: JsonPropertyName("single")] double? Single,
    [property: JsonPropertyName("path")] double? Path,
    [property: JsonPropertyName("offence")] double? Offence,
    [property: JsonPropertyName("defence")] double? Defence,
    [property: JsonPropertyName("distance")] int? Distance);
