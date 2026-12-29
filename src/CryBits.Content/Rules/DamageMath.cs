using System.Collections.Immutable;
using CryBits.Content.Definitions.Combat;

namespace CryBits.Content.Rules;

/// <summary>
/// Applies a damage type and an actor's resistance to a hit.
/// </summary>
/// <remarks>
/// <para>
/// A resistance is measured in parts per thousand: <c>0</c> is neutral, <c>500</c> halves the hit,
/// <c>1000</c> is immune, <c>-500</c> adds half again, and <c>-1000</c> doubles it. Below
/// <c>-1000</c> the hit becomes a heal instead: <c>-1500</c> heals for half the hit and <c>-2000</c>
/// heals for the whole hit.
/// </para>
/// <para>
/// All arithmetic is integer and saturates at the <see cref="int"/> bounds, so every host reaches the
/// same result.
/// </para>
/// </remarks>
public static class DamageMath
{
    /// <summary>The neutral multiplier in parts per thousand.</summary>
    public const int NeutralPerMille = 0;

    /// <summary>The immune multiplier in parts per thousand.</summary>
    public const int ImmunePerMille = 1000;

    /// <summary>The doubling multiplier in parts per thousand.</summary>
    public const int WeakPerMille = -1000;

    /// <summary>Applies one resistance to a positive hit.</summary>
    /// <param name="damage">The untyped hit amount.</param>
    /// <param name="resistancePerMille">The matching resistance, or <see cref="NeutralPerMille"/> when none applies.</param>
    /// <param name="damageAfter">The damage that remains after the resistance.</param>
    /// <param name="healing">The amount healed instead of damaged when the resistance absorbs the hit.</param>
    public static void Apply(int damage, int resistancePerMille, out int damageAfter, out int healing)
    {
        damageAfter = 0;
        healing = 0;
        if (damage <= 0)
        {
            return;
        }

        if (resistancePerMille < WeakPerMille)
        {
            var absorbed = (long)damage * (-resistancePerMille - ImmunePerMille) / 1000;
            healing = absorbed > int.MaxValue ? int.MaxValue : (int)absorbed;
            return;
        }

        var factor = 1000L - resistancePerMille;
        if (factor <= 0)
        {
            return;
        }

        var result = damage * factor / 1000;
        if (result < 1)
        {
            result = 1;
        }

        damageAfter = result > int.MaxValue ? int.MaxValue : (int)result;
    }

    /// <summary>Finds the matching resistance in a list, or neutral when none applies.</summary>
    /// <param name="resistances">The actor's resistances.</param>
    /// <param name="type">The damage type, or <see langword="null"/> for untyped damage.</param>
    /// <returns>The first matching resistance, or <see cref="NeutralPerMille"/>.</returns>
    public static int ResistanceOf(
        ImmutableArray<DamageResistance> resistances,
        Core.Ids.ContentId<DamageTypeDefinition>? type
    )
    {
        if (type is not { } wanted || resistances.IsDefaultOrEmpty)
        {
            return NeutralPerMille;
        }

        for (var index = 0; index < resistances.Length; index++)
        {
            if (resistances[index].Type == wanted)
            {
                return resistances[index].PerMille;
            }
        }

        return NeutralPerMille;
    }
}
