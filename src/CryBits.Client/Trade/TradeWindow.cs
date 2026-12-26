using CryBits.Client.Inventory;
using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Input;
using System.Globalization;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Trade;

/// <summary>One item stack the local player offered in the open trade.</summary>
/// <param name="InventorySlot">The zero-based bag slot it came from.</param>
/// <param name="Item">The offered item definition.</param>
/// <param name="Amount">The number of items offered.</param>
public sealed record TradeOfferLine(int InventorySlot, ContentId<ItemDefinition> Item, int Amount);

/// <summary>The trade window: invite, offers from both sides, confirm and cancel.</summary>
public sealed class TradeWindow(ScreenContext context) : ClientWindow(context)
{
    private readonly PlayerNames _names = PlayerNames.Of(context);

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

    private enum TradePending : byte
    {
        None,
        Invite,
        Offer,
        Confirm,
        Cancel,
    }

    private readonly List<TradeOfferLine> _tradeOffers = [];
    private readonly List<TradeOfferLine> _tradePartnerOffers = [];
    private EntityKey _tradePartner;
    private EntityKey _tradeSelected;
    private (int Slot, ContentId<ItemDefinition> Item, int Amount)? _tradePendingOffer;
    private int _tradeUnconfirmedOfferIndex = -1;
    private bool _tradeWaiting;
    private bool _tradeInviteUnconfirmed;
    private bool _tradeConfirmed;
    private bool _tradePartnerConfirmed;
    private int _tradeVersion;
    private long _tradeSince;
    private string _tradeMessage = string.Empty;

    /// <summary>Whether a trade request is in flight or the local player already confirmed.</summary>
    public bool TradeWaiting => _tradeWaiting || _tradeConfirmed;

    /// <summary>The other participant's durable identity, or <see cref="EntityKey.Empty"/> when no trade is open.</summary>
    public EntityKey TradePartner => _tradePartner;

    /// <summary>The nearby player selected for a trade invite, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey SelectedTradePlayer => _tradeSelected;

    /// <summary>The local player's offered stacks in offer order.</summary>
    public IReadOnlyList<TradeOfferLine> TradeOffers => [.. _tradeOffers];

    /// <summary>The other participant's offered stacks in offer order.</summary>
    public IReadOnlyList<TradeOfferLine> TradePartnerOffers => [.. _tradePartnerOffers];

    /// <summary>The offer version the last visible trade update named.</summary>
    public int TradeVersion => _tradeVersion;

    /// <summary>Whether the local player confirmed the current offer version.</summary>
    public bool TradeOwnConfirmed => _tradeConfirmed;

    /// <summary>Whether the other participant confirmed the current offer version.</summary>
    public bool TradePartnerConfirmed => _tradePartnerConfirmed;

    /// <summary>The readable status line of the trade window.</summary>
    public string TradeSummary => TradeStatus();

    /// <summary>Selects one nearby player as the trade invite target.</summary>
    /// <param name="player">The nearby player's durable identity.</param>
    /// <returns><see langword="true"/> when the player is another player currently in the replica.</returns>
    public bool SelectTradePlayer(EntityKey player)
    {
        if (player.IsEmpty || player == Context.Player.Key || !_names.IsNearby(player))
        {
            return false;
        }

        _tradeSelected = player;
        _names.Remember(player);
        _tradeMessage = string.Empty;
        Context.Changed();
        return true;
    }

    /// <summary>Moves the selected nearby trade target up or down through the sorted nearby player list.</summary>
    /// <param name="delta">The direction to move (negative for previous, positive for next).</param>
    /// <returns><see langword="true"/> when a nearby player is selected.</returns>
    public bool MoveTradePlayerSelection(int delta)
    {
        List<EntityKey> players = _names.Nearby();
        if (players.Count == 0)
        {
            return false;
        }

        int current = players.IndexOf(_tradeSelected);
        int next = current < 0
            ? (delta < 0 ? players.Count - 1 : 0)
            : ((current + delta) % players.Count + players.Count) % players.Count;
        return SelectTradePlayer(players[next]);
    }

    /// <summary>Invites a nearby player to trade.</summary>
    /// <param name="target">The nearby player to trade with.</param>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool InviteToTrade(EntityKey target)
    {
        if (_tradeWaiting || _tradeConfirmed)
        {
            return false;
        }

        if (target.IsEmpty || target == Context.Player.Key || !_names.IsNearby(target))
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_target", "Choose a nearby player first.");
            return false;
        }

        // The server refuses a second trade, and treating its refusal as this one failing would close the
        // open trade on screen.
        if (!_tradePartner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.busy", "Finish or cancel the current trade first.");
            return false;
        }

        _tradeSelected = target;
        _tradePartner = target;
        _names.Remember(target);
        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Context.Texts.Format("ui.trade.inviting", "Inviting {0} to trade...", _names.Name(target));
        _ = Context.Requests.Run(() => CompleteTradeCommandAsync(
            TradePending.Invite,
            target,
            () => Context.Session.Commands.TradeInviteAsync(target)));
        return true;
    }

    /// <summary>Offers the whole stack of one bag slot in the open trade.</summary>
    /// <param name="inventorySlot">The zero-based bag slot.</param>
    /// <returns><see langword="true"/> when the offer request was started.</returns>
    public bool OfferItem(int inventorySlot) =>
        OfferItem(inventorySlot, Context.Self?.Inventory is { } inventory
            && inventorySlot >= 0
            && inventorySlot < inventory.Slots.Length
            && !inventory[inventorySlot].IsEmpty
                ? inventory[inventorySlot].Amount
                : 0);

    /// <summary>Offers part of one bag stack in the open trade.</summary>
    /// <param name="inventorySlot">The zero-based bag slot.</param>
    /// <param name="amount">The number of items to offer.</param>
    /// <returns><see langword="true"/> when the offer request was started.</returns>
    public bool OfferItem(int inventorySlot, int amount)
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (_tradePartner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (Context.Self?.Inventory is not { } inventory
            || inventorySlot < 0
            || inventorySlot >= inventory.Slots.Length)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.bad_slot", "That bag slot is not there.");
            return false;
        }

        InventorySlotView stack = inventory[inventorySlot];
        if (stack.IsEmpty || amount <= 0 || amount > stack.Amount)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.bad_amount", "There is not enough to offer.");
            return false;
        }

        if (_tradeOffers.Exists(offer => offer.InventorySlot == inventorySlot))
        {
            _tradeMessage = Context.Texts.Local("ui.trade.already_offered", "That bag slot is already offered.");
            return false;
        }

        var pending = (inventorySlot, stack.Item, amount);
        _tradePendingOffer = pending;
        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeConfirmed = false;
        _tradeMessage = Context.Texts.Format(
            "ui.trade.offering",
            "Offering {0} x{1}...",
            Context.Names.Item(stack.Item),
            amount);
        EntityKey target = _tradePartner;
        _ = Context.Requests.Run(() => CompleteTradeCommandAsync(
            TradePending.Offer,
            target,
            () => Context.Session.Commands.TradeOfferAsync(target, inventorySlot, amount)));
        return true;
    }

    /// <summary>Confirms the local player's side of the open trade.</summary>
    /// <returns><see langword="true"/> when the confirm request was started.</returns>
    public bool ConfirmTrade()
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (_tradePartner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (_tradeConfirmed)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.already_confirmed", "You already confirmed. Waiting for the other player.");
            return true;
        }

        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Context.Texts.Local("ui.trade.confirming", "Confirming...");
        EntityKey target = _tradePartner;
        int offerVersion = _tradeVersion;
        _ = Context.Requests.Run(() => CompleteTradeCommandAsync(
            TradePending.Confirm,
            target,
            () => Context.Session.Commands.TradeConfirmAsync(target, offerVersion)));
        return true;
    }

    /// <summary>Cancels the open trade, releasing every reservation on the server.</summary>
    /// <returns><see langword="true"/> when the cancel request was started or the empty trade was cleared.</returns>
    public bool CancelTrade()
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (_tradePartner.IsEmpty)
        {
            if (_tradeOffers.Count == 0 && !_tradeConfirmed)
            {
                _tradeMessage = Context.Texts.Local("ui.trade.no_partner", "Invite someone to trade first.");
                return false;
            }

            ClearTradeState(Context.Texts.Local("ui.trade.cancelled", "Trade cancelled."));
            return true;
        }

        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Context.Texts.Local("ui.trade.cancelling", "Cancelling the trade...");
        EntityKey target = _tradePartner;
        _ = Context.Requests.Run(() => CompleteTradeCommandAsync(
            TradePending.Cancel,
            target,
            () => Context.Session.Commands.TradeCancelAsync(target)));
        return true;
    }

    /// <inheritdoc />
    public override void ReadOpenKeys(ScreenKeys keys)
    {
        if (keys.Pressed(Keys.Up) || keys.PadPressed(Buttons.DPadUp))
        {
            MoveTradePlayerSelection(-1);
        }
        else if (keys.Pressed(Keys.Down) || keys.PadPressed(Buttons.DPadDown))
        {
            MoveTradePlayerSelection(1);
        }
        else if ((keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Space) || keys.PadPressed(Buttons.A))
            && TradePartner.IsEmpty
            && !SelectedTradePlayer.IsEmpty)
        {
            InviteToTrade(SelectedTradePlayer);
        }
    }

    private async Task CompleteTradeCommandAsync(
        TradePending pending,
        EntityKey target,
        Func<Task<ClientCommandResult>> request)
    {
        ClientCommandResult result;
        try
        {
            result = await request();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            _tradeWaiting = false;
            _tradePendingOffer = null;
            if (pending == TradePending.Invite)
            {
                _tradePartner = EntityKey.Empty;
            }

            _tradeMessage = Context.Texts.Friendly(result.Error!);
            Context.Log.Add(_tradeMessage);
            return;
        }

        _tradeWaiting = false;
        switch (pending)
        {
            case TradePending.Invite:
                _tradeInviteUnconfirmed = true;
                _tradeMessage = Context.Texts.Format(
                    "ui.trade.invite_sent",
                    "Invite sent to {0}. Waiting for an answer.",
                    _names.Name(target));
                break;

            case TradePending.Offer:
                if (_tradePendingOffer is { } offer)
                {
                    _tradeOffers.Add(new TradeOfferLine(offer.Slot, offer.Item, offer.Amount));
                    _tradeUnconfirmedOfferIndex = _tradeOffers.Count - 1;
                    _tradeInviteUnconfirmed = false;
                    _tradeMessage = Context.Texts.Format(
                        "ui.trade.offer_sent",
                        "Offered {0} x{1}.",
                        Context.Names.Item(offer.Item),
                        offer.Amount);
                }

                _tradePendingOffer = null;
                break;

            case TradePending.Confirm:
                _tradeConfirmed = true;
                _tradeInviteUnconfirmed = false;
                _tradeMessage = Context.Texts.Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player.");
                break;

            case TradePending.Cancel:
                ClearTradeState(Context.Texts.Local("ui.trade.cancelled", "Trade cancelled."));
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        switch (raised.Kind)
        {
            case ClientEventKind.Trade:
                RecordTrade(raised);
                break;
            case ClientEventKind.TradeUpdated:
                RecordTradeUpdate(raised);
                break;
            case ClientEventKind.ReplicaReset:
                ResetTradeOnZoneChange();
                break;
        }
    }

    private void RecordTradeUpdate(in ClientEvent raised)
    {
        var change = (TradeChangeKind)raised.Detail;
        EntityKey self = Context.Player.Key;
        if (self.IsEmpty)
        {
            return;
        }

        // An offer or confirmation for a trade the window already closed (for example a late update
        // racing a commit) must not reopen it, restore stale offers, or leave the waiting flag stuck.
        if (change is TradeChangeKind.OfferChanged or TradeChangeKind.Confirmed && _tradePartner.IsEmpty)
        {
            return;
        }

        EntityKey partner = raised.Target;
        if (!partner.IsEmpty)
        {
            _tradePartner = partner;
            _names.Remember(partner);
        }

        _tradeVersion = raised.Amount;
        _tradeConfirmed = raised.OwnConfirmed;
        _tradePartnerConfirmed = raised.PartnerConfirmed;
        _tradeOffers.Clear();
        foreach (ClientTradeOffer offer in raised.OwnOffers)
        {
            _tradeOffers.Add(new TradeOfferLine(offer.InventorySlot, offer.Item, offer.Amount));
        }

        _tradePartnerOffers.Clear();
        foreach (ClientTradeOffer offer in raised.PartnerOffers)
        {
            _tradePartnerOffers.Add(new TradeOfferLine(offer.InventorySlot, offer.Item, offer.Amount));
        }

        bool invitedByMe = _tradeInviteUnconfirmed;
        _tradeWaiting = false;
        _tradeInviteUnconfirmed = false;
        _tradePendingOffer = null;
        _tradeUnconfirmedOfferIndex = -1;

        switch (change)
        {
            case TradeChangeKind.Invited:
                IsOpen = true;
                _tradeMessage = _tradePartner.IsEmpty
                    ? Context.Texts.Local("ui.trade.invited_unknown", "A trade invitation arrived.")
                    : invitedByMe
                        ? Context.Texts.Format("ui.trade.invite_sent", "Invite sent to {0}. Waiting for an answer.", _names.Name(_tradePartner))
                        : Context.Texts.Format("ui.trade.invited", "{0} wants to trade. Offer items or confirm.", _names.Name(_tradePartner));
                break;

            case TradeChangeKind.OfferChanged:
                _tradeMessage = Context.Texts.Local("ui.trade.offer_updated", "Trade offers changed.");
                break;

            case TradeChangeKind.Confirmed:
                _tradeMessage = raised.OwnConfirmed
                    ? (raised.PartnerConfirmed
                        ? Context.Texts.Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                        : Context.Texts.Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player."))
                    : Context.Texts.Format("ui.trade.partner_confirmed", "{0} confirmed. Confirm to trade.", _names.Name(_tradePartner));
                break;

            case TradeChangeKind.Cancelled:
                ClearTradeState(Context.Texts.Local("ui.trade.cancelled", "Trade cancelled."));
                IsOpen = false;
                break;

            case TradeChangeKind.Expired:
                ClearTradeState(Context.Texts.Local("ui.trade.expired", "The trade expired."));
                IsOpen = false;
                break;

            default:
                ClearTradeState(Context.Texts.Local("ui.trade.closed", "The trade closed."));
                IsOpen = false;
                break;
        }
    }

    private void RecordTrade(in ClientEvent raised)
    {
        EntityKey self = Context.Player.Key;
        if (self.IsEmpty)
        {
            return;
        }

        bool involved = raised.Subject == self
            || raised.Target == self
            || (!_tradePartner.IsEmpty && (_tradePartner == raised.Subject || _tradePartner == raised.Target));
        if (!involved)
        {
            return;
        }

        EntityKey partner = raised.Subject == self ? raised.Target : raised.Subject;
        string partnerName = partner.IsEmpty ? _names.Name(_tradePartner) : _names.Name(partner);
        ClearTradeState(Context.Texts.Format("ui.trade.complete", "Trade complete with {0}.", partnerName));
        IsOpen = false;
        Context.Log.Add(_tradeMessage);
    }

    private void CompleteTradeRefusal(string message)
    {
        if (_tradeUnconfirmedOfferIndex >= 0 && _tradeUnconfirmedOfferIndex < _tradeOffers.Count)
        {
            _tradeOffers.RemoveAt(_tradeUnconfirmedOfferIndex);
        }

        if (_tradeInviteUnconfirmed && _tradeOffers.Count == 0 && !_tradeConfirmed)
        {
            _tradePartner = EntityKey.Empty;
        }

        _tradeUnconfirmedOfferIndex = -1;
        _tradeInviteUnconfirmed = false;
        _tradeWaiting = false;
        _tradeConfirmed = false;
        _tradePendingOffer = null;
        _tradeMessage = message;
    }

    /// <inheritdoc />
    public override bool OnRefused(string message)
    {
        if (!_tradeWaiting
            && !_tradeConfirmed
            && !_tradeInviteUnconfirmed
            && _tradeUnconfirmedOfferIndex < 0
            && _tradePendingOffer is null)
        {
            return false;
        }

        CompleteTradeRefusal(message);
        return true;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (!_tradeWaiting)
        {
            return;
        }

        if (Environment.TickCount64 - _tradeSince > 5000)
        {
            _tradeWaiting = false;
            _tradePendingOffer = null;
            _tradeMessage = Context.Texts.Local("ui.trade.timeout", "The server did not answer.");
        }
    }

    private void ClearTradeState(string message)
    {
        _tradeOffers.Clear();
        _tradePartnerOffers.Clear();
        _tradePartner = EntityKey.Empty;
        _tradePendingOffer = null;
        _tradeUnconfirmedOfferIndex = -1;
        _tradeInviteUnconfirmed = false;
        _tradeWaiting = false;
        _tradeConfirmed = false;
        _tradePartnerConfirmed = false;
        _tradeVersion = 0;
        _tradeMessage = message;
    }

    private void ResetTradeOnZoneChange()
    {
        ClearTradeState(string.Empty);
        IsOpen = false;
    }

    private string TradeStatus()
    {
        if (_tradeWaiting)
        {
            return _tradeMessage.Length > 0
                ? _tradeMessage
                : Context.Texts.Local("ui.trade.waiting", "Waiting for the server...");
        }

        if (_tradeMessage.Length > 0)
        {
            return _tradeMessage;
        }

        if (_tradeConfirmed)
        {
            return _tradePartnerConfirmed
                ? Context.Texts.Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                : Context.Texts.Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player.");
        }

        if (_tradePartnerConfirmed)
        {
            return Context.Texts.Format("ui.trade.partner_confirmed", "{0} confirmed. Confirm to trade.", _names.Name(_tradePartner));
        }

        if (_tradePartner.IsEmpty)
        {
            return Context.Texts.Local("ui.trade.hint_none", "Choose a nearby player and press Invite.");
        }

        return Context.Texts.Format(
            "ui.trade.hint_partner",
            "Trading with {0}. Click bag items to offer, then Confirm.",
            _names.Name(_tradePartner));
    }

    private IReadOnlyList<ListEntry> TradeNearbyRows()
    {
        var rows = new List<ListEntry>();
        List<EntityKey> players = _names.Nearby();
        foreach (EntityKey key in players)
        {
            EntityKey at = key;
            _names.Remember(key);
            string marker = key == _tradeSelected ? "> " : "  ";
            string health = Context.World.TryGet(key, out ReplicaEntity? entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Context.Texts.Local("ui.party.health_unknown", "HP --");
            rows.Add(new ListEntry(
                string.Create(CultureInfo.InvariantCulture, $"{marker}{_names.Name(key)}  {health}"),
                () => SelectTradePlayer(at)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }


    private IReadOnlyList<ListEntry> TradeInventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Context.Self?.Inventory is not { } inventory)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
            return rows;
        }

        for (var index = 0; index < inventory.Slots.Length; index++)
        {
            InventorySlotView stack = inventory[index];
            if (stack.IsEmpty)
            {
                continue;
            }

            var at = index;
            bool offered = _tradeOffers.Exists(offer => offer.InventorySlot == at);
            string marker = offered ? Context.Texts.Local("ui.trade.offered_mark", "[offered] ") : string.Empty;
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"{marker}{at + 1}. {Context.Names.Item(stack.Item)} x{stack.Amount}");
            rows.Add(new ListEntry(
                text,
                () => OfferItem(at),
                TradeSlot(stack.Item, offered ? $"*{stack.Amount}" : stack.Amount > 1 ? $"{stack.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> TradeYourOfferRows()
    {
        var rows = new List<ListEntry>(_tradeOffers.Count);
        foreach (TradeOfferLine offer in _tradeOffers)
        {
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"Slot {offer.InventorySlot + 1}: {Context.Names.Item(offer.Item)} x{offer.Amount}");
            rows.Add(new ListEntry(
                text,
                () => { },
                TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.trade.no_offers_yet", "No offers yet."), () => { }));
        }

        return rows;
    }

    private IReadOnlyList<ListEntry> TradeTheirOfferRows()
    {
        var rows = new List<ListEntry>(_tradePartnerOffers.Count);
        foreach (TradeOfferLine offer in _tradePartnerOffers)
        {
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"Slot {offer.InventorySlot + 1}: {Context.Names.Item(offer.Item)} x{offer.Amount}");
            rows.Add(new ListEntry(
                text,
                () => { },
                TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(
                Context.Texts.Local("ui.trade.waiting_other_offer", "Waiting for the other player's offers..."),
                () => { }));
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
                Accent: ItemLooks.Tint(Context.Content, definition))
            : null;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Values["hud.trade_button"] = () => Context.Texts.Local("ui.hud.trade_button", "Trade (T)");
        b.Flags["window.trade"] = () => IsOpen;
        b.Flags["trade.waiting"] = () => TradeWaiting;
        b.Values["trade.title"] = () => Context.Texts.Local("ui.trade.title", "Trade");
        b.Values["trade.status"] = TradeStatus;
        b.Values["trade.nearby_title"] = () => Context.Texts.Local("ui.trade.nearby_title", "Nearby players");
        b.Values["trade.bag_title"] = () => Context.Texts.Local("ui.trade.bag_title", "Your bag");
        b.Values["trade.your_title"] = () => Context.Texts.Local("ui.trade.your_title", "Your offer");
        b.Values["trade.their_title"] = () => Context.Texts.Local("ui.trade.their_title", "Their offer");
        b.Lists[TradeNearbyList] = TradeNearbyRows;
        b.Lists[TradeInventoryList] = TradeInventoryRows;
        b.Lists[TradeYourOffersList] = TradeYourOfferRows;
        b.Lists[TradeTheirOffersList] = TradeTheirOfferRows;
        b.Actions["rpg.toggle_trade"] = () => IsOpen = !IsOpen;
        b.Actions["rpg.close_trade"] = () => IsOpen = false;
        b.Actions["rpg.trade_invite"] = () =>
        {
            if (_tradeWaiting || _tradeConfirmed)
            {
                return;
            }

            if (_tradeSelected.IsEmpty)
            {
                _tradeMessage = Context.Texts.Local("ui.trade.no_target", "Choose a nearby player first.");
                return;
            }

            InviteToTrade(_tradeSelected);
        };
        b.Actions["rpg.trade_confirm"] = () =>
        {
            _ = ConfirmTrade();
        };
        b.Actions["rpg.trade_cancel"] = () =>
        {
            _ = CancelTrade();
        };
    }
}
