using CryBits.Gameplay.Server.Formulas;
using CryBits.Gameplay.Server.History;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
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
            .AddSystem(services => new InventorySystem(
                ZoneServiceLookup.Require<IInventoryReservationQuery>(services),
                ZoneServiceLookup.Optional<IItemHistoryJournal>(services),
                ZoneServiceLookup.Optional<VariableStore>(services),
                ZoneServiceLookup.Require<PartyRegistry>(services),
                ZoneServiceLookup.Optional<IGameDay>(services)
            ))
            .SendEvent(static (in ItemUsedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }
}
