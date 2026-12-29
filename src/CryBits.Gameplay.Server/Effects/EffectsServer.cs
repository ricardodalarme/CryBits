using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>The server part of this feature's wire: who is shown a visual cue.</summary>
public sealed class EffectsServer : IServerModule
{
    /// <summary>The most visual cues one player is sent in a tick, so a crowd cannot fill the channel.</summary>
    public const int MaxCuesPerTick = 32;

    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        BuiltInEffectHandlers.Configure(server);
        server
            .AddSystem(services => new EffectSystem(
                ZoneServiceLookup.Require<TradeRegistry>(services),
                ZoneServiceLookup.Optional<EffectHandlerRegistry>(services),
                variables: ZoneServiceLookup.Optional<VariableStore>(services),
                parties: ZoneServiceLookup.Require<PartyRegistry>(services),
                day: ZoneServiceLookup.Optional<IGameDay>(services),
                history: ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                places: server.Registry<PlaceRegistrations>().Resolve(services)
            ))
            .SendEvent<VisualCueEvent, VisualCueEvent>(ShowCue, maxPerTick: MaxCuesPerTick);
    }

    // The place is always sent, because the cue can arrive before the character or after it left. Someone the
    // viewer cannot see is not named, so nothing tells where they are.
    private static bool ShowCue(in VisualCueEvent fact, IEventViewer viewer, out VisualCueEvent shown)
    {
        var seen = viewer.Sees(fact.Entity);
        shown = fact with
        {
            Entity = seen ? fact.Entity : EntityHandle.None,
            Source = viewer.Sees(fact.Source) ? fact.Source : EntityHandle.None,
        };
        return seen || viewer.SeesPlace(fact.Map, fact.At);
    }
}
