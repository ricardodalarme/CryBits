using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Modules;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class CommonServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.SendEvent<CommandRejectedEvent>(static (in CommandRejectedEvent f, IEventViewer viewer) => f.Actor == viewer.Player && viewer.Sees(f.Actor));
    }
}
