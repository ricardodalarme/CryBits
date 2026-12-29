using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Summons;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Summons;

/// <summary>The server part of the summon wire: only an observer who sees the summon is told about it.</summary>
public sealed class SummonsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddSystem<SummonSystem>()
            .SendEvent<SummonSpawnedEvent, SummonSpawnedEvent>(ShowSpawn)
            .SendEvent<SummonEndedEvent, SummonEndedEvent>(ShowEnded);
    }

    private static bool ShowSpawn(in SummonSpawnedEvent fact, IEventViewer viewer, out SummonSpawnedEvent shown)
    {
        shown = fact with { Owner = viewer.Sees(fact.Owner) ? fact.Owner : EntityHandle.None };
        return viewer.Sees(fact.Summon);
    }

    private static bool ShowEnded(in SummonEndedEvent fact, IEventViewer viewer, out SummonEndedEvent shown)
    {
        shown = fact with { Owner = viewer.Sees(fact.Owner) ? fact.Owner : EntityHandle.None };
        return viewer.Sees(fact.Summon);
    }
}
