using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// The authoring-only JSON shapes read by the content compiler.
/// </summary>
/// <remarks>
/// <para>
/// These types exist only in the compiler. They carry no behavior, no validation, and no identity of
/// their own: every field is nullable so a missing or malformed value becomes a diagnostic instead of
/// a deserialization exception. Mapping to the immutable content model is the only place a value is
/// interpreted.
/// </para>
/// <para>
/// Enum-like fields are strings rather than CLR enums so an unknown value produces a
/// <c>content.compile.unknown-enum</c> diagnostic with the offending text, and so JSON never depends
/// on a culture-specific name.
/// </para>
/// </remarks>
internal sealed class DefinitionDocumentDto
{
    public List<ClassDto>? Classes { get; set; }

    public List<ItemDto>? Items { get; set; }

    public List<NpcDto>? Npcs { get; set; }

    public List<ShopDto>? Shops { get; set; }

    public List<LootTableDto>? LootTables { get; set; }

    public List<TilesetDto>? Tilesets { get; set; }

    public List<DialogueDto>? Dialogues { get; set; }

    public List<QuestDto>? Quests { get; set; }

    public List<StatDto>? Stats { get; set; }

    public List<VitalDto>? Vitals { get; set; }

    public List<EquipmentSlotDto>? EquipmentSlots { get; set; }

    public List<ItemCategoryDto>? ItemCategories { get; set; }

    public List<DamageTypeDto>? DamageTypes { get; set; }

    public List<RarityDto>? Rarities { get; set; }

    public List<WeatherDto>? Weathers { get; set; }
    public List<VariableDto>? Variables { get; set; }
    public List<StatusDto>? Statuses { get; set; }

    public List<SpellDto>? Spells { get; set; }

    public List<EventDto>? Events { get; set; }

    public List<VisualEffectDto>? VisualEffects { get; set; }
}

internal sealed class EventDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public bool? OneAtATime { get; set; }

    public List<EventPageDto>? Pages { get; set; }
}

internal sealed class EventPageDto
{
    public List<System.Text.Json.JsonElement>? Conditions { get; set; }

    public string? Trigger { get; set; }

    public string? About { get; set; }

    public string? Help { get; set; }

    public List<string>? Values { get; set; }

    public int? CooldownSeconds { get; set; }

    public string? Picture { get; set; }

    public bool? Blocks { get; set; }

    public bool? HoldsPlayer { get; set; }

    public string? Layer { get; set; }

    public List<EventCommandDto>? Commands { get; set; }
}

internal sealed class EventCommandDto
{
    public string? Do { get; set; }

    public List<System.Text.Json.JsonElement>? Effects { get; set; }

    public string? Text { get; set; }

    public List<EventChoiceDto>? Choices { get; set; }

    public List<System.Text.Json.JsonElement>? Conditions { get; set; }

    public List<EventCommandDto>? Then { get; set; }

    public List<EventCommandDto>? Else { get; set; }

    public int? Ticks { get; set; }

    public List<EventCommandDto>? Commands { get; set; }

    public string? Sound { get; set; }

    public string? Event { get; set; }

    public string? Shop { get; set; }

    public string? Npc { get; set; }

    public string? Direction { get; set; }

    public int? Tiles { get; set; }

    public string? Visual { get; set; }

    public bool? AtEvent { get; set; }

    public int? Count { get; set; }

    public string? Look { get; set; }

    public string? Color { get; set; }

    public string? Quest { get; set; }
}

internal sealed class EventChoiceDto
{
    public string? Text { get; set; }

    public List<System.Text.Json.JsonElement>? Conditions { get; set; }

    public List<EventCommandDto>? Commands { get; set; }
}

internal sealed class SpellDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Key { get; set; }

    public string? Icon { get; set; }

    public string? School { get; set; }

    public string? Target { get; set; }

    public int? RangeTiles { get; set; }

    public int? RadiusTiles { get; set; }

    public int? MaxTargets { get; set; }

    public int? ManaCost { get; set; }

    public int? HealthCost { get; set; }

    public string? CostItem { get; set; }

    public int? CostItemCount { get; set; }

    public int? CastTicks { get; set; }

    public int? CooldownTicks { get; set; }

    public string? CooldownGroup { get; set; }

    public bool? MoveWhileCasting { get; set; }

    public bool? InterruptedByDamage { get; set; }

    public int? LearnAtLevel { get; set; }

    public List<string>? Classes { get; set; }

    public List<System.Text.Json.JsonElement>? Effects { get; set; }

    public List<System.Text.Json.JsonElement>? CasterEffects { get; set; }

    public List<System.Text.Json.JsonElement>? Conditions { get; set; }

    public int? ProjectileSpeed { get; set; }

    public int? ProjectilePierce { get; set; }

    public bool? ProjectileHoming { get; set; }

    public string? ProjectileSprite { get; set; }

    public string? CastSound { get; set; }

    public string? CastingVisual { get; set; }

    public string? CastVisual { get; set; }

    public string? ProjectileVisual { get; set; }

    public string? ImpactVisual { get; set; }
}

internal sealed class StatusDto
{
    public string? Visual { get; set; }

    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Key { get; set; }

    public string? Icon { get; set; }

    public string? Polarity { get; set; }

    public string? Category { get; set; }

    public string? Preset { get; set; }

    public ColorDto? Tint { get; set; }

    public int? DurationTicks { get; set; }

    public bool? CountsOffline { get; set; }

    public List<string>? EndTriggers { get; set; }

    public string? Stacking { get; set; }

    public int? MaxStacks { get; set; }

    public int? MaxDurationTicks { get; set; }

    public List<string>? Restrictions { get; set; }

    public int? MoveSpeedPercent { get; set; }

    public int? ShieldAmount { get; set; }

    public int? PeriodicIntervalTicks { get; set; }

    public int? PeriodicDamage { get; set; }

    public string? PeriodicDamageType { get; set; }

    public int? PeriodicHeal { get; set; }

    public int? LightRadiusTiles { get; set; }

    public string? ResistStatKey { get; set; }

    public int? ResistPerPointPerMille { get; set; }

    public bool? DiminishingReturns { get; set; }

    public List<ModifierDto>? Modifiers { get; set; }

    public List<StatModifierDto>? StatModifiers { get; set; }

    public List<JsonElement>? OnStartEffects { get; set; }

    public List<JsonElement>? OnEndEffects { get; set; }

    public List<JsonElement>? OnMaxStackEffects { get; set; }

    public List<JsonElement>? OnHitEffects { get; set; }

    public List<JsonElement>? WhenHitEffects { get; set; }
}

internal sealed class VariableDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Key { get; set; }

    public string? Folder { get; set; }

    public string? Kind { get; set; }

    public string? Scope { get; set; }

    public string? Lifetime { get; set; }

    public bool? DefaultSwitch { get; set; }

    public long? DefaultNumber { get; set; }

    public string? DefaultText { get; set; }

    public long? MinValue { get; set; }

    public long? MaxValue { get; set; }

    public bool? ClientVisible { get; set; }

    public bool? TrackLeaderboard { get; set; }
}

internal sealed class ClassDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Sprite { get; set; }

    public string? FemaleSprite { get; set; }

    public string? AllowedGenders { get; set; }

    public StatBlockDto? BaseStats { get; set; }

    public VitalsDto? BaseVitals { get; set; }

    public List<ItemStackDto>? StartingItems { get; set; }

    public string? StartMap { get; set; }

    public PositionDto? StartPosition { get; set; }

    public string? StartDirection { get; set; }

    public List<LookDto>? Looks { get; set; }

    public List<ResistanceDto>? Resistances { get; set; }

    public List<ModifierDto>? Modifiers { get; set; }

    public List<StatModifierDto>? StatModifiers { get; set; }

    public bool? Locked { get; set; }

    public string? ParentClass { get; set; }

    public int? RequiredLevel { get; set; }

    public bool? KeepLevelOnChange { get; set; }

    public bool? ResetStatsOnChange { get; set; }

    public int? StatPointsPerLevel { get; set; }

    public string? ExperienceFormula { get; set; }

    public List<long>? ExperienceTable { get; set; }

    public List<LevelRewardDto>? LevelRewards { get; set; }
}

internal sealed class LevelRewardDto
{
    public int? Level { get; set; }

    public int? StatPoints { get; set; }

    public List<JsonElement>? Effects { get; set; }
}

internal sealed class StatDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? ShortName { get; set; }

    public string? Icon { get; set; }

    public string? Description { get; set; }

    public int? Minimum { get; set; }

    public int? Maximum { get; set; }

    public int? StartingValue { get; set; }

    public bool? Spendable { get; set; }

    public string? Formula { get; set; }

    public int? SortOrder { get; set; }
}

internal sealed class VitalDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? ShortName { get; set; }

    public string? Icon { get; set; }

    public string? Description { get; set; }

    public ColorDto? Color { get; set; }

    public int? Maximum { get; set; }

    public int? StartingAmount { get; set; }

    public string? AtZero { get; set; }

    public string? ZeroEventKey { get; set; }

    public RegenDto? CombatRegen { get; set; }

    public RegenDto? RestingRegen { get; set; }

    public RegenDto? MovingRegen { get; set; }

    public int? DecayAmount { get; set; }

    public int? DecayIntervalTicks { get; set; }

    public int? SortOrder { get; set; }
}

internal sealed class RegenDto
{
    public int? Amount { get; set; }

    public int? PercentPerMille { get; set; }

    public int? IntervalTicks { get; set; }
}

internal sealed class EquipmentSlotDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? ShortName { get; set; }

    public string? Icon { get; set; }

    public string? Description { get; set; }

    public int? Position { get; set; }

    public List<string>? Categories { get; set; }

    public int? Copies { get; set; }

    public string? LookRole { get; set; }

    public int? RequiredLevel { get; set; }

    public string? RequiredStatKey { get; set; }

    public int? RequiredStatValue { get; set; }

    public int? SortOrder { get; set; }
}

internal sealed class ItemCategoryDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? Icon { get; set; }

    public string? Description { get; set; }

    public string? Parent { get; set; }

    public int? SortOrder { get; set; }

    public bool? ShowAsFilter { get; set; }
}

internal sealed class DamageTypeDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? Icon { get; set; }

    public string? Description { get; set; }

    public string? Category { get; set; }

    public ColorDto? Color { get; set; }

    public string? HitSound { get; set; }

    public string? HitEffect { get; set; }
}

internal sealed class RarityDto
{
    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public ColorDto? Color { get; set; }

    public int? SortOrder { get; set; }

    public string? DropSound { get; set; }

    public int? GroundLight { get; set; }
}

internal sealed class WeatherDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Picture { get; set; }

    public ColorDto? Color { get; set; }

    public int? Particles { get; set; }

    public int? Width { get; set; }

    public int? Length { get; set; }

    public int? FallSpeed { get; set; }

    public int? Wind { get; set; }

    public int? Sway { get; set; }

    public bool? Splashes { get; set; }

    public int? Darkness { get; set; }

    public string? FogPicture { get; set; }

    public int? FogOpacity { get; set; }

    public int? LightningPerMinute { get; set; }

    public string? Sound { get; set; }

    public string? Thunder { get; set; }
}

internal sealed class ColorDto
{
    public int? R { get; set; }

    public int? G { get; set; }

    public int? B { get; set; }

    public int? A { get; set; }
}

internal sealed class ResistanceDto
{
    public string? Type { get; set; }

    public int? PerMille { get; set; }
}

internal sealed class StatModifierDto
{
    public string? Stat { get; set; }

    public int? Amount { get; set; }

    public bool? Percent { get; set; }

    public bool? PerLevel { get; set; }
}

internal sealed class LookDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public List<LookLayerDto>? Layers { get; set; }
}

internal sealed class LookLayerDto
{
    public string? Role { get; set; }

    public string? Sheet { get; set; }

    public LookTintDto? Tint { get; set; }

    public int? Order { get; set; }

    public List<int>? DirectionOrder { get; set; }

    public string? HeldAt { get; set; }
}

internal sealed class LookTintDto
{
    public int? R { get; set; }

    public int? G { get; set; }

    public int? B { get; set; }

    public int? A { get; set; }
}

internal sealed class ItemAppearanceDto
{
    public List<LookLayerDto>? AddLayers { get; set; }

    public List<string>? HideRoles { get; set; }
}

internal sealed class WeaponDto
{
    public string? Shape { get; set; }

    public int? RangeTiles { get; set; }

    public int? AttackTicks { get; set; }

    public int? MaxTargets { get; set; }

    public int? DamagePercent { get; set; }

    public int? ProjectileSpeed { get; set; }

    public string? ProjectileSprite { get; set; }

    public string? SwingSound { get; set; }

    public string? SwingVisual { get; set; }

    public string? ProjectileVisual { get; set; }

    public string? ImpactVisual { get; set; }
}

internal sealed class ItemDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Icon { get; set; }

    public string? Kind { get; set; }

    public bool? Stackable { get; set; }

    public int? MaxStack { get; set; }

    public string? EquipSlot { get; set; }

    public string? EquipSlotId { get; set; }

    public string? Category { get; set; }

    public string? Rarity { get; set; }

    public string? DamageType { get; set; }

    public List<StatModifierDto>? StatModifiers { get; set; }

    public List<ResistanceDto>? Resistances { get; set; }

    public string? RequiredClass { get; set; }

    public int? Price { get; set; }

    public long? PotionExperience { get; set; }

    public List<ModifierDto>? Modifiers { get; set; }

    /// <summary>The legacy potion-effect list, accepted only so the compiler can reject it clearly.</summary>
    public JsonElement? PotionEffects { get; set; }

    public List<JsonElement>? Effects { get; set; }

    public List<JsonElement>? UseConditions { get; set; }

    public ItemAppearanceDto? Appearance { get; set; }

    public WeaponDto? Weapon { get; set; }
}

internal sealed class NpcDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Sprite { get; set; }

    public string? Behavior { get; set; }

    public StatBlockDto? Stats { get; set; }

    public VitalsDto? Vitals { get; set; }

    public int? AggroRangeTiles { get; set; }

    public int? MovementSpeed { get; set; }

    public long? ExperienceReward { get; set; }

    public List<LootEntryDto>? Drops { get; set; }

    public List<ResistanceDto>? Resistances { get; set; }

    public string? Dialogue { get; set; }

    public string? Shop { get; set; }

    public string? Conversation { get; set; }

    public int? RespawnSeconds { get; set; }

    public int? Level { get; set; }
    public List<string>? Spells { get; set; }

    public List<string>? LootTables { get; set; }

    public string? Appears { get; set; }

    public string? Title { get; set; }

    public ColorDto? Tint { get; set; }

    public bool? Unattackable { get; set; }

    public bool? Boss { get; set; }

    public bool? LootEveryKill { get; set; }

    public string? Faction { get; set; }

    public List<string>? Enemies { get; set; }

    public WeaponDto? Weapon { get; set; }

    public string? RareVersion { get; set; }

    public int? RareChancePerMille { get; set; }

    public int? LeashTiles { get; set; }

    public List<BehaviorRuleDto>? Rules { get; set; }
}

internal sealed class BehaviorRuleDto
{
    public string? When { get; set; }

    public int? Value { get; set; }

    public string? Do { get; set; }

    public int? Amount { get; set; }

    public string? Spell { get; set; }

    public string? Npc { get; set; }

    public string? Text { get; set; }

    public int? CooldownSeconds { get; set; }
}

internal sealed class DialogueDto
{
    public string? Id { get; set; }

    public List<DialogueNodeDto>? Nodes { get; set; }
}

internal sealed class DialogueNodeDto
{
    public string? Key { get; set; }

    public string? Text { get; set; }

    public DialogueConditionDto? When { get; set; }

    public List<JsonElement>? Conditions { get; set; }

    public List<DialogueChoiceDto>? Choices { get; set; }
}

internal sealed class DialogueChoiceDto
{
    public string? Text { get; set; }

    public DialogueConditionDto? When { get; set; }

    public List<JsonElement>? Conditions { get; set; }

    public List<JsonElement>? Effects { get; set; }

    public string? Next { get; set; }

    public bool? OpensShop { get; set; }

    public string? StartsQuest { get; set; }

    public string? FinishesQuest { get; set; }

    public string? LockedText { get; set; }
}

internal sealed class DialogueConditionDto
{
    public string? Quest { get; set; }

    public string? Is { get; set; }

    public int? MinLevel { get; set; }
}

internal sealed class QuestDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public int? MinLevel { get; set; }

    public string? Requires { get; set; }

    public string? Repeat { get; set; }

    public List<QuestObjectiveDto>? Objectives { get; set; }

    public int? Experience { get; set; }

    public List<ItemStackDto>? Rewards { get; set; }

    public List<JsonElement>? StartConditions { get; set; }

    public List<JsonElement>? CompleteConditions { get; set; }
}

internal sealed class QuestObjectiveDto
{
    public string? Kill { get; set; }

    public string? Item { get; set; }

    public int? Count { get; set; }

    public string? Talk { get; set; }

    public string? Reach { get; set; }

    public string? Variable { get; set; }

    public string? Label { get; set; }
}

internal sealed class ShopDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public List<ShopItemDto>? Items { get; set; }

    public int? OpenHour { get; set; }

    public int? CloseHour { get; set; }

    public List<JsonElement>? EntryConditions { get; set; }

    public List<JsonElement>? BuyConditions { get; set; }
}

internal sealed class TilesetDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public string? Texture { get; set; }

    public int? TileWidth { get; set; }

    public int? TileHeight { get; set; }

    public List<TilesetTileDto>? Tiles { get; set; }

    public List<AutotileDto>? Autotiles { get; set; }
}

internal sealed class AutotileDto
{
    public string? Name { get; set; }

    public string? Layout { get; set; }

    public List<int>? Tiles { get; set; }
}

internal sealed class TilesetTileDto
{
    public int? Index { get; set; }

    public int? SourceX { get; set; }

    public int? SourceY { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    public bool? Blocked { get; set; }

    public List<string>? Flags { get; set; }
}

internal sealed class StatBlockDto
{
    public int? Strength { get; set; }

    public int? Endurance { get; set; }

    public int? Intelligence { get; set; }

    public int? Agility { get; set; }

    public int? Will { get; set; }
}

internal sealed class VitalsDto
{
    public int? Hp { get; set; }

    public int? Mp { get; set; }

    public int? MaxHp { get; set; }

    public int? MaxMp { get; set; }
}

internal sealed class PositionDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public int? WorldX { get; set; }

    public int? WorldY { get; set; }
}

internal sealed class RectDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }
}

internal sealed class ItemStackDto
{
    public string? Item { get; set; }

    public int? Amount { get; set; }
}

internal sealed class ModifierDto
{
    public string? Kind { get; set; }

    public int? Amount { get; set; }

    public bool? Percent { get; set; }

    public bool? PerLevel { get; set; }
}

internal sealed class LootEntryDto
{
    public string? Item { get; set; }

    public int? ChancePerMille { get; set; }

    public int? MinAmount { get; set; }

    public int? MaxAmount { get; set; }
}

internal sealed class LootTableDto
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public int? Rolls { get; set; }

    public bool? NoRepeats { get; set; }

    public List<LootTableEntryDto>? Entries { get; set; }
}

internal sealed class LootTableEntryDto
{
    public string? Item { get; set; }

    public string? Table { get; set; }

    public int? Weight { get; set; }

    public int? ChancePerMille { get; set; }

    public int? MinAmount { get; set; }

    public int? MaxAmount { get; set; }

    public List<JsonElement>? Conditions { get; set; }
}

internal sealed class VisualEffectDto
{
    public string? Moment { get; set; }

    public int? HitStopMs { get; set; }

    public int? PushPixels { get; set; }

    public int? VictimFlashMs { get; set; }

    public string? Priority { get; set; }

    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public List<VisualEffectParticlesDto>? Particles { get; set; }

    public List<VisualEffectPictureDto>? Pictures { get; set; }

    public int? LightRadius { get; set; }

    public ColorDto? LightColor { get; set; }

    public int? LightStartMs { get; set; }

    public int? LightMs { get; set; }

    public bool? LightFlickers { get; set; }

    public int? ShakePixels { get; set; }

    public int? ShakeMs { get; set; }

    public int? FlashOpacity { get; set; }

    public ColorDto? FlashColor { get; set; }

    public int? FlashMs { get; set; }

    public string? Sound { get; set; }

    public int? SoundDelayMs { get; set; }
}

internal sealed class VisualEffectPictureDto
{
    public bool? Turns { get; set; }

    public string? Picture { get; set; }

    public int? Columns { get; set; }

    public int? Rows { get; set; }

    public int? FrameMs { get; set; }

    public int? StartMs { get; set; }

    public int? DurationMs { get; set; }

    public string? Anchor { get; set; }

    public int? OffsetX { get; set; }

    public int? OffsetY { get; set; }

    public int? ScalePercent { get; set; }

    public ColorDto? Tint { get; set; }

    public bool? Additive { get; set; }

    public string? Depth { get; set; }

    public bool? GlowsInDark { get; set; }

    public bool? Follows { get; set; }
}

internal sealed class VisualEffectParticlesDto
{
    public bool? Turns { get; set; }

    public string? Picture { get; set; }

    public string? Anchor { get; set; }

    public int? OffsetX { get; set; }

    public int? OffsetY { get; set; }

    public int? StartMs { get; set; }

    public int? EmitMs { get; set; }

    public int? Count { get; set; }

    public int? LifeMs { get; set; }

    public int? AreaRadius { get; set; }

    public int? Direction { get; set; }

    public int? Spread { get; set; }

    public int? Speed { get; set; }

    public int? Gravity { get; set; }

    public int? SizeStart { get; set; }

    public int? SizeEnd { get; set; }

    public ColorDto? ColorStart { get; set; }

    public ColorDto? ColorEnd { get; set; }

    public bool? Additive { get; set; }

    public string? Depth { get; set; }

    public bool? GlowsInDark { get; set; }

    public bool? Follows { get; set; }
}

internal sealed class ShopItemDto
{
    public string? Item { get; set; }

    public int? BuyPrice { get; set; }

    public int? SellPrice { get; set; }
}

internal sealed class MapCopiesDto
{
    public string? Kind { get; set; }

    public int? ResetSeconds { get; set; }
}

internal sealed class MapMinimapDto
{
    public bool? Enabled { get; set; }

    public string? Picture { get; set; }

    public bool? Fog { get; set; }
}

internal sealed class MapDocumentDto
{
    public string? Id { get; set; }

    public string? Zone { get; set; }

    public string? Name { get; set; }

    public RectDto? Bounds { get; set; }

    public string? FightRule { get; set; }

    public MapCopiesDto? Copies { get; set; }

    public MapDeathDto? Death { get; set; }

    public MapMinimapDto? Minimap { get; set; }

    public EnvironmentDto? Environment { get; set; }

    public List<string>? AssetPalette { get; set; }

    public List<SpawnDto>? Spawns { get; set; }

    public List<NpcPlacementDto>? Npcs { get; set; }

    public List<EventPlacementDto>? Events { get; set; }

    public List<WarpDto>? Warps { get; set; }

    public List<AreaDto>? Areas { get; set; }

    public int? Revision { get; set; }

    public List<ChunkDto>? Chunks { get; set; }
}

internal sealed class EnvironmentDto
{
    public string? Music { get; set; }

    public int? Darkness { get; set; }

    public string? Weather { get; set; }

    public string? FogTexture { get; set; }

    public int? WeatherChance { get; set; }

    public int? FogOpacity { get; set; }

    public bool? Indoors { get; set; }

    public string? AmbientSound { get; set; }

    public string? StepSound { get; set; }
}

internal sealed class SpawnDto
{
    public int? Id { get; set; }

    public PositionDto? Position { get; set; }

    public string? Facing { get; set; }

    public string? Kind { get; set; }
}

internal sealed class NpcPlacementDto
{
    public string? Npc { get; set; }

    public PositionDto? Position { get; set; }

    public int? RespawnSeconds { get; set; }

    public PositionDto? NightPosition { get; set; }

    public int? Radius { get; set; }

    public int? Count { get; set; }

    public int? NightCount { get; set; }

    public int? Weight { get; set; }

    public List<SpawnChoiceDto>? Others { get; set; }
}

internal sealed class SpawnChoiceDto
{
    public string? Npc { get; set; }

    public int? Weight { get; set; }
}

internal sealed class EventPlacementDto
{
    public string? Key { get; set; }

    public string? Event { get; set; }

    public PositionDto? Position { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }
}

internal sealed class AreaDto
{
    public int? Id { get; set; }

    public string? Kind { get; set; }

    public RectDto? Rect { get; set; }

    public string? Name { get; set; }

    public string? Trigger { get; set; }

    public WarpTargetDto? Warp { get; set; }

    public List<JsonElement>? Conditions { get; set; }
}

internal sealed class WarpDto
{
    public PositionDto? From { get; set; }

    public WarpTargetDto? Target { get; set; }

    public List<JsonElement>? Conditions { get; set; }
}

internal sealed class WarpTargetDto
{
    public string? Map { get; set; }

    public PositionDto? Position { get; set; }

    public string? Facing { get; set; }
}

internal sealed class ChunkDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public LayerDto? Ground { get; set; }

    public LayerDto? Fringe { get; set; }

    public CollisionDto? Collision { get; set; }

    public List<AttributeDto>? Attributes { get; set; }
}

internal sealed class LayerDto
{
    public List<ushort>? AssetIndex { get; set; }

    public List<ushort>? SourceX { get; set; }

    public List<ushort>? SourceY { get; set; }

    public List<string>? Flags { get; set; }
}

internal sealed class CollisionDto
{
    public List<PositionDto>? Blocked { get; set; }
}

internal sealed class AttributeDto
{
    public int? X { get; set; }

    public int? Y { get; set; }

    public bool? Blocked { get; set; }

    public int? Light { get; set; }

    public ColorDto? LightColor { get; set; }

    public bool? LightFlickers { get; set; }

    public string? Trigger { get; set; }

    public WarpTargetDto? Warp { get; set; }

    public SpawnDto? Spawn { get; set; }
}

internal sealed class RulesDocumentDto
{
    public string? FallbackLocale { get; set; }

    public int? TileSize { get; set; }

    public MovementRulesDto? Movement { get; set; }

    public CombatRulesDto? Combat { get; set; }

    public VitalsRulesDto? Vitals { get; set; }

    public ProgressionRulesDto? Progression { get; set; }

    public LootRulesDto? Loot { get; set; }

    public ShopRulesDto? Shops { get; set; }

    public FairPlayRulesDto? FairPlay { get; set; }

    public ClockDto? Clock { get; set; }

    public DeathRulesDto? Death { get; set; }

    public MapRulesDto? Map { get; set; }
}

internal sealed class MapRulesDto
{
    public bool? ShowEnemies { get; set; }
}

internal sealed class FairPlayRulesDto
{
    public bool? PlayersCanFight { get; set; }

    public bool? PartyCanHurt { get; set; }

    public int? ProtectedBelowLevel { get; set; }

    public int? ProtectionSeconds { get; set; }

    public int? CombatSeconds { get; set; }

    public int? LootOwnerSeconds { get; set; }

    public int? DropOwnerSeconds { get; set; }

    public int? GroundSeconds { get; set; }

    public int? MaxGroundItems { get; set; }

    public int? PlayerCombatSeconds { get; set; }

    public bool? LingerInCombat { get; set; }

    public bool? TradeInCombat { get; set; }

    public bool? EquipInCombat { get; set; }

    public bool? UseItemsInCombat { get; set; }

    public bool? TeleportInCombat { get; set; }

    public bool? RegenInCombat { get; set; }

    public int? MaxLevelDifference { get; set; }

    public int? PlayerDamagePercent { get; set; }

    public bool? ProtectWhileBusy { get; set; }
}

internal sealed class DeathRulesDto
{
    public int? ExperiencePercent { get; set; }

    public int? RespawnSeconds { get; set; }

    public int? ProtectedBelowLevel { get; set; }
}

internal sealed class MapDeathDto
{
    public int? ExperiencePercent { get; set; }

    public WarpTargetDto? Respawn { get; set; }
}

internal sealed class ClockDto
{
    public int? DayMinutes { get; set; }

    public int? StartHour { get; set; }

    public int? DawnHour { get; set; }

    public int? DuskHour { get; set; }

    public int? NightDarkness { get; set; }
}

internal sealed class MovementRulesDto
{
    public int? WalkUnitsPerTick { get; set; }

    public int? RunUnitsPerTick { get; set; }

    public int? DiagonalCostNumerator { get; set; }

    public int? DiagonalCostDenominator { get; set; }
}

internal sealed class CombatRulesDto
{
    public int? BaseDamage { get; set; }

    public int? DefenseScale { get; set; }

    public int? CriticalChancePerMille { get; set; }

    public int? CriticalMultiplierPerMille { get; set; }

    public int? AttackCooldownTicks { get; set; }

    public int? AttackRangeTiles { get; set; }

    public string? DamageFormula { get; set; }

    public bool? EnableAccuracy { get; set; }

    public int? BaseHitChancePerMille { get; set; }

    public bool? EnableDodge { get; set; }

    public int? DodgePerAgilityPerMille { get; set; }

    public bool? EnableBlock { get; set; }

    public int? BlockChancePerMille { get; set; }

    public int? BlockReductionPerMille { get; set; }

    public int? RandomSpreadPerMille { get; set; }

    public int? BackAttackBonusPerMille { get; set; }

    public int? LevelDifferenceScalePerMille { get; set; }

    public int? MinimumDamage { get; set; }

    public int? ArmorPenetrationPerMille { get; set; }
}

internal sealed class VitalsRulesDto
{
    public int? RegenIntervalTicks { get; set; }

    public int? HpPerRegen { get; set; }

    public int? MpPerRegen { get; set; }
}

internal sealed class ProgressionRulesDto
{
    public int? BaseExperience { get; set; }

    public int? ExperienceGrowthPerMille { get; set; }

    public int? MaxLevel { get; set; }

    public int? StatPointsPerLevel { get; set; }

    public int? PartySharePercent { get; set; }

    public int? LevelDifferenceScalePercent { get; set; }

    public int? ExperienceBonusPerMille { get; set; }

    public int? PartyBonusPerMemberPerMille { get; set; }
}

internal sealed class LootRulesDto
{
    public int? GlobalChanceMultiplierPerMille { get; set; }
}

internal sealed class ShopRulesDto
{
    public int? BuyMultiplierPerMille { get; set; }

    public int? SellMultiplierPerMille { get; set; }
}

internal sealed class LocalizationDocumentDto
{
    public string? Locale { get; set; }

    public Dictionary<string, string>? Entries { get; set; }
}

internal sealed class AssetManifestDocumentDto
{
    public List<AssetDto>? Assets { get; set; }
}

internal sealed class AssetDto
{
    public string? Id { get; set; }

    public string? Kind { get; set; }

    public string? Path { get; set; }

    public int? PivotX { get; set; }

    public int? PivotY { get; set; }

    public List<FrameDto>? Frames { get; set; }

    public SpriteSheetDto? Sheet { get; set; }

    public FontDto? Font { get; set; }

    public AudioDto? Audio { get; set; }
}

internal sealed class SpriteSheetDto
{
    public int? Directions { get; set; }

    public List<SpriteSheetAnimationDto>? Animations { get; set; }

    public List<SheetAnchorDto>? Anchors { get; set; }
}

internal sealed class SheetAnchorDto
{
    public int PictureX { get; set; }

    public int PictureY { get; set; }

    public bool Mirrored { get; set; }

    public string? Point { get; set; }

    public int X { get; set; }

    public int Y { get; set; }
}

internal sealed class SpriteSheetAnimationDto
{
    public string? Name { get; set; }

    public List<int>? Frames { get; set; }

    public bool? Loop { get; set; }

    public int? FrameTicks { get; set; }

    public string? Next { get; set; }

    public List<AnimationMarkDto>? Marks { get; set; }
}

internal sealed class AnimationMarkDto
{
    public int? Step { get; set; }

    public string? Kind { get; set; }

    public string? Id { get; set; }
}

internal sealed class FrameDto
{
    public bool? Mirrored { get; set; }

    public int? X { get; set; }

    public int? Y { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    public int? DurationTicks { get; set; }
}

internal sealed class FontDto
{
    public List<int>? Sizes { get; set; }

    public List<string>? Ranges { get; set; }

    public List<string>? Codepoints { get; set; }
}

internal sealed class AudioDto
{
    public int? SampleRate { get; set; }

    public int? Channels { get; set; }

    public long? DurationMs { get; set; }

    public long? LoopStart { get; set; }

    public long? LoopEnd { get; set; }
}

/// <summary>
/// Source-generated JSON metadata for every authoring document.
/// </summary>
/// <remarks>
/// Generation is metadata-based and uses camelCase names, no comments, no trailing commas, and
/// case-sensitive property matching. Deserialization never depends on the current culture.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = false,
    PropertyNameCaseInsensitive = false,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(DefinitionDocumentDto))]
[JsonSerializable(typeof(MapDocumentDto))]
[JsonSerializable(typeof(RulesDocumentDto))]
[JsonSerializable(typeof(LocalizationDocumentDto))]
[JsonSerializable(typeof(AssetManifestDocumentDto))]
internal sealed partial class AuthoringJsonContext : JsonSerializerContext;
