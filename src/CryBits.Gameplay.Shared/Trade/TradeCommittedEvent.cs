using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// A fact: a trade committed and the reserved stacks moved atomically.
/// </summary>
/// <remarks>
/// The event is emitted only after the transfer is durable and both inventories hold their new contents,
/// so a client never observes a committed trade with a half-applied inventory.
/// </remarks>
/// <param name="A">The zone-local handle of the first participant.</param>
/// <param name="B">The zone-local handle of the second participant.</param>
/// <param name="ParticipantA">The durable identity of the first participant.</param>
/// <param name="ParticipantB">The durable identity of the second participant.</param>
/// <param name="Tick">The tick at which the trade committed.</param>
/// <remarks>
/// The durable identities gate delivery to the two participants; the handles only let each participant's
/// observer resolve the partner alias the wire payload names.
/// </remarks>
[Event("rpg.trade_committed")]
public readonly partial record struct TradeCommittedEvent(
    EntityHandle A,
    EntityHandle B,
    EntityKey ParticipantA,
    EntityKey ParticipantB,
    Tick Tick
);
