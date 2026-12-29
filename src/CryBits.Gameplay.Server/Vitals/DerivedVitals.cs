using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Stats;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;

namespace CryBits.Gameplay.Server.Vitals;

/// <summary>
/// Derives the maximum vital pool of a character from its class, allocated attributes, and equipment.
/// </summary>
/// <remarks>
/// <para>
/// The v1 formula is the class base pool plus one hit point per point of endurance and one mana point
/// per point of intelligence, counting the class's starting attributes, the points the player allocated,
/// and the flat attribute modifiers of the currently equipped items. Level is not a separate additive
/// term: it is represented by the stat points it grants, which the player allocates and this helper
/// counts. Adding a second per-level term would double-count the same progression and would disagree with
/// the recompute <c>LevelingSystem</c> performs on level-up.
/// </para>
/// <para>
/// The arithmetic saturates at the <see cref="int"/> bounds so an absurd attribute value cannot wrap a
/// maximum into a negative pool. Current values are clamped into the derived range, never raised.
/// </para>
/// <para>
/// There is exactly one derivation. <see cref="TryResolveAttributes(ContentSnapshot, in PlayerProfile, in ProgressionState, in EquipmentState, out StatBlock, IReadOnlyList{StatChange}?)"/> is the only place that combines
/// class base, allocated, and equipment values, and both the vital recompute here and the combat
/// strength/endurance helpers use it (ADR-045). The class-only overload was removed so a caller cannot
/// silently forget equipment and clamp a maximum down on level-up.
/// </para>
/// </remarks>
public static class DerivedVitals
{
    /// <summary>The hit points granted by one point of endurance.</summary>
    internal const int HpPerEndurance = 1;

    /// <summary>The mana points granted by one point of intelligence.</summary>
    internal const int MpPerIntelligence = 1;

    /// <summary>
    /// Resolves the effective primary attributes of a player from the class base, the allocated points,
    /// and the flat modifiers of every equipped item.
    /// </summary>
    /// <param name="content">The pinned content snapshot that owns the class and item catalogs.</param>
    /// <param name="profile">The player profile that names the class.</param>
    /// <param name="progression">The experience, level, and allocated attributes.</param>
    /// <param name="equipment">The equipment whose modifiers join the derivation.</param>
    /// <param name="attributes">The effective attributes, or a zero block when the class is missing.</param>
    /// <param name="extraChanges">Changes from status effects, passives and variables, or <see langword="null"/> for none.</param>
    /// <returns>
    /// <see langword="true"/> when the class exists and the attributes were derived; <see langword="false"/>
    /// when the class is missing, in which case no derived value is available.
    /// </returns>
    /// <remarks>
    /// This is the single authoritative derivation used by max vitals and by combat (ADR-045). Level is
    /// represented by the stat points it grants and the player allocates, never by a second term.
    /// </remarks>
    public static bool TryResolveAttributes(
        ContentSnapshot content,
        in PlayerProfile profile,
        in ProgressionState progression,
        in EquipmentState equipment,
        out StatBlock attributes,
        IReadOnlyList<StatChange>? extraChanges = null
    )
    {
        if (!content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            attributes = default;
            return false;
        }

        attributes = ResolveAttributes(content, definition, progression, equipment, extraChanges);
        return true;
    }

    /// <summary>
    /// Recomputes the maximum pools of a player from the class base, the allocated attributes, and the
    /// flat modifier of every equipped item.
    /// </summary>
    /// <param name="content">The pinned content snapshot that owns the class and item catalogs.</param>
    /// <param name="profile">The player profile that names the class.</param>
    /// <param name="progression">The experience, level, and allocated attributes.</param>
    /// <param name="equipment">The equipment whose modifiers join the derivation.</param>
    /// <param name="current">The authoritative current vitals.</param>
    /// <param name="updated">The recomputed vitals with current values clamped into the new ranges.</param>
    /// <returns>
    /// <see langword="true"/> when the class exists and the pools were recomputed; <see langword="false"/>
    /// when the class is missing, in which case no derived value is available.
    /// </returns>
    /// <remarks>
    /// An equipped item whose definition is missing from the pinned snapshot contributes no modifier
    /// instead of aborting the tick; content validation owns the dangling reference. A negative endurance
    /// or intelligence modifier lowers the derived maximum, and the final pool is never below zero.
    /// </remarks>
    internal static bool TryRecompute(
        ContentSnapshot content,
        in PlayerProfile profile,
        in ProgressionState progression,
        in EquipmentState equipment,
        in VitalPools current,
        out VitalPools updated
    )
    {
        if (!content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            updated = current;
            return false;
        }

        var attributes = ResolveAttributes(content, definition, progression, equipment, extraChanges: null);
        var maxHp = Math.Max(
            0,
            SaturatingAdd(definition.BaseVitals.MaxHp, SaturatingMultiply(attributes.Endurance, HpPerEndurance))
        );
        var maxMp = Math.Max(
            0,
            SaturatingAdd(definition.BaseVitals.MaxMp, SaturatingMultiply(attributes.Intelligence, MpPerIntelligence))
        );

        updated = new VitalPools(Clamp(current.Hp, maxHp), Clamp(current.Mp, maxMp), maxHp, maxMp);
        return true;
    }

    /// <summary>
    /// Resolves the effective values of the content-defined stats from their starting values, the
    /// allocated points, and the equipped item stat modifiers, clamped to each stat's limits.
    /// </summary>
    /// <param name="content">The pinned content snapshot that owns the stat and item catalogs.</param>
    /// <param name="progression">The progression carrying the allocated points.</param>
    /// <param name="equipment">The equipment whose stat modifiers join the derivation.</param>
    /// <param name="profile">The player profile that names the class, or <see langword="null"/> for no class attributes.</param>
    /// <param name="extraChanges">Changes from status effects, passives and variables, or <see langword="null"/> for none.</param>
    /// <returns>The effective values by catalog index, with derived stats evaluated from their formulas.</returns>
    public static StatValues ResolveCustomStats(
        ContentSnapshot content,
        in ProgressionState progression,
        in EquipmentState equipment,
        PlayerProfile? profile = null,
        IReadOnlyList<StatChange>? extraChanges = null
    )
    {
        var stats = content.Definitions.Stats;
        if (stats.Count == 0)
        {
            return StatValues.Zero;
        }

        ClassDefinition? characterClass = null;
        if (profile is { } characterProfile)
        {
            content.Definitions.Classes.TryGet(characterProfile.Class, out characterClass);
        }

        var changes = new List<StatChange>();
        StatPipeline.AddClassChanges(changes, characterClass, progression.Level);
        StatPipeline.AddEquipmentChanges(changes, content, equipment, progression.Level);
        if (extraChanges is not null)
        {
            changes.AddRange(extraChanges);
        }

        var attributes = characterClass is not null
            ? ResolveAttributes(content, characterClass, progression, equipment, extraChanges)
            : StatBlock.Zero;
        var values = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["strength"] = attributes.Strength,
            ["endurance"] = attributes.Endurance,
            ["intelligence"] = attributes.Intelligence,
            ["agility"] = attributes.Agility,
            ["will"] = attributes.Will,
            ["level"] = progression.Level,
        };

        var result = StatValues.Zero;
        var all = stats.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        for (var index = 0; index < count; index++)
        {
            var definition = all[index];
            if (definition.IsDerived)
            {
                continue;
            }

            var baseValue = SaturatingAdd(definition.StartingValue, progression.CustomStats.Get(index));
            var resolved = StatPipeline.Resolve(
                definition.Key,
                baseValue,
                changes,
                definition.Minimum,
                definition.Maximum
            );
            result = result.With(index, resolved.Value);
            values[definition.Key] = resolved.Value;
        }

        var resolvedDerived = new bool[count];
        for (var pass = 0; pass <= count; pass++)
        {
            var progress = false;
            for (var index = 0; index < count; index++)
            {
                var definition = all[index];
                if (!definition.IsDerived || resolvedDerived[index] || definition.Formula is not { } formula)
                {
                    continue;
                }

                if (StatFormula.TryEvaluate(formula, values, out var value))
                {
                    var clamped = Math.Clamp(value, definition.Minimum, definition.Maximum);
                    result = result.With(index, clamped);
                    values[definition.Key] = clamped;
                    resolvedDerived[index] = true;
                    progress = true;
                }
            }

            if (!progress)
            {
                break;
            }
        }

        for (var index = 0; index < count; index++)
        {
            var definition = all[index];
            if (definition.IsDerived && !resolvedDerived[index])
            {
                var fallback = Math.Clamp(definition.StartingValue, definition.Minimum, definition.Maximum);
                result = result.With(index, fallback);
                values[definition.Key] = fallback;
            }
        }

        return result;
    }

    /// <summary>Combines class base, allocated, and every modifier into one attribute block.</summary>
    private static StatBlock ResolveAttributes(
        ContentSnapshot content,
        ClassDefinition definition,
        in ProgressionState progression,
        in EquipmentState equipment,
        IReadOnlyList<StatChange>? extraChanges
    )
    {
        var changes = new List<StatChange>();
        StatPipeline.AddClassChanges(changes, definition, progression.Level);
        StatPipeline.AddEquipmentChanges(changes, content, equipment, progression.Level);
        if (extraChanges is not null)
        {
            changes.AddRange(extraChanges);
        }

        return new StatBlock(
            AttributeValue(definition.BaseStats.Strength, progression.Strength, changes, AttributeKind.Strength),
            AttributeValue(definition.BaseStats.Endurance, progression.Endurance, changes, AttributeKind.Endurance),
            AttributeValue(
                definition.BaseStats.Intelligence,
                progression.Intelligence,
                changes,
                AttributeKind.Intelligence
            ),
            AttributeValue(definition.BaseStats.Agility, progression.Agility, changes, AttributeKind.Agility),
            AttributeValue(definition.BaseStats.Will, progression.Will, changes, AttributeKind.Will)
        );
    }

    /// <summary>
    /// Resolves the effective attribute block of an entity: a player from class, allocation, equipment and
    /// statuses; an NPC from its definition; or a summon from its owner. The single shared derivation is used
    /// by combat, damage and trap perception.
    /// </summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="world">The world of the entity.</param>
    /// <param name="entity">The entity to resolve.</param>
    /// <param name="attributes">The effective attributes when one can be resolved.</param>
    /// <returns><see langword="true"/> when the entity or its owner has resolvable attributes.</returns>
    public static bool TryResolveAttributes(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        out StatBlock attributes
    )
    {
        attributes = default;
        entity = FightRules.Credit(world, entity);

        if (world.Has<PlayerProfile>(entity) && world.Has<ProgressionState>(entity))
        {
            var profile = world.Read<PlayerProfile>(entity);
            var progression = world.Read<ProgressionState>(entity);
            var equipment = world.Has<EquipmentState>(entity)
                ? world.Read<EquipmentState>(entity)
                : EquipmentState.Empty;
            List<StatChange>? changes = null;
            if (world.Has<ActiveStatuses>(entity))
            {
                var statuses = world.Read<ActiveStatuses>(entity);
                if (!statuses.IsEmpty)
                {
                    changes = [];
                    AddStatusChanges(changes, content, in statuses);
                }
            }

            return TryResolveAttributes(content, profile, progression, equipment, out attributes, changes);
        }

        if (
            world.Has<NpcState>(entity)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(entity).Definition, out var npc)
        )
        {
            attributes = npc.Stats;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves one stat of an entity without allocating a change list for built-in and flat custom stats.
    /// A derived custom stat falls back to <see cref="ResolveCustomStats"/>.
    /// </summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="world">The world of the entity.</param>
    /// <param name="entity">The entity to resolve.</param>
    /// <param name="key">The stat key, such as <c>strength</c>, <c>will</c> or <c>luck</c>.</param>
    /// <returns>The resolved value, or zero when the stat cannot be resolved.</returns>
    public static int ResolveStat(ContentSnapshot content, World world, EntityHandle entity, string key)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(world);
        entity = FightRules.Credit(world, entity);

        if (world.Has<PlayerProfile>(entity) && world.Has<ProgressionState>(entity))
        {
            return ResolvePlayerStat(
                content,
                world,
                entity,
                world.Read<PlayerProfile>(entity),
                world.Read<ProgressionState>(entity),
                key
            );
        }

        if (
            world.Has<NpcState>(entity)
            && content.Definitions.Npcs.TryGet(world.Read<NpcState>(entity).Definition, out var npc)
        )
        {
            return BuiltInStat(npc.Stats, key);
        }

        return 0;
    }

    private static int ResolvePlayerStat(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        in PlayerProfile profile,
        in ProgressionState progression,
        string key
    )
    {
        var equipment = world.Has<EquipmentState>(entity) ? world.Read<EquipmentState>(entity) : EquipmentState.Empty;
        var classDefinition = content.Definitions.Classes.TryGet(profile.Class, out var foundClass) ? foundClass : null;
        var levels = Math.Max(0, progression.Level - 1);
        var kind = AttributeKindOf(key);
        var flat = 0;
        var percent = 0;

        if (kind is { } attributeKind)
        {
            if (classDefinition is not { } modifiersFromClass)
            {
                return 0;
            }

            var baseValue = SaturatingAdd(
                BuiltInStat(modifiersFromClass.BaseStats, key),
                AllocatedStat(progression, key)
            );
            AddAttributeModifiers(
                modifiersFromClass.Modifiers,
                attributeKind,
                levels,
                stacks: 1,
                useLevels: true,
                ref flat,
                ref percent
            );
            AddStatModifiers(
                modifiersFromClass.StatModifiers,
                key,
                levels,
                stacks: 1,
                useLevels: true,
                ref flat,
                ref percent
            );
            AddEquipmentModifiers(content, equipment, key, attributeKind, levels, ref flat, ref percent);
            AddStatusModifiers(content, world, entity, key, attributeKind, ref flat, ref percent);
            return StatPipeline.Resolve(baseValue, flat, percent, int.MinValue, int.MaxValue).Value;
        }

        var allStats = content.Definitions.Stats.All;
        var count = Math.Min(allStats.Length, StatValues.Capacity);
        for (var index = 0; index < count; index++)
        {
            var definition = allStats[index];
            if (!string.Equals(definition.Key, key, StringComparison.Ordinal))
            {
                continue;
            }

            if (definition.IsDerived)
            {
                List<StatChange>? changes = null;
                if (world.Has<ActiveStatuses>(entity))
                {
                    var statuses = world.Read<ActiveStatuses>(entity);
                    if (!statuses.IsEmpty)
                    {
                        changes = [];
                        AddStatusChanges(changes, content, in statuses);
                    }
                }

                var derived = ResolveCustomStats(content, progression, equipment, profile, changes);
                return derived.Get(index);
            }

            var baseValue = SaturatingAdd(definition.StartingValue, progression.CustomStats.Get(index));
            if (classDefinition is { } modifiersFromClass)
            {
                AddStatModifiers(
                    modifiersFromClass.StatModifiers,
                    key,
                    levels,
                    stacks: 1,
                    useLevels: true,
                    ref flat,
                    ref percent
                );
            }

            AddEquipmentStatModifiers(content, equipment, key, levels, ref flat, ref percent);
            AddStatusStatModifiers(content, world, entity, key, ref flat, ref percent);
            return StatPipeline.Resolve(baseValue, flat, percent, definition.Minimum, definition.Maximum).Value;
        }

        return 0;
    }

    private static void AddEquipmentModifiers(
        ContentSnapshot content,
        in EquipmentState equipment,
        string key,
        AttributeKind kind,
        int levels,
        ref int flat,
        ref int percent
    )
    {
        var slots = equipment.Slots;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
            {
                continue;
            }

            AddAttributeModifiers(item.Modifiers, kind, levels, stacks: 1, useLevels: true, ref flat, ref percent);
            AddStatModifiers(item.StatModifiers, key, levels, stacks: 1, useLevels: true, ref flat, ref percent);
        }
    }

    private static void AddEquipmentStatModifiers(
        ContentSnapshot content,
        in EquipmentState equipment,
        string key,
        int levels,
        ref int flat,
        ref int percent
    )
    {
        var slots = equipment.Slots;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
            {
                continue;
            }

            AddStatModifiers(item.StatModifiers, key, levels, stacks: 1, useLevels: true, ref flat, ref percent);
        }
    }

    private static void AddStatusModifiers(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        string key,
        AttributeKind kind,
        ref int flat,
        ref int percent
    )
    {
        if (!world.Has<ActiveStatuses>(entity))
        {
            return;
        }

        var slots = world.Read<ActiveStatuses>(entity).Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var status))
            {
                continue;
            }

            AddAttributeModifiers(
                status.Modifiers,
                kind,
                levels: 0,
                stacks: slot.Stacks,
                useLevels: false,
                ref flat,
                ref percent
            );
            AddStatModifiers(
                status.StatModifiers,
                key,
                levels: 0,
                stacks: slot.Stacks,
                useLevels: false,
                ref flat,
                ref percent
            );
        }
    }

    private static void AddStatusStatModifiers(
        ContentSnapshot content,
        World world,
        EntityHandle entity,
        string key,
        ref int flat,
        ref int percent
    )
    {
        if (!world.Has<ActiveStatuses>(entity))
        {
            return;
        }

        var slots = world.Read<ActiveStatuses>(entity).Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var status))
            {
                continue;
            }

            AddStatModifiers(
                status.StatModifiers,
                key,
                levels: 0,
                stacks: slot.Stacks,
                useLevels: false,
                ref flat,
                ref percent
            );
        }
    }

    private static void AddStatusChanges(List<StatChange> target, ContentSnapshot content, in ActiveStatuses statuses)
    {
        var slots = statuses.Slots;
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var status))
            {
                continue;
            }

            var stacks = slot.Stacks;
            foreach (var modifier in status.Modifiers)
            {
                var amount = SaturatingMultiply(modifier.Amount, stacks);
                target.Add(
                    new StatChange(
                        StatChangeSource.Status,
                        StatPipeline.AttributeKey(modifier.Kind),
                        amount,
                        modifier.Percent
                    )
                );
            }

            foreach (var modifier in status.StatModifiers)
            {
                var amount = SaturatingMultiply(modifier.Amount, stacks);
                target.Add(new StatChange(StatChangeSource.Status, modifier.StatKey, amount, modifier.Percent));
            }
        }
    }

    private static void AddAttributeModifiers(
        ImmutableArray<AttributeModifier> modifiers,
        AttributeKind kind,
        int levels,
        int stacks,
        bool useLevels,
        ref int flat,
        ref int percent
    )
    {
        foreach (var modifier in modifiers)
        {
            if (modifier.Kind != kind)
            {
                continue;
            }

            var amount = useLevels && modifier.PerLevel ? SaturatingMultiply(modifier.Amount, levels) : modifier.Amount;
            amount = SaturatingMultiply(amount, stacks);
            if (modifier.Percent)
            {
                percent = SaturatingAdd(percent, amount);
            }
            else
            {
                flat = SaturatingAdd(flat, amount);
            }
        }
    }

    private static void AddStatModifiers(
        ImmutableArray<StatModifier> modifiers,
        string key,
        int levels,
        int stacks,
        bool useLevels,
        ref int flat,
        ref int percent
    )
    {
        foreach (var modifier in modifiers)
        {
            if (!string.Equals(modifier.StatKey, key, StringComparison.Ordinal))
            {
                continue;
            }

            var amount = useLevels && modifier.PerLevel ? SaturatingMultiply(modifier.Amount, levels) : modifier.Amount;
            amount = SaturatingMultiply(amount, stacks);
            if (modifier.Percent)
            {
                percent = SaturatingAdd(percent, amount);
            }
            else
            {
                flat = SaturatingAdd(flat, amount);
            }
        }
    }

    private static AttributeKind? AttributeKindOf(string key) =>
        key switch
        {
            "strength" => AttributeKind.Strength,
            "endurance" => AttributeKind.Endurance,
            "intelligence" => AttributeKind.Intelligence,
            "agility" => AttributeKind.Agility,
            "will" => AttributeKind.Will,
            _ => null,
        };

    private static int BuiltInStat(in StatBlock stats, string key) =>
        key switch
        {
            "strength" => stats.Strength,
            "endurance" => stats.Endurance,
            "intelligence" => stats.Intelligence,
            "agility" => stats.Agility,
            "will" => stats.Will,
            _ => 0,
        };

    private static int AllocatedStat(in ProgressionState progression, string key) =>
        key switch
        {
            "strength" => progression.Strength,
            "endurance" => progression.Endurance,
            "intelligence" => progression.Intelligence,
            "agility" => progression.Agility,
            "will" => progression.Will,
            _ => 0,
        };

    private static int AttributeValue(int baseValue, int allocated, List<StatChange> changes, AttributeKind kind) =>
        StatPipeline
            .Resolve(
                StatPipeline.AttributeKey(kind),
                SaturatingAdd(baseValue, allocated),
                changes,
                int.MinValue,
                int.MaxValue
            )
            .Value;

    /// <summary>Adds two integers, saturating at the <see cref="int"/> bounds.</summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value, which may be negative.</param>
    /// <returns>The saturated sum.</returns>
    internal static int SaturatingAdd(int left, int right)
    {
        var sum = (long)left + right;

        if (sum > int.MaxValue)
        {
            return int.MaxValue;
        }

        return sum < int.MinValue ? int.MinValue : (int)sum;
    }

    /// <summary>Multiplies two integers, saturating at the <see cref="int"/> bounds.</summary>
    /// <param name="value">The value to multiply.</param>
    /// <param name="factor">The non-negative factor.</param>
    /// <returns>The saturated product.</returns>
    internal static int SaturatingMultiply(int value, int factor)
    {
        var product = (long)value * factor;

        if (product > int.MaxValue)
        {
            return int.MaxValue;
        }

        return product < int.MinValue ? int.MinValue : (int)product;
    }

    /// <summary>Clamps a current vital into <c>[0, maximum]</c>.</summary>
    /// <param name="value">The current value.</param>
    /// <param name="maximum">The non-negative maximum.</param>
    /// <returns>The clamped value.</returns>
    private static int Clamp(int value, int maximum) =>
        value < 0 ? 0
        : value > maximum ? maximum
        : value;
}
