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
            .View<EquipmentState>(VisibleEquipment)
            .ReceiveCommand<EquipItem, EquipCommand>(static c =>
                new EquipCommand(c.Actor, c.Sequence, c.Command.InventorySlot))
            .ReceiveCommand<UnequipItem, UnequipCommand>(Unequip)
            .SendEvent<ItemEquippedEvent>(static (in ItemEquippedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity))
            .SendEvent<ItemUnequippedEvent>(static (in ItemUnequippedEvent f, IEventViewer viewer) => viewer.Sees(f.Entity));
    }

    // Other players learn only of the items that change the look. Every other slot is sent empty.
    private static EquipmentState? VisibleEquipment(in ViewContext context)
    {
        if (!context.Zone.World.Has<EquipmentState>(context.Entity))
        {
            return null;
        }

        var visible = context.Zone.World.Read<EquipmentState>(context.Entity);
        for (var index = 0; !context.IsOwner && index < EquipmentState.Capacity; index++)
        {
            var stack = visible.Get(index);
            if (!context.Zone.Content.Definitions.Items.TryGet(stack.Item, out var item) || item.Appearance is null)
            {
                visible = visible.With(index, default);
            }
        }

        return visible;
    }

    private static UnequipCommand Unequip(PlayerCommand<UnequipItem> c) =>
        c.Command.SlotIndex == UnequipCommand.NoSlotIndex
            ? new UnequipCommand(c.Actor, c.Sequence, c.Command.Slot)
            : new UnequipCommand(c.Actor, c.Sequence, c.Command.SlotIndex);
}
