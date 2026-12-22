using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: the party membership of an entity changed.
/// </summary>
/// <remarks>
/// Party membership is a domain aggregate keyed by durable identity, not a component. The event tells a
/// client that its social snapshot is stale; the snapshot itself is replicated reliably.
/// </remarks>
/// <param name="Entity">The zone-local handle of the affected entity.</param>
/// <param name="Kind">The kind of membership change.</param>
/// <param name="Tick">The tick at which the party changed.</param>
public readonly record struct PartyChangedEvent(EntityHandle Entity, PartyChangeKind Kind, Tick Tick);
