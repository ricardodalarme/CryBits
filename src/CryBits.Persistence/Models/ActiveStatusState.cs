using CryBits.Core.Ids;

namespace CryBits.Persistence.Models;

/// <summary>One persisted active status effect saved on a character.</summary>
/// <param name="Key">The stable status definition key.</param>
/// <param name="Caster">The caster's durable identity, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="RemainingTicks">Remaining duration in simulation ticks (0 = permanent until removed).</param>
/// <param name="ShieldRemaining">Remaining absorptive shield hit points.</param>
/// <param name="Stacks">Stack count (1..99).</param>
/// <param name="CountsOffline">Whether <paramref name="RemainingTicks"/> decreases while logged out.</param>
public sealed record ActiveStatusState(
    string Key,
    EntityKey Caster,
    long RemainingTicks,
    int ShieldRemaining,
    byte Stacks,
    bool CountsOffline);
