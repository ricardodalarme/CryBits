using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.GroundItems;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class GroundItemsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<DropItem, DropItemCommand>(static c =>
                new DropItemCommand(c.Actor, c.Sequence, c.Command.InventorySlot, c.Command.Amount))
            .ReceiveCommand<PickUpItem, PickupItemCommand>(static c =>
                new PickupItemCommand(c.Actor, c.Sequence, c.Command.GroundItem))
            .SendEvent<ItemDroppedEvent>(static (in ItemDroppedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity) && viewer.Sees(f.GroundItem))
            .SendEvent<ItemPickedUpEvent, ItemPickedUpEvent>(ShowPickUp);
    }

    // A stack that was taken whole is already gone, and goes out as none.
    private static bool ShowPickUp(in ItemPickedUpEvent fact, IEventViewer viewer, out ItemPickedUpEvent shown)
    {
        shown = viewer.Sees(fact.GroundItem) ? fact : fact with { GroundItem = EntityHandle.None };
        return viewer.Sees(fact.Entity);
    }
}
