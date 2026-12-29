using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.GroundItems;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class GroundItemsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new GroundItemSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<GroundItemOptions>(services)?.DespawnTicks
                    ?? GroundItemSystem.DefaultDespawnTicks,
                ZoneServiceLookup.Optional<IItemCustodyJournal>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .SendEvent(
                static (in ItemDroppedEvent f, IEventViewer viewer) =>
                    viewer.Sees(f.Entity) && viewer.Sees(f.GroundItem)
            )
            .SendEvent<ItemPickedUpEvent, ItemPickedUpEvent>(ShowPickUp);
    }

    // A stack that was taken whole is already gone, and goes out as none.
    private static bool ShowPickUp(in ItemPickedUpEvent fact, IEventViewer viewer, out ItemPickedUpEvent shown)
    {
        shown = viewer.Sees(fact.GroundItem) ? fact : fact with { GroundItem = EntityHandle.None };
        return viewer.Sees(fact.Entity);
    }
}
