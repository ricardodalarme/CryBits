using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Shops;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class ShopsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddPlace(services => new ShopPlaceHandler(
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Optional<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services),
                ZoneServiceLookup.Optional<EventStage>(services)
            ))
            .AddSystem(services => new ShopSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<EventStage>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .SendEvent(
                static (in ShopOpenedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in ShopClosedEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(static (in ShopPurchaseEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent(static (in ShopSaleEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
