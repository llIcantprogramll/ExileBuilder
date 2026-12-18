using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>What a rare can be crafted from: bases by item type, the influences and the stats affixes can be sorted by.</summary>
public sealed record CraftBases(
    [property: JsonPropertyName("types")] IReadOnlyList<CraftBaseType> Types,
    [property: JsonPropertyName("influences")] IReadOnlyList<CraftInfluence> Influences,
    [property: JsonPropertyName("sortStats")] IReadOnlyList<PowerStat> SortStats);

/// <summary>An item type as PoB lists them ("Helmet: Armour", "Ring"...) and its bases, best first.</summary>
public sealed record CraftBaseType(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("bases")] IReadOnlyList<CraftBase> Bases);

public sealed record CraftBase(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("implicit")] string? Implicit);

public sealed record CraftInfluence(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name);

/// <summary>A chosen affix: PoB's mod id and the roll within its range (0 lowest, 1 highest).</summary>
public sealed record CraftAffix(
    [property: JsonPropertyName("modId")] string ModId,
    [property: JsonPropertyName("range")] double Range);

/// <summary>Everything that makes a crafted rare. Prefixes and suffixes are by position; null leaves it open.</summary>
public sealed record CraftRecipe(
    [property: JsonPropertyName("base")] string Base,
    [property: JsonPropertyName("itemLevel")] int ItemLevel,
    [property: JsonPropertyName("quality")] int Quality,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("influences")] IReadOnlyList<string> Influences,
    [property: JsonPropertyName("prefixes")] IReadOnlyList<CraftAffix?> Prefixes,
    [property: JsonPropertyName("suffixes")] IReadOnlyList<CraftAffix?> Suffixes,
    [property: JsonPropertyName("clusterSkill")] string? ClusterSkill = null,
    [property: JsonPropertyName("clusterNodeCount")] int? ClusterNodeCount = null);

/// <summary>The crafted item and every affix series that can roll on it.</summary>
public sealed record CraftResult(
    [property: JsonPropertyName("prefixLimit")] int PrefixLimit,
    [property: JsonPropertyName("suffixLimit")] int SuffixLimit,
    [property: JsonPropertyName("mods")] IReadOnlyList<CraftModSeries> Mods,
    [property: JsonPropertyName("raw")] string Raw,
    [property: JsonPropertyName("item")] ItemInfo Item,
    [property: JsonPropertyName("cluster")] CraftCluster? Cluster = null);

/// <summary>A cluster jewel's added passives: the skill they grant and how many there are.</summary>
public sealed record CraftCluster(
    [property: JsonPropertyName("skills")] IReadOnlyList<CraftClusterSkill> Skills,
    [property: JsonPropertyName("skill")] string? Skill,
    [property: JsonPropertyName("minNodes")] int MinNodes,
    [property: JsonPropertyName("maxNodes")] int MaxNodes,
    [property: JsonPropertyName("nodeCount")] int? NodeCount,
    [property: JsonPropertyName("size")] string? Size);

public sealed record CraftClusterSkill(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("stats")] IReadOnlyList<string>? Stats);

/// <summary>
/// One line in PoB's affix dropdown: a mod and its tiers (best first, only those the item
/// level allows). Group: mods of one group can't be on an item together.
/// </summary>
public sealed record CraftModSeries(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("group")] string? Group,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("influence")] string? Influence,
    [property: JsonPropertyName("tiers")] IReadOnlyList<CraftTier> Tiers);

public sealed record CraftTier(
    [property: JsonPropertyName("modId")] string ModId,
    [property: JsonPropertyName("tier")] int Tier,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("lines")] IReadOnlyList<string> Lines);

/// <summary>What adding each mod would change on a stat, with the crafted item in its slot.</summary>
public sealed record CraftRanking(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("base")] double Base,
    [property: JsonPropertyName("changes")] IReadOnlyDictionary<string, double> Changes);
