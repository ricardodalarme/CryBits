using CryBits.Content.Catalogs;
using CryBits.Simulation.Contracts.Components;
using ProgressionComponent = CryBits.Simulation.Contracts.Components.Progression;
using VitalsComponent = CryBits.Simulation.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Common;

/// <summary>
/// Derives the maximum vital pool of a character from its class and allocated attributes.
/// </summary>
/// <remarks>
/// <para>
/// The v1 formula is the class base pool plus one hit point per point of endurance and one mana point
/// per point of intelligence, counting both the class's starting attributes and the points the player
/// allocated. Equipment modifiers are owned by W4-H and are not part of this package; when that
/// package lands it extends this helper instead of duplicating the derivation in every system.
/// </para>
/// <para>
/// The arithmetic saturates at <see cref="int.MaxValue"/> so an absurd attribute value cannot wrap a
/// maximum into a negative pool. Current values are clamped into the derived range, never raised.
/// </para>
/// </remarks>
internal static class DerivedVitals
{
    /// <summary>The hit points granted by one point of endurance.</summary>
    internal const int HpPerEndurance = 1;

    /// <summary>The mana points granted by one point of intelligence.</summary>
    internal const int MpPerIntelligence = 1;

    /// <summary>
    /// Recomputes the maximum pools of a player from the class base and the allocated attributes.
    /// </summary>
    /// <param name="content">The pinned content snapshot that owns the class catalog.</param>
    /// <param name="profile">The player profile that names the class.</param>
    /// <param name="progression">The experience, level, and allocated attributes.</param>
    /// <param name="current">The authoritative current vitals.</param>
    /// <param name="updated">The recomputed vitals with current values clamped into the new ranges.</param>
    /// <returns>
    /// <see langword="true"/> when the class exists and the pools were recomputed; <see langword="false"/>
    /// when the class is missing, in which case no derived value is available.
    /// </returns>
    internal static bool TryRecompute(
        ContentSnapshot content,
        in PlayerProfile profile,
        in ProgressionComponent progression,
        in VitalsComponent current,
        out VitalsComponent updated)
    {
        if (!content.Definitions.Classes.TryGet(profile.Class, out var definition))
        {
            updated = current;
            return false;
        }

        var endurance = SaturatingAdd(definition.BaseStats.Endurance, progression.Endurance);
        var intelligence = SaturatingAdd(definition.BaseStats.Intelligence, progression.Intelligence);

        var maxHp = Math.Max(
            0,
            SaturatingAdd(
                definition.BaseVitals.MaxHp,
                SaturatingMultiply(endurance, HpPerEndurance)));
        var maxMp = Math.Max(
            0,
            SaturatingAdd(
                definition.BaseVitals.MaxMp,
                SaturatingMultiply(intelligence, MpPerIntelligence)));

        updated = new VitalsComponent(
            Clamp(current.Hp, maxHp),
            Clamp(current.Mp, maxMp),
            maxHp,
            maxMp);
        return true;
    }

    /// <summary>Adds two non-negative integers, saturating at <see cref="int.MaxValue"/>.</summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns>The saturated sum.</returns>
    internal static int SaturatingAdd(int left, int right)
    {
        var sum = (long)left + right;
        return (int)Math.Min(sum, int.MaxValue);
    }

    /// <summary>Multiplies two non-negative integers, saturating at <see cref="int.MaxValue"/>.</summary>
    /// <param name="value">The value to multiply.</param>
    /// <param name="factor">The non-negative factor.</param>
    /// <returns>The saturated product.</returns>
    private static int SaturatingMultiply(int value, int factor)
    {
        var product = (long)value * factor;
        return (int)Math.Min(product, int.MaxValue);
    }

    /// <summary>Clamps a current vital into <c>[0, maximum]</c>.</summary>
    /// <param name="value">The current value.</param>
    /// <param name="maximum">The non-negative maximum.</param>
    /// <returns>The clamped value.</returns>
    private static int Clamp(int value, int maximum) =>
        value < 0 ? 0 : value > maximum ? maximum : value;
}
