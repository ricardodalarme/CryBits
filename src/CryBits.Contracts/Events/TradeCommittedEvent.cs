using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Contracts.Events;

/// <summary>
/// A fact: a trade committed and the reserved stacks moved atomically.
/// </summary>
/// <remarks>
/// The event is emitted only after the transfer is durable and both inventories hold their new contents,
/// so a client never observes a committed trade with a half-applied inventory.
/// </remarks>
/// <param name="A">The zone-local handle of the first participant.</param>
/// <param name="B">The zone-local handle of the second participant.</param>
/// <param name="Tick">The tick at which the trade committed.</param>
public readonly record struct TradeCommittedEvent(EntityHandle A, EntityHandle B, Tick Tick);
