using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Client.Social;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Trade;

/// <summary>The trade window: invite, offers from both sides, confirm and cancel. What it shows is <see cref="ClientTradeState"/>.</summary>
public sealed class TradeWindow(ScreenContext context) : ClientWindow(context)
{
    private PlayerNames Names => Context.State<PlayerNames>();

    private ClientTradeState Trade => Context.State<ClientTradeState>();

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => Trade.IsOpen;
        set => Trade.IsOpen = value;
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Trade;

    /// <inheritdoc />
    public override bool ShowsNearbyPlayers => true;

    /// <summary>The list name of the local player's bag in the trade window.</summary>
    public const string TradeInventoryList = "trade.inventory";

    /// <summary>The list name of the local player's offers.</summary>
    public const string TradeYourOffersList = "trade.your_offers";

    /// <summary>The list name of the other player's offers.</summary>
    public const string TradeTheirOffersList = "trade.their_offers";

    /// <summary>The list name of nearby players the player can invite to trade.</summary>
    public const string TradeNearbyList = "trade.nearby";

    /// <inheritdoc />
    public override void ReadOpenKeys(ScreenKeys keys)
    {
        if (keys.Pressed(Keys.Up) || keys.PadPressed(Buttons.DPadUp))
        {
            Trade.MoveSelection(-1);
        }
        else if (keys.Pressed(Keys.Down) || keys.PadPressed(Buttons.DPadDown))
        {
            Trade.MoveSelection(1);
        }
        else if (
            (keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Space) || keys.PadPressed(Buttons.A))
            && Trade.Partner.IsEmpty
            && !Trade.Selected.IsEmpty
        )
        {
            Trade.Invite(Trade.Selected);
        }
    }

    private List<ListEntry> TradeNearbyRows()
    {
        var rows = new List<ListEntry>();
        var players = Names.Nearby();
        foreach (var key in players)
        {
            var at = key;
            Names.Remember(key);
            var marker = key == Trade.Selected ? "> " : "  ";
            var health = Context.World.TryGet(key, out var entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Context.Texts.Local("ui.party.health_unknown", "HP --");
            rows.Add(
                new ListEntry(string.Create(CultureInfo.InvariantCulture, $"{marker}{Names.Name(key)}  {health}"), () =>
                    Trade.Select(at)
                )
            );
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }

    private List<ListEntry> TradeInventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Context.Self?.Inventory is not { } inventory)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
            return rows;
        }

        for (var index = 0; index < inventory.Slots.Length; index++)
        {
            var stack = inventory[index];
            if (stack.IsEmpty)
            {
                continue;
            }

            var at = index;
            var offered = Trade.Offers.Any(offer => offer.InventorySlot == at);
            var marker = offered ? Context.Texts.Local("ui.trade.offered_mark", "[offered] ") : string.Empty;
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"{marker}{at + 1}. {Context.Names.Item(stack.Item)} x{stack.Amount}"
            );
            rows.Add(
                new ListEntry(
                    text,
                    () => Trade.Offer(at),
                    TradeSlot(
                        stack.Item,
                        offered ? $"*{stack.Amount}"
                            : stack.Amount > 1 ? $"{stack.Amount}"
                            : string.Empty,
                        text
                    )
                )
            );
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
        }

        return rows;
    }

    private List<ListEntry> TradeYourOfferRows()
    {
        var rows = new List<ListEntry>(Trade.Offers.Count);
        foreach (var offer in Trade.Offers)
        {
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"Slot {offer.InventorySlot + 1}: {Context.Names.Item(offer.Item)} x{offer.Amount}"
            );
            rows.Add(
                new ListEntry(
                    text,
                    () => { },
                    TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)
                )
            );
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.no_offers_yet", "No offers yet."), () => { }));
        }

        return rows;
    }

    private List<ListEntry> TradeTheirOfferRows()
    {
        var rows = new List<ListEntry>(Trade.PartnerOffers.Count);
        foreach (var offer in Trade.PartnerOffers)
        {
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"Slot {offer.InventorySlot + 1}: {Context.Names.Item(offer.Item)} x{offer.Amount}"
            );
            rows.Add(
                new ListEntry(
                    text,
                    () => { },
                    TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)
                )
            );
        }

        if (rows.Count == 0)
        {
            rows.Add(
                new ListEntry(
                    Context.Texts.Local("ui.trade.waiting_other_offer", "Waiting for the other player's offers..."),
                    () => { }
                )
            );
        }

        return rows;
    }

    // A square for one traded stack; an item the client does not know stays a text row.
    private ItemSlot? TradeSlot(ContentId<ItemDefinition> item, string badge, string tooltip) =>
        Context.Content.Definitions.Items.TryGet(item, out var definition)
            ? new ItemSlot(
                definition.Icon,
                badge,
                tooltip,
                ItemLooks.Rarity(Context.Content, definition),
                Accent: ItemLooks.Tint(Context.Content, definition)
            )
            : null;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.trade_button"] = () => Context.Texts.Local("ui.hud.trade_button", "Trade (T)");
        bindings.Flags["window.trade"] = () => IsOpen;
        bindings.Flags["trade.waiting"] = () => Trade.Waiting;
        bindings.Values["trade.title"] = () => Context.Texts.Local("ui.trade.title", "Trade");
        bindings.Values["trade.status"] = () => Trade.Summary;
        bindings.Values["trade.nearby_title"] = () => Context.Texts.Local("ui.trade.nearby_title", "Nearby players");
        bindings.Values["trade.bag_title"] = () => Context.Texts.Local("ui.trade.bag_title", "Your bag");
        bindings.Values["trade.your_title"] = () => Context.Texts.Local("ui.trade.your_title", "Your offer");
        bindings.Values["trade.their_title"] = () => Context.Texts.Local("ui.trade.their_title", "Their offer");
        bindings.Lists[TradeNearbyList] = TradeNearbyRows;
        bindings.Lists[TradeInventoryList] = TradeInventoryRows;
        bindings.Lists[TradeYourOffersList] = TradeYourOfferRows;
        bindings.Lists[TradeTheirOffersList] = TradeTheirOfferRows;
        bindings.Actions["rpg.toggle_trade"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_trade"] = () => IsOpen = false;
        bindings.Actions["rpg.trade_invite"] = () => _ = Trade.InviteSelected();
        bindings.Actions["rpg.trade_confirm"] = () => _ = Trade.Confirm();
        bindings.Actions["rpg.trade_cancel"] = () => _ = Trade.Cancel();
    }
}
