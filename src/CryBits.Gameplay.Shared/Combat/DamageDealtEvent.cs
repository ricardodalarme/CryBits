using CryBits.Content.Definitions.Combat;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>
/// A fact: one entity damaged (or attempted to hit) another.
/// </summary>
/// <remarks>
/// The amount is the damage actually applied after mitigation (or healed when <see cref="Outcome"/> is
/// <see cref="HitOutcome.Heal"/>). <see cref="Outcome"/> and <see cref="ShieldAbsorbed"/> are reported
/// explicitly so a client can present crits, misses, dodges, blocks, immunities, and shields without
/// recomputing combat.
/// </remarks>
/// <param name="Attacker">The zone-local handle of the attacking entity.</param>
/// <param name="Victim">The zone-local handle of the damaged entity.</param>
/// <param name="Amount">The HP damage applied (or HP healed for <see cref="HitOutcome.Heal"/>).</param>
/// <param name="Critical">Whether the hit was a critical hit.</param>
/// <param name="Tick">The tick at which the hit occurred.</param>
/// <param name="Outcome">The visible outcome of the hit.</param>
/// <param name="ShieldAbsorbed">How much damage was absorbed by shields on the victim.</param>
/// <param name="Source">What did it.</param>
/// <param name="Credit">
/// The entity credited for the hit when it differs from <paramref name="Attacker"/>, such as the owner of a
/// summon, or <see langword="null"/> when the attacker itself is credited.
/// </param>
[Event("rpg.damage_dealt")]
public readonly partial record struct DamageDealtEvent(
    EntityHandle Attacker,
    EntityHandle Victim,
    int Amount,
    bool Critical,
    Tick Tick,
    HitOutcome Outcome = HitOutcome.Normal,
    int ShieldAbsorbed = 0,
    DamageSource Source = DamageSource.Swing,
    EntityHandle? Credit = null
);
