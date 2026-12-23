using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// One visible trade-state transition recorded by the registry for the coordinator to emit.
/// </summary>
/// <remarks>
/// The fact carries both durable participant identities and the confirmation flags so an emission is
/// independent of a session slot that may be recycled later in the same tick. Offers stay in registry
/// storage and are read when the fact drains; a terminal fact has no offers.
/// </remarks>
/// <param name="Trade">The trade identity.</param>
/// <param name="ParticipantA">The durable identity of the first participant.</param>
/// <param name="ParticipantB">The durable identity of the second participant.</param>
/// <param name="Kind">The kind of visible change.</param>
/// <param name="Version">The offer version at the transition.</param>
/// <param name="ConfirmedA">Whether the first participant confirmed the version.</param>
/// <param name="ConfirmedB">Whether the second participant confirmed the version.</param>
/// <param name="Tick">The tick at which the transition was applied.</param>
public readonly record struct TradeChangeFact(
    TradeId Trade,
    EntityKey ParticipantA,
    EntityKey ParticipantB,
    TradeChangeKind Kind,
    int Version,
    bool ConfirmedA,
    bool ConfirmedB,
    Tick Tick);
