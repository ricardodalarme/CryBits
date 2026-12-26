using CryBits.Gameplay.Shared.Equipment;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Equipment;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class EquipmentServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<EquipItem, EquipCommand>(static c =>
                new EquipCommand(c.Actor, c.Sequence, c.Command.InventorySlot))
            .ReceiveCommand<UnequipItem, UnequipCommand>(Unequip)
            .SendEvent<ItemEquippedEvent>(static (in ItemEquippedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent<ItemUnequippedEvent>(static (in ItemUnequippedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }

    private static UnequipCommand Unequip(PlayerCommand<UnequipItem> c) =>
        c.Command.SlotIndex == UnequipCommand.NoSlotIndex
            ? new UnequipCommand(c.Actor, c.Sequence, c.Command.Slot)
            : new UnequipCommand(c.Actor, c.Sequence, c.Command.SlotIndex);
}
