using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using ProgressionComponent = CryBits.Contracts.Components.Progression;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Common;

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
/// There is exactly one derivation. <see cref="TryResolveAttributes"/> is the only place that combines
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
        in ProgressionComponent progression,
        in EquipmentState equipment,
        out StatBlock attributes)
    {
        if (!content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            attributes = default;
            return false;
        }

        attributes = ResolveAttributes(content, definition, progression, equipment);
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
        in ProgressionComponent progression,
        in EquipmentState equipment,
        in VitalsComponent current,
        out VitalsComponent updated)
    {
        if (!content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            updated = current;
            return false;
        }

        var attributes = ResolveAttributes(content, definition, progression, equipment);
        var maxHp = Math.Max(
            0,
            SaturatingAdd(
                definition.BaseVitals.MaxHp,
                SaturatingMultiply(attributes.Endurance, HpPerEndurance)));
        var maxMp = Math.Max(
            0,
            SaturatingAdd(
                definition.BaseVitals.MaxMp,
                SaturatingMultiply(attributes.Intelligence, MpPerIntelligence)));

        updated = new VitalsComponent(
            Clamp(current.Hp, maxHp),
            Clamp(current.Mp, maxMp),
            maxHp,
            maxMp);
        return true;
    }

    /// <summary>
    /// Resolves the effective values of the content-defined stats from their starting values, the
    /// allocated points, and the equipped item stat modifiers, clamped to each stat's limits.
    /// </summary>
    /// <param name="content">The pinned content snapshot that owns the stat and item catalogs.</param>
    /// <param name="progression">The progression carrying the allocated points.</param>
    /// <param name="equipment">The equipment whose stat modifiers join the derivation.</param>
    /// <returns>The effective values by catalog index; derived stats keep their starting value.</returns>
    public static StatValues ResolveCustomStats(
        ContentSnapshot content,
        in ProgressionComponent progression,
        in EquipmentState equipment)
    {
        var stats = content.Definitions.Stats;
        if (stats.Count == 0)
        {
            return StatValues.Zero;
        }

        var result = StatValues.Zero;
        var all = stats.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        for (var index = 0; index < count; index++)
        {
            var definition = all[index];
            if (definition.IsDerived)
            {
                result = result.With(index, Math.Clamp(definition.StartingValue, definition.Minimum, definition.Maximum));
                continue;
            }

            var value = SaturatingAdd(definition.StartingValue, progression.CustomStats.Get(index));
            value = SaturatingAdd(value, EquipmentStatBonus(content, equipment, definition.Key));
            result = result.With(index, Math.Clamp(value, definition.Minimum, definition.Maximum));
        }

        return result;
    }

    private static int EquipmentStatBonus(
        ContentSnapshot content,
        in EquipmentState equipment,
        string key)
    {
        var total = 0;
        var slots = equipment.Slots;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
            {
                continue;
            }

            var modifiers = item.StatModifiers;
            for (var index = 0; index < modifiers.Length; index++)
            {
                if (string.Equals(modifiers[index].StatKey, key, StringComparison.Ordinal))
                {
                    total = SaturatingAdd(total, modifiers[index].Amount);
                }
            }
        }

        return total;
    }

    /// <summary>Combines class base, allocated, and equipment modifiers into one attribute block.</summary>
    private static StatBlock ResolveAttributes(
        ContentSnapshot content,
        ClassDefinition definition,
        in ProgressionComponent progression,
        in EquipmentState equipment) =>
        new(
            Effective(definition.BaseStats.Strength, progression.Strength, content, equipment, AttributeKind.Strength),
            Effective(definition.BaseStats.Endurance, progression.Endurance, content, equipment, AttributeKind.Endurance),
            Effective(definition.BaseStats.Intelligence, progression.Intelligence, content, equipment, AttributeKind.Intelligence),
            Effective(definition.BaseStats.Agility, progression.Agility, content, equipment, AttributeKind.Agility),
            Effective(definition.BaseStats.Will, progression.Will, content, equipment, AttributeKind.Will));

    /// <summary>Adds one attribute's class base, allocated points, and equipment modifiers.</summary>
    private static int Effective(
        int baseValue,
        int allocated,
        ContentSnapshot content,
        in EquipmentState equipment,
        AttributeKind kind) =>
        SaturatingAdd(
            SaturatingAdd(baseValue, allocated),
            EquipmentBonus(content, equipment, kind));

    /// <summary>Sums the flat modifiers of one attribute across every equipped item.</summary>
    /// <param name="content">The pinned content snapshot that resolves the equipped item definitions.</param>
    /// <param name="equipment">The equipment to inspect.</param>
    /// <param name="kind">The attribute to sum.</param>
    /// <returns>The saturated sum, which may be negative.</returns>
    private static int EquipmentBonus(
        ContentSnapshot content,
        in EquipmentState equipment,
        AttributeKind kind)
    {
        var total = 0;
        var slots = equipment.Slots;

        for (var slot = 0; slot < slots.Length; slot++)
        {
            var stack = slots[slot];
            if (stack.IsEmpty || !content.Definitions.Items.TryGet(stack.Item, out var item))
            {
                continue;
            }

            var modifiers = item.Modifiers;
            for (var index = 0; index < modifiers.Length; index++)
            {
                if (modifiers[index].Kind == kind)
                {
                    total = SaturatingAdd(total, modifiers[index].Amount);
                }
            }
        }

        return total;
    }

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
    private static int SaturatingMultiply(int value, int factor)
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
        value < 0 ? 0 : value > maximum ? maximum : value;
}
