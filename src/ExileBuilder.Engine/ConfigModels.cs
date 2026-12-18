using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>PoB's Configuration tab: the sections with options relevant to this build.</summary>
public sealed record ConfigState(
    [property: JsonPropertyName("sections")] IReadOnlyList<ConfigSection> Sections,
    [property: JsonPropertyName("canUndo")] bool CanUndo,
    [property: JsonPropertyName("canRedo")] bool CanRedo);

public sealed record ConfigSection(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("options")] IReadOnlyList<ConfigOption> Options);

/// <summary>
/// One option. Type is PoB's: check, count, integer, countAllowZero, float, list or text.
/// Value is the build's setting (absent when it's at the default); Shown follows PoB's
/// rules for whether the option is relevant to this build.
/// </summary>
public sealed record ConfigOption(
    [property: JsonPropertyName("var")] string Var,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("tooltip")] string? Tooltip,
    [property: JsonPropertyName("value")] JsonElement Value,
    [property: JsonPropertyName("default")] JsonElement Default,
    [property: JsonPropertyName("placeholder")] JsonElement Placeholder,
    [property: JsonPropertyName("changed")] bool? Changed,
    [property: JsonPropertyName("shown")] bool Shown,
    [property: JsonPropertyName("list")] IReadOnlyList<ConfigChoice>? List);

public sealed record ConfigChoice(
    [property: JsonPropertyName("value")] JsonElement Value,
    [property: JsonPropertyName("label")] string Label);

/// <summary>The build after a configuration change.</summary>
public sealed record ConfigChange(
    [property: JsonPropertyName("summary")] BuildSummary Summary,
    [property: JsonPropertyName("config")] ConfigState Config);
