using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>
/// One edit to an item (bridge items.edit): anoint (Node, Slot), enchant (Line, Slot; no line removes),
/// corrupt (Mods: corruption implicits, or null to keep the implicits), addMod (Source: bench, essence,
/// prefix, suffix or custom; ModId or Line; Range 0 to 1), removeLine (Index), quality (Value), rename (Title).
/// </summary>
public sealed record ItemEdit(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("node"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Node = null,
    [property: JsonPropertyName("slot"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Slot = null,
    [property: JsonPropertyName("line"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Line = null,
    [property: JsonPropertyName("mods"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Mods = null,
    [property: JsonPropertyName("source"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source = null,
    [property: JsonPropertyName("modId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ModId = null,
    [property: JsonPropertyName("range"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Range = null,
    [property: JsonPropertyName("index"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Index = null,
    [property: JsonPropertyName("value"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Value = null,
    [property: JsonPropertyName("title"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null);

/// <summary>An edited item: its text, how it looks, and which edits it allows.</summary>
public sealed record ItemEditResult(
    [property: JsonPropertyName("raw")] string Raw,
    [property: JsonPropertyName("item")] ItemInfo Item,
    [property: JsonPropertyName("explicitLines")] IReadOnlyList<ItemExplicitLine> ExplicitLines,
    [property: JsonPropertyName("anointable")] bool Anointable,
    [property: JsonPropertyName("anointSlots")] int AnointSlots,
    [property: JsonPropertyName("enchantable")] bool Enchantable,
    [property: JsonPropertyName("canHaveTwoEnchants")] bool CanHaveTwoEnchants,
    [property: JsonPropertyName("corrupted")] bool Corrupted,
    [property: JsonPropertyName("rarity")] string? Rarity,
    [property: JsonPropertyName("hasQuality")] bool HasQuality,
    [property: JsonPropertyName("quality")] int? Quality);

public sealed record ItemExplicitLine(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("crafted")] bool? Crafted,
    [property: JsonPropertyName("custom")] bool? Custom);

/// <summary>The choices for one kind of edit (and, for enchants, the skills and sources to choose from).</summary>
public sealed record ItemEditOptions(
    [property: JsonPropertyName("options")] IReadOnlyList<ItemEditOption> Options,
    [property: JsonPropertyName("skills")] IReadOnlyList<EnchantSkill>? Skills,
    [property: JsonPropertyName("skill")] string? Skill,
    [property: JsonPropertyName("sources")] IReadOnlyList<EnchantSource>? Sources,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("maxImplicits")] int? MaxImplicits);

public sealed record ItemEditOption(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("lines")] IReadOnlyList<string>? Lines,
    [property: JsonPropertyName("recipe")] IReadOnlyList<string>? Recipe,
    [property: JsonPropertyName("allocated")] bool? Allocated,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("group")] string? Group,
    [property: JsonPropertyName("level")] int? Level);

public sealed record EnchantSkill(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("used")] bool? Used);

public sealed record EnchantSource(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("label")] string Label);

/// <summary>What each candidate edit would change on a stat (same order as the candidates).</summary>
public sealed record ItemEditRanking(
    [property: JsonPropertyName("stat")] string Stat,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("changes")] IReadOnlyList<double> Changes);
