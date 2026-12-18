using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>The build's character: level, class and ascendancies, with every choice the tree offers.</summary>
public sealed record CharacterInfo(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("levelAuto")] bool LevelAuto,
    [property: JsonPropertyName("classId")] int ClassId,
    [property: JsonPropertyName("ascendClassId")] int AscendClassId,
    [property: JsonPropertyName("secondaryAscendClassId")] int SecondaryAscendClassId,
    [property: JsonPropertyName("classes")] IReadOnlyList<CharacterClass> Classes,
    [property: JsonPropertyName("secondaryAscendancies")] IReadOnlyList<CharacterChoice>? SecondaryAscendancies);

public sealed record CharacterClass(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("ascendancies")] IReadOnlyList<CharacterChoice> Ascendancies);

public sealed record CharacterChoice(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>How to change class when the tree doesn't connect to the new class's start.</summary>
public enum ClassChangeMode
{
    /// <summary>Change only if the tree survives; otherwise report NeedsChoice.</summary>
    IfConnected,
    /// <summary>Change anyway; nodes that don't connect to the new start are removed.</summary>
    Reset,
    /// <summary>First allocate the shortest path from the tree to the new class's start.</summary>
    Connect,
}

/// <summary>
/// The build after a class, ascendancy or level change. When NeedsChoice is true nothing
/// changed: the tree doesn't connect to ClassName's start, so ask whether to reset or connect.
/// </summary>
public sealed record CharacterChange(
    [property: JsonPropertyName("summary")] BuildSummary? Summary,
    [property: JsonPropertyName("tree")] TreeState? Tree,
    [property: JsonPropertyName("character")] CharacterInfo? Character,
    [property: JsonPropertyName("needsChoice")] bool NeedsChoice,
    [property: JsonPropertyName("className")] string? ClassName);
