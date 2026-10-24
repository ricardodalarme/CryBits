using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;

namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The validated result of one trade commit attempt.
/// </summary>
/// <remarks>
/// A plan is produced only after the durability journal accepted the transfer, and it carries the exact
/// inventories the caller must write and the fact the caller must emit. The caller writes both inventories
/// inside one system execution and emits <see cref="Event"/> afterwards, so no failure can occur between
/// the first write and the second and no consumer observes a half-applied trade.
/// </remarks>
/// <param name="Trade">The trade identity.</param>
/// <param name="ParticipantA">The durable identity of the first participant.</param>
/// <param name="ParticipantB">The durable identity of the second participant.</param>
/// <param name="InventoryA">The first participant's inventory after the transfer.</param>
/// <param name="InventoryB">The second participant's inventory after the transfer.</param>
/// <param name="Event">The commit fact to emit.</param>
public readonly record struct TradeCommitPlan(
    TradeId Trade,
    EntityKey ParticipantA,
    EntityKey ParticipantB,
    InventoryState InventoryA,
    InventoryState InventoryB,
    TradeCommittedEvent Event);
