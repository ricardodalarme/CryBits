using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: one entity damaged another.
/// </summary>
/// <remarks>
/// The amount is the damage actually applied after mitigation. A critical hit is reported explicitly
/// instead of being folded into the amount, so a client can present it without recomputing combat.
/// </remarks>
/// <param name="Attacker">The zone-local handle of the attacking entity.</param>
/// <param name="Victim">The zone-local handle of the damaged entity.</param>
/// <param name="Amount">The damage applied, after mitigation.</param>
/// <param name="Critical">Whether the hit was a critical hit.</param>
/// <param name="Tick">The tick at which the damage was applied.</param>
public readonly record struct DamageDealtEvent(
    EntityHandle Attacker,
    EntityHandle Victim,
    int Amount,
    bool Critical,
    Tick Tick);
