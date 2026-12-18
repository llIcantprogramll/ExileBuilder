using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>PoB's unique item database and the stats its "sort by" can rank items on.</summary>
public sealed record UniqueDatabase(
    [property: JsonPropertyName("items")] IReadOnlyList<UniqueItem> Items,
    [property: JsonPropertyName("sortStats")] IReadOnlyList<PowerStat> SortStats);

/// <summary>
/// A unique. Slot is its main slot as PoB names it ("Ring 1", "Weapon 1", "Flask 1"...).
/// Raw is PoB's item text, used to preview and equip it. Variants counts its versions, if
/// it has several (PoB uses the newest).
/// </summary>
public sealed record UniqueItem(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("base")] string? Base,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("level")] int? Level,
    [property: JsonPropertyName("league")] string? League,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("obtainable")] bool Obtainable,
    [property: JsonPropertyName("variants")] int? Variants,
    [property: JsonPropertyName("implicits")] IReadOnlyList<string> Implicits,
    [property: JsonPropertyName("explicits")] IReadOnlyList<string> Explicits,
    [property: JsonPropertyName("raw")] string Raw);

public sealed record PowerStat(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("label")] string Label);

/// <summary>Uniques ranked on a stat: each one's best value over the slots it fits, and the change from now.</summary>
public sealed record UniqueRanking(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("base")] double Base,
    [property: JsonPropertyName("results")] IReadOnlyList<UniqueRank> Results);

public sealed record UniqueRank(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("value")] double Value,
    [property: JsonPropertyName("change")] double Change);
