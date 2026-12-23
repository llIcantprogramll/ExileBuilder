using System.Text.Json.Serialization;

namespace ExileBuilder.Engine;

/// <summary>The build's equipped items, slot by slot in PoB's order.</summary>
public sealed record BuildItems(
    [property: JsonPropertyName("slots")] IReadOnlyList<EquippedItem> Slots,
    [property: JsonPropertyName("useSecondWeaponSet")] bool? UseSecondWeaponSet,
    [property: JsonPropertyName("spare")] IReadOnlyList<SpareItem>? Spare = null);

/// <summary>An item saved in the build that no slot holds, and the gear slots it would fit.</summary>
public sealed record SpareItem(
    [property: JsonPropertyName("fits")] IReadOnlyList<string>? Fits,
    [property: JsonPropertyName("item")] ItemInfo Item);

public sealed record EquippedItem(
    [property: JsonPropertyName("slot")] string Slot,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("weaponSwap")] bool? WeaponSwap,
    [property: JsonPropertyName("jewelNodeId")] int? JewelNodeId,
    [property: JsonPropertyName("item")] ItemInfo Item);

public sealed record ItemInfo(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("base")] string? Base,
    [property: JsonPropertyName("rarity")] string? Rarity,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("quality")] int? Quality,
    [property: JsonPropertyName("levelRequirement")] int? LevelRequirement,
    [property: JsonPropertyName("corrupted")] bool? Corrupted,
    [property: JsonPropertyName("mirrored")] bool? Mirrored,
    [property: JsonPropertyName("influences")] IReadOnlyList<string>? Influences,
    [property: JsonPropertyName("sockets")] IReadOnlyList<ItemSocket>? Sockets,
    [property: JsonPropertyName("enchants")] IReadOnlyList<ModLine>? Enchants,
    [property: JsonPropertyName("scourge")] IReadOnlyList<ModLine>? Scourge,
    [property: JsonPropertyName("implicits")] IReadOnlyList<ModLine>? Implicits,
    [property: JsonPropertyName("explicits")] IReadOnlyList<ModLine>? Explicits,
    [property: JsonPropertyName("crucible")] IReadOnlyList<ModLine>? Crucible,
    [property: JsonPropertyName("raw")] string? Raw,
    [property: JsonPropertyName("itemLevel")] int? ItemLevel = null,
    [property: JsonPropertyName("affixes")] AffixCounts? Affixes = null,
    [property: JsonPropertyName("defence")] ItemDefence? Defence = null);

/// <summary>
/// An armour piece's or shield's defence type from its base ("Armour", "Evasion/Energy Shield"...;
/// Short is "AR", "EV/ES"...) and its defences with quality and mods.
/// </summary>
public sealed record ItemDefence(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("short")] string Short,
    [property: JsonPropertyName("armour")] double? Armour,
    [property: JsonPropertyName("evasion")] double? Evasion,
    [property: JsonPropertyName("energyShield")] double? EnergyShield,
    [property: JsonPropertyName("ward")] double? Ward,
    [property: JsonPropertyName("block")] double? Block)
{
    /// <summary>"2,370 Armour · 37% block chance".</summary>
    public string Values
    {
        get
        {
            var parts = new List<string>();
            if (Armour is > 0) parts.Add($"{Armour:N0} Armour");
            if (Evasion is > 0) parts.Add($"{Evasion:N0} Evasion");
            if (EnergyShield is > 0) parts.Add($"{EnergyShield:N0} Energy Shield");
            if (Ward is > 0) parts.Add($"{Ward:N0} Ward");
            if (Block is > 0) parts.Add($"{Block:0}% block chance");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// A rare or magic item's prefixes and suffixes and how many it can have. Unknown counts
/// lines whose affix count is unclear (for example two mods adding to the same stat).
/// </summary>
public sealed record AffixCounts(
    [property: JsonPropertyName("prefixes")] int Prefixes,
    [property: JsonPropertyName("suffixes")] int Suffixes,
    [property: JsonPropertyName("unknown")] int Unknown,
    [property: JsonPropertyName("prefixLimit")] int? PrefixLimit,
    [property: JsonPropertyName("suffixLimit")] int? SuffixLimit);

/// <summary>A socket: colour R/G/B/W/A (abyss) and its link group (same group = linked).</summary>
public sealed record ItemSocket(
    [property: JsonPropertyName("color")] string Color,
    [property: JsonPropertyName("group")] int Group);

/// <summary>
/// One mod line as PoB shows it. Kind is enchant, scourge, implicit, explicit,
/// crafted, fractured, mutated, crucible or custom.
/// </summary>
/// <remarks>
/// Affix is "Prefix" or "Suffix" when known, with the affix name and its tier among the
/// versions that can roll on the item's base (1 is best, out of Tiers). Range holds each
/// number's roll range ("100-114"), also for uniques. ExileBuilder works these out from PoB's
/// mod data; PoB itself doesn't show them.
/// </remarks>
public sealed record ModLine(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("unsupported")] bool? Unsupported,
    [property: JsonPropertyName("affix")] string? Affix = null,
    [property: JsonPropertyName("affixName")] string? AffixName = null,
    [property: JsonPropertyName("tier")] int? Tier = null,
    [property: JsonPropertyName("tiers")] int? Tiers = null,
    [property: JsonPropertyName("hybrid")] bool? Hybrid = null,
    [property: JsonPropertyName("range")] IReadOnlyList<string>? Range = null);

/// <summary>The build's socket groups and which one is the main skill.</summary>
public sealed record BuildSkills(
    [property: JsonPropertyName("mainGroup")] int MainGroup,
    [property: JsonPropertyName("groups")] IReadOnlyList<SkillGroup> Groups,
    [property: JsonPropertyName("canUndo")] bool CanUndo = false,
    [property: JsonPropertyName("canRedo")] bool CanRedo = false);

/// <summary>The build after a skill change: new stats and new socket groups.</summary>
public sealed record SkillChange(
    [property: JsonPropertyName("summary")] BuildSummary Summary,
    [property: JsonPropertyName("skills")] BuildSkills Skills);

/// <summary>A gem PoB knows, for searching when adding a gem.</summary>
public sealed record GemListEntry(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("support")] bool Support,
    [property: JsonPropertyName("color")] int? Color);

public sealed record SkillGroup(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("label")] string? Label,
    [property: JsonPropertyName("slot")] string? Slot,
    [property: JsonPropertyName("slotItem")] string? SlotItem,
    [property: JsonPropertyName("slotSockets")] string? SlotSockets,
    [property: JsonPropertyName("source")] string? Source,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("includeInFullDps")] bool IncludeInFullDps,
    [property: JsonPropertyName("isMain")] bool IsMain,
    [property: JsonPropertyName("activeSkills")] IReadOnlyList<string>? ActiveSkills,
    [property: JsonPropertyName("gems")] IReadOnlyList<GemInfo> Gems,
    [property: JsonPropertyName("mainActiveSkill")] int MainActiveSkill = 1,
    [property: JsonPropertyName("parts")] IReadOnlyList<string>? Parts = null,
    [property: JsonPropertyName("part")] int? Part = null,
    [property: JsonPropertyName("stages")] int? Stages = null);

/// <summary>A gem. Color is PoB's attribute colour: 1 strength (red), 2 dexterity (green), 3 intelligence (blue).</summary>
public sealed record GemInfo(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("level")] int? Level,
    [property: JsonPropertyName("quality")] int? Quality,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("support")] bool Support,
    [property: JsonPropertyName("color")] int? Color,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("maxLevel")] int? MaxLevel = null);

/// <summary>A pasted item and what equipping it would do in each slot it fits (best slot first).</summary>
public sealed record ItemPreview(
    [property: JsonPropertyName("item")] ItemInfo Item,
    [property: JsonPropertyName("slots")] IReadOnlyList<ItemSlotPreview> Slots);

public sealed record ItemSlotPreview(
    [property: JsonPropertyName("slot")] string Slot,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("replacing")] string? Replacing,
    [property: JsonPropertyName("replacingRarity")] string? ReplacingRarity,
    [property: JsonPropertyName("lines")] IReadOnlyList<PreviewLine> Lines);

/// <summary>The build after an item change: new stats and new equipped items.</summary>
public sealed record ItemChange(
    [property: JsonPropertyName("summary")] BuildSummary Summary,
    [property: JsonPropertyName("items")] BuildItems Items,
    [property: JsonPropertyName("canUndo")] bool CanUndo,
    [property: JsonPropertyName("canRedo")] bool CanRedo);
