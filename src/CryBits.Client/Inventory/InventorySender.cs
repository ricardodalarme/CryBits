using CryBits.Client.Commands;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Shops;

namespace CryBits.Client.Inventory;

/// <summary>Sends item pick-up, drop, use, move and equipment requests.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class InventorySender(IClientCommandConnection connection)
{
    /// <summary>Picks up an item lying on the ground.</summary>
    public Task<ClientCommandResult> PickUpAsync(EntityKey groundItem, CancellationToken cancellationToken = default) =>
        connection.SendTargetAsync(groundItem, static handle => new PickUpItem(handle), cancellationToken);

    /// <summary>Drops items from one inventory slot onto the ground.</summary>
    public Task<ClientCommandResult> DropItemAsync(
        int slot,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new DropItem(slot, amount), cancellationToken);

    /// <summary>Uses the item of one inventory slot.</summary>
    public Task<ClientCommandResult> UseItemAsync(int slot, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new UseItem(slot), cancellationToken);

    /// <summary>Moves, merges, swaps, or splits inventory stacks.</summary>
    public Task<ClientCommandResult> MoveItemAsync(
        int from,
        int to,
        int amount,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new MoveItem(from, to, amount), cancellationToken);

    /// <summary>Sells to a shop.</summary>
    public Task<ClientCommandResult> SellAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new SellItem(shop, item, amount), cancellationToken);
}
