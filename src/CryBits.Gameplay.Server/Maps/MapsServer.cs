using CryBits.Gameplay.Shared.Maps;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Maps;

/// <summary>The server part of this feature's wire: who is told the map marks and explored chunks.</summary>
public sealed class MapsServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent(static (in MapMarks f, IEventViewer viewer) => true)
            .SendEvent(static (in MapExplored f, IEventViewer viewer) => true);
    }
}
