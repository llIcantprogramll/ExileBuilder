using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>PoB's Timeless jewel finder: its choices, and (after a search) the seeds it found, best first.</summary>
public sealed record TimelessSearch(
    [property: JsonPropertyName("jewelTypes")] IReadOnlyList<TimelessChoice> JewelTypes,
    [property: JsonPropertyName("jewelType")] int JewelType,
    [property: JsonPropertyName("conquerors")] IReadOnlyList<TimelessChoice> Conquerors,
    [property: JsonPropertyName("conqueror")] int Conqueror,
    [property: JsonPropertyName("sockets")] IReadOnlyList<TimelessChoice> Sockets,
    [property: JsonPropertyName("socket")] int Socket,
    [property: JsonPropertyName("stats")] IReadOnlyList<TimelessStat> Stats,
    [property: JsonPropertyName("results")] IReadOnlyList<TimelessResult>? Results = null,
    [property: JsonPropertyName("count")] int? Count = null);

/// <summary>A choice in one of the finder's lists (Index is 1-based, as PoB's).</summary>
public sealed record TimelessChoice(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("id")] System.Text.Json.JsonElement? Id);

public sealed record TimelessStat(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("descriptions")] IReadOnlyList<string>? Descriptions);

/// <summary>A stat to search for: weight for its first line, weight2 for its second, min: the least total to accept.</summary>
public sealed record TimelessWanted(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("weight")] double Weight,
    [property: JsonPropertyName("weight2")] double Weight2 = 0,
    [property: JsonPropertyName("min")] double Min = 0);

public sealed record TimelessResult(
    [property: JsonPropertyName("seed")] int Seed,
    [property: JsonPropertyName("total")] double Total,
    [property: JsonPropertyName("socket")] string? Socket,
    [property: JsonPropertyName("socketId")] int? SocketId,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("matches")] IReadOnlyList<TimelessMatch> Matches,
    [property: JsonPropertyName("raw")] string Raw);

public sealed record TimelessMatch(
    [property: JsonPropertyName("stat")] string? Stat,
    [property: JsonPropertyName("nodes")] IReadOnlyList<string>? Nodes);
