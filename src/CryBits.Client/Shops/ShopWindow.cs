using System.Globalization;
using CryBits.Client.Interface;
using CryBits.Client.Inventory;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Shops;
using CryBits.Core.Ids;

namespace CryBits.Client.Shops;

/// <summary>What the shop sells. It opens when the server says so.</summary>
public sealed class ShopWindow : ClientWindow
{
    /// <summary>The list name of the shop stock grid.</summary>
    public const string ShopGrid = ItemGridNames.Shop;

    private readonly ItemGrids _grids;
    private ClientShopSession OpenShop => Context.State<ClientShopSession>();
    private readonly CategoryFilter _filter;

    /// <summary>Creates the window.</summary>
    /// <param name="context">What every window can see.</param>
    public ShopWindow(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
        _filter = new CategoryFilter(context);
        _grids.Take(ItemGridNames.Inventory, ShopGrid, SellByDrop);
        _grids.Take(ShopGrid, ItemGridNames.Inventory, BuyByDrop);
    }

    /// <summary>Whether a shop is open. Setting it false leaves the shop; only the server opens one.</summary>
    public override bool IsOpen
    {
        get => OpenShop.Current is not null;
        set
        {
            if (!value)
            {
                OpenShop.Current = null;
            }
        }
    }

    /// <summary>The open shop, if any.</summary>
    public ContentId<ShopDefinition>? Shop
    {
        get => OpenShop.Current;
        set => OpenShop.Current = value;
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.shop"] = () => IsOpen;
        bindings.Actions["rpg.close_shop"] = () => IsOpen = false;
        bindings.Values["hud.shop_title"] = () => Context.Texts.Local("ui.hud.shop_title", "Shop");
        bindings.Values["shop.filter"] = _filter.Text;
        bindings.Lists[ShopGrid] = ShopRows;
        _grids.Declare(bindings, ShopGrid, ItemGridKind.Shop, "shop", () =>
            Context.Texts.Local("ui.shop.hint", "Click to buy. Drop bag items here to sell.")
        );
    }

    /// <inheritdoc />
    public override Action? DynamicAction(string name) =>
        name switch
        {
            "rpg.shop_filter_next" => () => _filter.Cycle(1),
            "rpg.shop_filter_prev" => () => _filter.Cycle(-1),
            _ => null,
        };

    private IReadOnlyList<ListEntry> ShopRows() =>
        OpenShop.Current is { } id && Context.Content.Definitions.Shops.TryGet(id, out var shop)
            ?
            [
                .. shop.Items.Select(stock =>
                {
                    var price = stock.BuyPrice.ToString(CultureInfo.InvariantCulture);
                    var known = Context.Content.Definitions.Items.TryGet(stock.Item, out var item);
                    if (known && !_filter.Fits(item!))
                    {
                        return new ListEntry(
                            Context.Texts.Format(
                                "ui.shop.row",
                                "{0}  -  {1} gold",
                                Context.Names.Item(stock.Item),
                                price
                            ),
                            () => { },
                            new ItemSlot(
                                null,
                                price,
                                Context.Texts.Local("ui.shop.filtered", "Filtered out"),
                                IsEmpty: true
                            )
                        );
                    }

                    var at = stock;
                    return new ListEntry(
                        Context.Texts.Format("ui.shop.row", "{0}  -  {1} gold", Context.Names.Item(stock.Item), price),
                        () => BuyStock(id, at),
                        known
                            ? new ItemSlot(
                                item!.Icon,
                                price,
                                ItemText.Describe(
                                    Context,
                                    item,
                                    Context.Texts.Format("ui.shop.hint_buy", "Click to buy for {0} gold", price)
                                ),
                                ItemLooks.Rarity(Context.Content, item),
                                Accent: ItemLooks.Tint(Context.Content, item)
                            )
                            : new ItemSlot(
                                null,
                                price,
                                Context.Texts.Local("ui.item.unknown", "Unknown item"),
                                IsEmpty: true
                            )
                    );
                }),
            ]
            : [];

    private bool SellByDrop(ItemGridDrop drop)
    {
        if (
            OpenShop.Current is not { } shop
            || Context.Self?.Inventory is not { } inventory
            || !ItemGrids.TrySlot(inventory, drop.FromIndex, out var slot)
            || slot.IsEmpty
        )
        {
            return false;
        }

        return _grids.Send([ItemGridKind.Inventory, ItemGridKind.Shop], () =>
            new InventorySender(Context.Session.Commands).SellAsync(shop, slot.Item, 1)
        );
    }

    private bool BuyByDrop(ItemGridDrop drop)
    {
        if (
            OpenShop.Current is not { } id
            || !Context.Content.Definitions.Shops.TryGet(id, out var shop)
            || drop.FromIndex < 0
            || drop.FromIndex >= shop.Items.Length
            || drop.ToIndex < 0
            || Context.Self?.Inventory is not { } inventory
            || drop.ToIndex >= inventory.Slots.Length
        )
        {
            return false;
        }

        var item = shop.Items[drop.FromIndex].Item;
        return _grids.Send([ItemGridKind.Shop, ItemGridKind.Inventory], () =>
            new ShopSender(Context.Session.Commands).BuyAsync(id, item, 1)
        );
    }

    private bool BuyStock(ContentId<ShopDefinition> shop, ShopItem stock)
    {
        if (_grids.IsAnyWaiting())
        {
            return false;
        }

        return _grids.Send([ItemGridKind.Shop, ItemGridKind.Inventory], () =>
            new ShopSender(Context.Session.Commands).BuyAsync(shop, stock.Item, 1)
        );
    }
}
