using CryBits.Gameplay.Shared.Statuses;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Statuses;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class StatusesServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<CancelStatus, CancelStatusCommand>(static c =>
                new CancelStatusCommand(c.Actor, c.Sequence, c.Command.Status));
    }
}
