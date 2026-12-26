using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>
/// One persisted active status effect saved by its stable content key so renames and reorders stay intact.
/// </summary>
/// <param name="Key">The status definition key.</param>
/// <param name="Caster">The caster's durable identity, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="RemainingTicks">Remaining duration in simulation ticks (0 = permanent until removed).</param>
/// <param name="ShieldRemaining">Remaining absorptive shield hit points.</param>
/// <param name="Stacks">Stack count (1..99).</param>
/// <param name="CountsOffline">Whether <paramref name="RemainingTicks"/> decreases while logged out.</param>
public sealed record StatusSaveValue(
    string Key,
    EntityKey Caster,
    long RemainingTicks,
    int ShieldRemaining,
    byte Stacks,
    bool CountsOffline);
