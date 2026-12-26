using CryBits.Gameplay.Shared.Inventory;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Inventory;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class InventoryServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .SendEvent<ItemUsedEvent>(static (in ItemUsedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
