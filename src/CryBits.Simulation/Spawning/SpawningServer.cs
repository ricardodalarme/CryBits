using CryBits.Contracts.Modules;
using CryBits.Contracts.Spawning;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Spawning;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class SpawningServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<EntityRespawnedEvent>(static (in EntityRespawnedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
