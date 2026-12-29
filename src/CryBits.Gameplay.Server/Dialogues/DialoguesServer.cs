using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Dialogues;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class DialoguesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem(services => new DialogueSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services),
                server.Registry<PlaceRegistrations>().Resolve(services),
                ZoneServiceLookup.Optional<QuestHistoryStore>(services)
            ))
            .SendEvent(
                static (in DialogueShownEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            )
            .SendEvent(
                static (in DialogueClosedEvent f, IEventViewer viewer) =>
                    f.Entity == viewer.Player && viewer.Sees(f.Entity)
            );
    }
}
