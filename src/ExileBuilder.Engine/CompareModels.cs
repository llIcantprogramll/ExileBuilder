using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>The other build in a comparison: class, level, main skill and its sidebar stats.</summary>
public sealed record CompareBuild(
    [property: JsonPropertyName("className")] string? ClassName,
    [property: JsonPropertyName("ascendancy")] string? Ascendancy,
    [property: JsonPropertyName("level")] int? Level,
    [property: JsonPropertyName("mainSkill")] string? MainSkill,
    [property: JsonPropertyName("stats")] IReadOnlyList<StatRow> Stats);

/// <summary>Passives the other build has and the open one doesn't (Missing), and the reverse (Extra).</summary>
public sealed record CompareTreeDiff(
    [property: JsonPropertyName("missing")] IReadOnlyList<int> Missing,
    [property: JsonPropertyName("extra")] IReadOnlyList<int> Extra,
    [property: JsonPropertyName("theirs")] IReadOnlyList<int> Theirs);

/// <summary>PoB's power report: each difference and what adopting it would change on a stat.</summary>
public sealed record CompareReport(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("results")] IReadOnlyList<CompareSuggestion> Results);

/// <summary>
/// One difference. Category is PoB's: Tree, Item, Skill gem, Support gem or Config. The other
/// fields say how to adopt it: NodeId (allocate, Points away), Slot and ItemText (equip; jewels
/// have no slot), GemId and Group (add a support), ConfigVar and ConfigValue (ConfigClear: reset).
/// </summary>
public sealed record CompareSuggestion(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("impact")] double Impact,
    [property: JsonPropertyName("impactText")] string? ImpactText,
    [property: JsonPropertyName("impactPercent")] double? ImpactPercent,
    [property: JsonPropertyName("points")] int? Points,
    [property: JsonPropertyName("perPoint")] string? PerPoint,
    [property: JsonPropertyName("nodeId")] int? NodeId,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("itemText")] string? ItemText,
    [property: JsonPropertyName("gemId")] string? GemId,
    [property: JsonPropertyName("group")] int? Group,
    [property: JsonPropertyName("configVar")] string? ConfigVar,
    [property: JsonPropertyName("configValue")] JsonElement ConfigValue,
    [property: JsonPropertyName("configClear")] bool? ConfigClear);
