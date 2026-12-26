using CryBits.Client.Screens;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>The shop the player is trading with, which both the shop and the bag need to know.</summary>
public sealed class ShopSession(ScreenContext context) : ScreenPart(context)
{
    private ContentId<ShopDefinition>? _shop;

    /// <summary>The open shop, if any.</summary>
    public ContentId<ShopDefinition>? Current
    {
        get => _shop;
        set
        {
            if (_shop != value)
            {
                _shop = value;
                Context.Changed();
            }
        }
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        var self = Context.Player.Key;
        switch (raised.Kind)
        {
            case ClientEventKind.ShopOpened when raised.Subject == self:
                Current = raised.ShopId;
                break;
            case ClientEventKind.ShopClosed when raised.Subject == self:
                Current = null;
                break;
        }
    }
}
