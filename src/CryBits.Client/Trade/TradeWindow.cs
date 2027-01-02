using System.Globalization;
using CryBits.Client.Combat;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Client.Trade;

/// <summary>The trade window: offers from both sides, confirm and cancel. What it shows is <see cref="ClientTradeState"/>.</summary>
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

    /// <summary>Closing the window cancels the trade: nothing would open it again.</summary>
    public override void Close()
    {
        if (Trade.Partner.IsEmpty)
        {
            IsOpen = false;
        }
        else
        {
            _ = Trade.Cancel();
        }
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <summary>The list name of the local player's bag in the trade window.</summary>
    public const string TradeInventoryList = "trade.inventory";

    /// <summary>The list name of the local player's offers.</summary>
    public const string TradeYourOffersList = "trade.your_offers";

    /// <summary>The list name of the other player's offers.</summary>
    public const string TradeTheirOffersList = "trade.their_offers";

    /// <inheritdoc />
    public override IEnumerable<ListEntry> PlayerActions(EntityKey player) =>
        player == Trade.Partner && !Trade.Accepted && !Trade.IsAsked
            ?
            [
                new ListEntry(Context.Texts.Local("ui.trade.cancel_invite", "Cancel trade invite"), () =>
                    _ = Trade.Cancel()
                ),
            ]
            : [new ListEntry(Context.Texts.Local("ui.trade.action", "Trade"), () => Trade.Invite(player))];

    /// <inheritdoc />
    public override bool ReadChatCommand(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        var command = space < 0 ? line : line[..space];
        if (!command.Equals("/trade", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = space < 0 ? string.Empty : line[space..].Trim();
        var player = Names
            .Nearby()
            .FirstOrDefault(key => Names.Name(key).Equals(name, StringComparison.OrdinalIgnoreCase), EntityKey.Empty);
        if (player.IsEmpty)
        {
            Trade.Tell(
                name.Length == 0
                    ? Context.Texts.Local("ui.trade.command_usage", "Write /trade and the player's name.")
                    : Context.Texts.Format("ui.trade.not_found", "You do not see a player called {0}.", name)
            );
        }
        else
        {
            Trade.Invite(player);
        }

        return true;
    }

    /// <inheritdoc />
    public override void ReadWorldKeys(ScreenKeys keys)
    {
        // A waiting invite owns the key: the request window answers it.
        if (!keys.WasPressed(InputAction.Trade) || Trade.IsAsked)
        {
            return;
        }

        if (Context.State<PlayerTarget>().Entity is { Kind: EntityKind.Player } target)
        {
            Trade.Invite(target.Key);
        }
        else
        {
            Trade.Tell(Context.Texts.Local("ui.trade.pick_first", "Right-click a player, or write /trade name."));
        }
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
        bindings.Flags["window.trade"] = () => IsOpen;
        bindings.Flags["trade.waiting"] = () => Trade.Waiting;
        bindings.Values["trade.title"] = () => Context.Texts.Local("ui.trade.title", "Trade");
        bindings.Values["trade.status"] = () => Trade.Summary;
        bindings.Values["trade.bag_title"] = () => Context.Texts.Local("ui.trade.bag_title", "Your bag");
        bindings.Values["trade.your_title"] = () => Context.Texts.Local("ui.trade.your_title", "Your offer");
        bindings.Values["trade.their_title"] = () => Context.Texts.Local("ui.trade.their_title", "Their offer");
        bindings.Lists[TradeInventoryList] = TradeInventoryRows;
        bindings.Lists[TradeYourOffersList] = TradeYourOfferRows;
        bindings.Lists[TradeTheirOffersList] = TradeTheirOfferRows;
        bindings.Actions["rpg.close_trade"] = Close;
        bindings.Actions["rpg.trade_confirm"] = () => _ = Trade.Confirm();
        bindings.Actions["rpg.trade_cancel"] = () => _ = Trade.Cancel();
    }
}
