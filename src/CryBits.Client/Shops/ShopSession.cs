using CryBits.Client.Events;
using CryBits.Client.Inventory;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>The shop the player is trading with, which both the shop and the bag need to know.</summary>
public sealed class ShopSession(ScreenContext context) : ScreenPart(context), InventoryWindow.IShop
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

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised)
        {
            case ShopOpenedRaised opened when opened.Subject == self:
                Current = opened.ShopId;
                break;
            case ShopClosedRaised when raised.Subject == self:
                Current = null;
                break;
        }
    }
}
