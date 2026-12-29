using CryBits.Client.Events;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;

namespace CryBits.Client.Combat;

/// <summary>One entity damaged another.</summary>
public sealed record DamageRaised : ClientEvent
{
    /// <summary>Creates a damage event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="attacker">The entity that dealt the damage.</param>
    /// <param name="victim">The entity that took it.</param>
    /// <param name="amount">The damage amount (or heal amount when outcome is Heal).</param>
    /// <param name="critical">Whether the hit was critical.</param>
    /// <param name="outcome">The hit outcome (normal, crit, miss, dodge, block, immune, absorbed, heal).</param>
    /// <param name="shieldAbsorbed">Amount of damage absorbed by shields.</param>
    /// <param name="source">What did it.</param>
    /// <returns>The event.</returns>
    public static DamageRaised Create(
        ulong serverTick,
        EntityKey attacker,
        EntityKey victim,
        int amount,
        bool critical,
        HitOutcome outcome = HitOutcome.Normal,
        int shieldAbsorbed = 0,
        DamageSource source = DamageSource.Swing
    )
    {
        var resolved = outcome == HitOutcome.Normal && critical ? HitOutcome.Critical : outcome;
        return new()
        {
            ServerTick = serverTick,
            Subject = attacker,
            Target = victim,
            DamageAmount = amount,
            ShieldAbsorbed = shieldAbsorbed,
            Outcome = resolved,
            Source = source,
        };
    }

    /// <summary>The damage taken, or the amount healed.</summary>
    public int DamageAmount { get; init; }

    /// <summary>How much of the damage a shield absorbed.</summary>
    public int ShieldAbsorbed { get; init; }

    /// <summary>How the hit landed.</summary>
    public HitOutcome Outcome { get; init; }

    /// <summary>What did it.</summary>
    public DamageSource Source { get; init; }
}
