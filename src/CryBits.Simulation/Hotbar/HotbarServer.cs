using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Hotbar;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class HotbarServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<UseHotbar, UseHotbarCommand>(static c =>
                new UseHotbarCommand(c.Actor, c.Sequence, c.Command.HotbarSlot))
            .ReceiveCommand<BindHotbar, BindHotbarCommand>(static c =>
                new BindHotbarCommand(c.Actor, c.Sequence, c.Command.HotbarSlot, c.Command.InventorySlot));
    }
}
