using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>
/// A build's passive trees, item sets, skill sets and config sets (which one is active in
/// each), and PoB's loadouts, which switch matching sets together.
/// </summary>
public sealed record BuildSets(
    [property: JsonPropertyName("tree")] SetGroup Tree,
    [property: JsonPropertyName("item")] SetGroup Item,
    [property: JsonPropertyName("skill")] SetGroup Skill,
    [property: JsonPropertyName("config")] SetGroup Config,
    [property: JsonPropertyName("loadouts")] IReadOnlyList<Loadout> Loadouts)
{
    public SetGroup Of(SetKind kind) => kind switch
    {
        SetKind.Tree => Tree,
        SetKind.Item => Item,
        SetKind.Skill => Skill,
        _ => Config,
    };
}

public sealed record SetGroup(
    [property: JsonPropertyName("active")] int Active,
    [property: JsonPropertyName("list")] IReadOnlyList<SetEntry> List);

/// <summary>A set. TreeVersion is shown for trees on an older passive tree version.</summary>
public sealed record SetEntry(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("treeVersion")] string? TreeVersion = null);

public sealed record Loadout(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("active")] bool Active);

/// <summary>The build after switching or changing sets.</summary>
public sealed record SetChange(
    [property: JsonPropertyName("summary")] BuildSummary Summary,
    [property: JsonPropertyName("sets")] BuildSets Sets);

public enum SetKind { Tree, Item, Skill, Config }

public enum SetAction { New, Copy, Rename, Delete }

public sealed record BuildNotes([property: JsonPropertyName("text")] string Text);
