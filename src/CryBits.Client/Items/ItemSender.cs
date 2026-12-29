using CryBits.Client.Commands;
using CryBits.Content.Definitions.Items;
using CryBits.Gameplay.Shared.Equipment;

namespace CryBits.Client.Items;

/// <summary>Sends equipment changes for inventory and equipment slots.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class ItemSender(IClientCommandConnection connection)
{
    /// <summary>Equips the item of one inventory slot.</summary>
    public Task<ClientCommandResult> EquipAsync(int slot, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new EquipItem(slot), cancellationToken);

    /// <summary>Takes off the item of one equipment slot.</summary>
    public Task<ClientCommandResult> UnequipAsync(EquipmentSlot slot, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new UnequipItem(slot, UnequipItem.NoSlotIndex), cancellationToken);

    /// <summary>Takes off the item of one absolute equipment slot index, including content-defined slots.</summary>
    public Task<ClientCommandResult> UnequipSlotAsync(int slotIndex, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new UnequipItem(EquipmentSlot.Weapon, slotIndex), cancellationToken);
}
