using CryBits.Client.Inventory;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>The shop the player is trading with, which both the shop and the bag need to know.</summary>
public sealed class ClientShopSession(ScreenContext context) : ScreenPart(context), InventoryWindow.IShop
{
    /// <summary>The open shop, if any.</summary>
    public ContentId<ShopDefinition>? Current
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                Context.Changed();
            }
        }
    }

    internal void Read(ShopOpenedRaised opened)
    {
        if (opened.Subject == Context.Player.Key)
        {
            Current = opened.ShopId;
        }
    }

    internal void Read(ShopClosedRaised closed)
    {
        if (closed.Subject == Context.Player.Key)
        {
            Current = null;
        }
    }
}
