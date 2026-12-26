using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Modules;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class CommonServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<CommandRejectedEvent>(static (in CommandRejectedEvent f, IEventViewer viewer) => f.Actor == viewer.Player && viewer.Sees(f.Actor))
            .SendEvent<VisualCueEvent, VisualCueEvent>(ShowCue, maxPerTick: MaxCuesPerTick);
    }

    /// <summary>The most visual cues one player is sent in a tick, so a crowd cannot fill the channel.</summary>
    public const int MaxCuesPerTick = 32;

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
