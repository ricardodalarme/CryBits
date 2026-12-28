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
        server.SendEvent(
            static (in GatheredEvent f, IEventViewer viewer) => f.Entity == viewer.Player && viewer.Sees(f.Entity)
        );
    }
}
