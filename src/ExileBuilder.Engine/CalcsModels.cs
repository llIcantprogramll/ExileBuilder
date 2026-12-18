using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>PoB's Calcs tab: its sections for the chosen skill and calculation mode.</summary>
public sealed record CalcsPage(
    [property: JsonPropertyName("sections")] IReadOnlyList<CalcsSection> Sections,
    [property: JsonPropertyName("groups")] IReadOnlyList<CalcsGroup> Groups,
    [property: JsonPropertyName("group")] int? Group,
    [property: JsonPropertyName("modes")] IReadOnlyList<CalcsMode> Modes,
    [property: JsonPropertyName("mode")] string? Mode,
    [property: JsonPropertyName("hasMinion")] bool HasMinion,
    [property: JsonPropertyName("skill")] string? Skill);

public sealed record CalcsGroup(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("enabled")] bool Enabled);

public sealed record CalcsMode(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label);

/// <summary>A section (Section is its index in PoB's list) and its sub-sections.</summary>
public sealed record CalcsSection(
    [property: JsonPropertyName("section")] int Section,
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("group")] int? Group,
    [property: JsonPropertyName("colour")] string? Colour,
    [property: JsonPropertyName("width")] int? Width,
    [property: JsonPropertyName("subs")] IReadOnlyList<CalcsSub> Subs);

public sealed record CalcsSub(
    [property: JsonPropertyName("sub")] int Sub,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("extra")] string? Extra,
    [property: JsonPropertyName("collapsed")] bool? Collapsed,
    [property: JsonPropertyName("rows")] IReadOnlyList<CalcsRow> Rows);

public sealed record CalcsRow(
    [property: JsonPropertyName("row")] int Row,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("cells")] IReadOnlyList<CalcsCell> Cells);

/// <summary>A value; Breakdown: PoB can show how it's calculated (Col is its column index).</summary>
public sealed record CalcsCell(
    [property: JsonPropertyName("col")] int Col,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("breakdown")] bool? Breakdown);
