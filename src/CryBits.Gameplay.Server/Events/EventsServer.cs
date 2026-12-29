using System.Runtime.InteropServices;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Cutscenes;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Movement;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class EventsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        BuiltInEventCommands.Configure(server);
        server
            .AddVisibilityRule(new HiddenNpcVisibility())
            .AddSystem(services => new EventSystem(
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<EventStage>(services),
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Optional<IGameDay>(services),
                ZoneServiceLookup.Optional<ZoneCopy>(services),
                server.Registry<EventCommandRegistrations>().Handlers,
                server.Registry<PlaceRegistrations>().Resolve(services),
                ZoneServiceLookup.Optional<EventStateStore>(services),
                ZoneServiceLookup.Optional<CutsceneHistoryStore>(services),
                ZoneServiceLookup.Optional<QuestHistoryStore>(services)
            ))
            .AddSystem(services => new EventTriggerSystem(
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Optional<EventStateStore>(services)
            ))
            .SendEvent<EventCueEvent, EventShown>(ShowCue);
    }

    // A cue concerns only the player the event runs for.
    private static bool ShowCue(in EventCueEvent fact, IEventViewer viewer, out EventShown shown)
    {
        if (fact.Entity != viewer.Player || !viewer.Sees(fact.Entity))
        {
            shown = default;
            return false;
        }

        var values = new string[fact.Values.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = fact.Values[index].ToString();
        }

        shown = new EventShown(
            fact.Entity,
            fact.Event,
            fact.Page,
            fact.Step,
            fact.Tick,
            ImmutableCollectionsMarshal.AsImmutableArray(values)
        );
        return true;
    }
}
