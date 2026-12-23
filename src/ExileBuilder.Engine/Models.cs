using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

public sealed record EngineInfo(
    [property: JsonPropertyName("pobVersion")] string? PobVersion,
    [property: JsonPropertyName("pobBranch")] string? PobBranch,
    [property: JsonPropertyName("latestTreeVersion")] string? LatestTreeVersion,
    [property: JsonPropertyName("game")] string? GameName = null)
{
    /// <summary>The game this engine is for.</summary>
    public Game Game => GameInfo.FromEngineName(GameName);
}

public sealed record BuildSummary(
    [property: JsonPropertyName("className")] string? ClassName,
    [property: JsonPropertyName("ascendancy")] string? Ascendancy,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("treeVersion")] string? TreeVersion,
    [property: JsonPropertyName("mainSkill")] string? MainSkill,
    [property: JsonPropertyName("stats")] IReadOnlyList<StatRow> Stats);

/// <summary>One row of PoB's stat sidebar.</summary>
public sealed record StatRow(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("value")] JsonElement Value,
    [property: JsonPropertyName("fmt")] string? Format,
    [property: JsonPropertyName("display")] string? PobDisplay = null,
    [property: JsonPropertyName("actor")] string? Actor = null,
    [property: JsonPropertyName("hasBreakdown")] bool? HasBreakdown = null,
    [property: JsonPropertyName("group")] int Group = 0)
{
    /// <summary>True if PoB has a breakdown for this stat.</summary>
    public bool CanBreakDown => HasBreakdown == true;

    /// <summary>True for the minion section of the sidebar.</summary>
    public bool IsMinion => Actor == "minion";

    /// <summary>The value as a number; infinity for PoB's "immune" values.</summary>
    public double Number => Value.ValueKind switch
    {
        JsonValueKind.Number => Value.GetDouble(),
        JsonValueKind.String => Value.GetString() switch
        {
            "Infinity" => double.PositiveInfinity,
            "-Infinity" => double.NegativeInfinity,
            _ => double.NaN,
        },
        _ => double.NaN,
    };

    /// <summary>The value as PoB's sidebar shows it (PoB's own formatting when available).</summary>
    public string Display => PobDisplay ?? StatFormatter.Format(Number, Format);
}

/// <summary>Formats numbers using PoB's C-style stat formats such as "d", ".1f", ".2f%%" or "+d%%".</summary>
public static class StatFormatter
{
    public static string Format(double value, string? format)
    {
        if (double.IsPositiveInfinity(value)) return "Immune";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        if (double.IsNaN(value)) return "?";

        format ??= "d";
        var plus = format.StartsWith('+');
        var spec = plus ? format[1..] : format;
        var percent = spec.EndsWith("%%");
        if (percent) spec = spec[..^2];

        var decimals = 0;
        if (spec.EndsWith('f'))
        {
            var dot = spec.IndexOf('.');
            decimals = dot >= 0 && int.TryParse(spec[(dot + 1)..^1], out var d) ? d : 6;
        }
        else
        {
            value = Math.Round(value, MidpointRounding.AwayFromZero);
        }

        var text = value.ToString("N" + decimals, CultureInfo.InvariantCulture);
        if (plus && value >= 0) text = "+" + text;
        return percent ? text + "%" : text;
    }
}

/// <summary>How PoB arrives at a stat: the sections of PoB's breakdown popup.</summary>
public sealed record StatBreakdown(
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("sections")] IReadOnlyList<BreakdownSection> Sections);

/// <summary>A breakdown section: "text" (calculation lines) or "table" (modifiers and their sources).</summary>
public sealed record BreakdownSection(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("lines")] IReadOnlyList<string>? Lines,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("footer")] string? Footer,
    [property: JsonPropertyName("columns")] IReadOnlyList<BreakdownColumn>? Columns,
    [property: JsonPropertyName("rows")] IReadOnlyList<IReadOnlyList<string>>? Rows);

public sealed record BreakdownColumn(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("right")] bool? Right);
