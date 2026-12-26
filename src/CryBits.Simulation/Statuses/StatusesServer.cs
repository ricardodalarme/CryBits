using CryBits.Contracts.Modules;
using CryBits.Contracts.Statuses;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Statuses;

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
