using CryBits.Client.Commands;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Shops;

namespace CryBits.Client.Shops;

/// <summary>Buys from and sells to a shop.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class ShopSender(IClientCommandConnection connection)
{
    /// <summary>Buys from a shop.</summary>
    public Task<ClientCommandResult> BuyAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new BuyItem(shop, item, amount), cancellationToken);
}
