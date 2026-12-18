using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>The item slots a trade search can be made for.</summary>
public sealed record TradeSlots(
    [property: JsonPropertyName("slots")] IReadOnlyList<TradeSlot> Slots);

public sealed record TradeSlot(
    [property: JsonPropertyName("slot")] string Slot,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("item")] string? Item,
    [property: JsonPropertyName("corrupted")] bool? Corrupted);

/// <summary>A stat the search weighs, and how much (PoB's default: Full DPS 1, Effective Hit Pool 0.5).</summary>
public sealed record TradeWeight(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("weight")] double Weight);

/// <summary>Options for PoB's trade search generator.</summary>
public sealed record TradeOptions(
    [property: JsonPropertyName("slot")] string Slot,
    [property: JsonPropertyName("league")] string League,
    [property: JsonPropertyName("stats")] IReadOnlyList<TradeWeight> Stats,
    [property: JsonPropertyName("tradeType")] string TradeType = "available",
    [property: JsonPropertyName("includeCorrupted")] bool IncludeCorrupted = true,
    [property: JsonPropertyName("maxPrice"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? MaxPrice = null,
    [property: JsonPropertyName("maxPriceType"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MaxPriceType = null);

/// <summary>The search PoB built: the trade site link (the query is in it) and the mods it weighs most.</summary>
public sealed record TradeQuery(
    [property: JsonPropertyName("query")] string Query,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("slot")] string Slot,
    [property: JsonPropertyName("weights")] IReadOnlyList<TradeModWeight> Weights);

public sealed record TradeModWeight(
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("weight")] double Weight);
