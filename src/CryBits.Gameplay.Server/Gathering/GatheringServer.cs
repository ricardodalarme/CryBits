using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Gathering;

/// <summary>The server part of this feature's wire: who is told what happened.</summary>
public sealed class GatheringServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new GatheringSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .SendEvent(
                static (in GatheredEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
            );
    }
}
