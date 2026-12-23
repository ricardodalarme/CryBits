using CryBits.Contracts.Events;
using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>One item stack the local player offered in the open trade.</summary>
/// <param name="InventorySlot">The zero-based bag slot it came from.</param>
/// <param name="Item">The offered item definition.</param>
/// <param name="Amount">The number of items offered.</param>
public sealed record TradeOfferLine(int InventorySlot, ContentId<ItemDefinition> Item, int Amount);

/// <summary>The trade window: invite, offers from both sides, confirm and cancel.</summary>
public sealed partial class ClientScreens
{
    private bool _tradeOpen;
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

    /// <summary>Whether the trade window is open.</summary>
    public bool TradeOpen
    {
        get => _tradeOpen;
        set
        {
            if (_tradeOpen != value)
            {
                _tradeOpen = value;
                Bindings.Changed();
            }
        }
    }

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
        if (player.IsEmpty || player == _player.Key || !IsNearbyPlayer(player))
        {
            return false;
        }

        _tradeSelected = player;
        RememberName(player);
        _tradeMessage = string.Empty;
        Bindings.Changed();
        return true;
    }

    /// <summary>Moves the selected nearby trade target up or down through the sorted nearby player list.</summary>
    /// <param name="delta">The direction to move (negative for previous, positive for next).</param>
    /// <returns><see langword="true"/> when a nearby player is selected.</returns>
    public bool MoveTradePlayerSelection(int delta)
    {
        List<EntityKey> players = SortedNearbyPlayers();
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

        if (target.IsEmpty || target == _player.Key || !IsNearbyPlayer(target))
        {
            _tradeMessage = Local("ui.trade.no_target", "Choose a nearby player first.");
            return false;
        }

        // The server refuses a second trade, and treating its refusal as this one failing would close the
        // open trade on screen.
        if (!_tradePartner.IsEmpty)
        {
            _tradeMessage = Local("ui.trade.busy", "Finish or cancel the current trade first.");
            return false;
        }

        _tradeSelected = target;
        _tradePartner = target;
        RememberName(target);
        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Format("ui.trade.inviting", "Inviting {0} to trade...", NameOfKey(target));
        _ = OnGameThread(() => CompleteTradeCommandAsync(
            TradePending.Invite,
            target,
            () => _session.TradeInviteAsync(target)));
        return true;
    }

    /// <summary>Offers the whole stack of one bag slot in the open trade.</summary>
    /// <param name="inventorySlot">The zero-based bag slot.</param>
    /// <returns><see langword="true"/> when the offer request was started.</returns>
    public bool OfferItem(int inventorySlot) =>
        OfferItem(inventorySlot, Player?.Inventory is { } inventory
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
            _tradeMessage = Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (Player?.Inventory is not { } inventory
            || inventorySlot < 0
            || inventorySlot >= inventory.Slots.Length)
        {
            _tradeMessage = Local("ui.trade.bad_slot", "That bag slot is not there.");
            return false;
        }

        InventorySlotView stack = inventory[inventorySlot];
        if (stack.IsEmpty || amount <= 0 || amount > stack.Amount)
        {
            _tradeMessage = Local("ui.trade.bad_amount", "There is not enough to offer.");
            return false;
        }

        if (_tradeOffers.Exists(offer => offer.InventorySlot == inventorySlot))
        {
            _tradeMessage = Local("ui.trade.already_offered", "That bag slot is already offered.");
            return false;
        }

        var pending = (inventorySlot, stack.Item, amount);
        _tradePendingOffer = pending;
        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeConfirmed = false;
        _tradeMessage = Format(
            "ui.trade.offering",
            "Offering {0} x{1}...",
            ItemName(stack.Item),
            amount);
        EntityKey target = _tradePartner;
        _ = OnGameThread(() => CompleteTradeCommandAsync(
            TradePending.Offer,
            target,
            () => _session.TradeOfferAsync(target, inventorySlot, amount)));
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
            _tradeMessage = Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (_tradeConfirmed)
        {
            _tradeMessage = Local("ui.trade.already_confirmed", "You already confirmed. Waiting for the other player.");
            return true;
        }

        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Local("ui.trade.confirming", "Confirming...");
        EntityKey target = _tradePartner;
        int offerVersion = _tradeVersion;
        _ = OnGameThread(() => CompleteTradeCommandAsync(
            TradePending.Confirm,
            target,
            () => _session.TradeConfirmAsync(target, offerVersion)));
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
                _tradeMessage = Local("ui.trade.no_partner", "Invite someone to trade first.");
                return false;
            }

            ClearTradeState(Local("ui.trade.cancelled", "Trade cancelled."));
            return true;
        }

        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Local("ui.trade.cancelling", "Cancelling the trade...");
        EntityKey target = _tradePartner;
        _ = OnGameThread(() => CompleteTradeCommandAsync(
            TradePending.Cancel,
            target,
            () => _session.TradeCancelAsync(target)));
        return true;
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

            _tradeMessage = Friendly(result.Error!);
            Log(_tradeMessage);
            return;
        }

        _tradeWaiting = false;
        switch (pending)
        {
            case TradePending.Invite:
                _tradeInviteUnconfirmed = true;
                _tradeMessage = Format(
                    "ui.trade.invite_sent",
                    "Invite sent to {0}. Waiting for an answer.",
                    NameOfKey(target));
                break;

            case TradePending.Offer:
                if (_tradePendingOffer is { } offer)
                {
                    _tradeOffers.Add(new TradeOfferLine(offer.Slot, offer.Item, offer.Amount));
                    _tradeUnconfirmedOfferIndex = _tradeOffers.Count - 1;
                    _tradeInviteUnconfirmed = false;
                    _tradeMessage = Format(
                        "ui.trade.offer_sent",
                        "Offered {0} x{1}.",
                        ItemName(offer.Item),
                        offer.Amount);
                }

                _tradePendingOffer = null;
                break;

            case TradePending.Confirm:
                _tradeConfirmed = true;
                _tradeInviteUnconfirmed = false;
                _tradeMessage = Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player.");
                break;

            case TradePending.Cancel:
                ClearTradeState(Local("ui.trade.cancelled", "Trade cancelled."));
                break;
        }
    }

    private void RecordTradeUpdate(in ClientEvent raised)
    {
        if (raised.Kind != ClientEventKind.TradeUpdated)
        {
            return;
        }

        var change = (TradeChangeKind)raised.Detail;
        EntityKey self = _player.Key;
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
            RememberName(partner);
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
                TradeOpen = true;
                _tradeMessage = _tradePartner.IsEmpty
                    ? Local("ui.trade.invited_unknown", "A trade invitation arrived.")
                    : invitedByMe
                        ? Format("ui.trade.invite_sent", "Invite sent to {0}. Waiting for an answer.", NameOfKey(_tradePartner))
                        : Format("ui.trade.invited", "{0} wants to trade. Offer items or confirm.", NameOfKey(_tradePartner));
                break;

            case TradeChangeKind.OfferChanged:
                _tradeMessage = Local("ui.trade.offer_updated", "Trade offers changed.");
                break;

            case TradeChangeKind.Confirmed:
                _tradeMessage = raised.OwnConfirmed
                    ? (raised.PartnerConfirmed
                        ? Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                        : Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player."))
                    : Format("ui.trade.partner_confirmed", "{0} confirmed. Confirm to trade.", NameOfKey(_tradePartner));
                break;

            case TradeChangeKind.Cancelled:
                ClearTradeState(Local("ui.trade.cancelled", "Trade cancelled."));
                TradeOpen = false;
                break;

            case TradeChangeKind.Expired:
                ClearTradeState(Local("ui.trade.expired", "The trade expired."));
                TradeOpen = false;
                break;

            default:
                ClearTradeState(Local("ui.trade.closed", "The trade closed."));
                TradeOpen = false;
                break;
        }
    }

    private void RecordTrade(in ClientEvent raised)
    {
        if (raised.Kind != ClientEventKind.Trade)
        {
            return;
        }

        EntityKey self = _player.Key;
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
        string partnerName = partner.IsEmpty ? NameOfKey(_tradePartner) : NameOfKey(partner);
        ClearTradeState(Format("ui.trade.complete", "Trade complete with {0}.", partnerName));
        TradeOpen = false;
        Log(_tradeMessage);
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

    private bool RefuseTradeWaiting(string message)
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

    private void UpdateTradeWaiting()
    {
        if (!_tradeWaiting)
        {
            return;
        }

        if (Environment.TickCount64 - _tradeSince > 5000)
        {
            _tradeWaiting = false;
            _tradePendingOffer = null;
            _tradeMessage = Local("ui.trade.timeout", "The server did not answer.");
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
        TradeOpen = false;
    }

    private string TradeStatus()
    {
        if (_tradeWaiting)
        {
            return _tradeMessage.Length > 0
                ? _tradeMessage
                : Local("ui.trade.waiting", "Waiting for the server...");
        }

        if (_tradeMessage.Length > 0)
        {
            return _tradeMessage;
        }

        if (_tradeConfirmed)
        {
            return _tradePartnerConfirmed
                ? Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                : Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player.");
        }

        if (_tradePartnerConfirmed)
        {
            return Format("ui.trade.partner_confirmed", "{0} confirmed. Confirm to trade.", NameOfKey(_tradePartner));
        }

        if (_tradePartner.IsEmpty)
        {
            return Local("ui.trade.hint_none", "Choose a nearby player and press Invite.");
        }

        return Format(
            "ui.trade.hint_partner",
            "Trading with {0}. Click bag items to offer, then Confirm.",
            NameOfKey(_tradePartner));
    }

    private IReadOnlyList<ListEntry> TradeNearbyRows()
    {
        var rows = new List<ListEntry>();
        List<EntityKey> players = SortedNearbyPlayers();
        foreach (EntityKey key in players)
        {
            EntityKey at = key;
            RememberName(key);
            string marker = key == _tradeSelected ? "> " : "  ";
            string health = _world.TryGet(key, out ReplicaEntity? entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Local("ui.party.health_unknown", "HP --");
            rows.Add(new ListEntry(
                string.Create(CultureInfo.InvariantCulture, $"{marker}{NameOfKey(key)}  {health}"),
                () => SelectTradePlayer(at)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }

    private List<EntityKey> SortedNearbyPlayers()
    {
        var players = new List<EntityKey>();
        foreach (ReplicaEntity entity in _world.Entities)
        {
            if (entity.Kind == EntityKind.Player && entity.Key != _player.Key && !entity.Key.IsEmpty)
            {
                players.Add(entity.Key);
            }
        }

        players.Sort(static (left, right) => left.CompareTo(right));
        return players;
    }

    private IReadOnlyList<ListEntry> TradeInventoryRows()
    {
        var rows = new List<ListEntry>();
        if (Player?.Inventory is not { } inventory)
        {
            rows.Add(new ListEntry(Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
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
            string marker = offered ? Local("ui.trade.offered_mark", "[offered] ") : string.Empty;
            var text = string.Create(
                CultureInfo.InvariantCulture,
                $"{marker}{at + 1}. {ItemName(stack.Item)} x{stack.Amount}");
            rows.Add(new ListEntry(
                text,
                () => OfferItem(at),
                TradeSlot(stack.Item, offered ? $"*{stack.Amount}" : stack.Amount > 1 ? $"{stack.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Local("ui.trade.bag_empty", "Your bag is empty."), () => { }));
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
                $"Slot {offer.InventorySlot + 1}: {ItemName(offer.Item)} x{offer.Amount}");
            rows.Add(new ListEntry(
                text,
                () => { },
                TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Local("ui.trade.no_offers_yet", "No offers yet."), () => { }));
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
                $"Slot {offer.InventorySlot + 1}: {ItemName(offer.Item)} x{offer.Amount}");
            rows.Add(new ListEntry(
                text,
                () => { },
                TradeSlot(offer.Item, offer.Amount > 1 ? $"{offer.Amount}" : string.Empty, text)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(
                Local("ui.trade.waiting_other_offer", "Waiting for the other player's offers..."),
                () => { }));
        }

        return rows;
    }

    // A square for one traded stack; an item the client does not know stays a text row.
    private ItemSlot? TradeSlot(ContentId<ItemDefinition> item, string badge, string tooltip) =>
        Content.Definitions.Items.TryGet(item, out var definition)
            ? new ItemSlot(
                definition.Icon,
                badge,
                tooltip,
                RarityOf(definition),
                Accent: RarityTintOf(definition))
            : null;

    private void BindTrade(InterfaceBindings b)
    {
        b.Flags["window.trade"] = () => TradeOpen;
        b.Flags["trade.waiting"] = () => TradeWaiting;
        b.Values["trade.title"] = () => Local("ui.trade.title", "Trade");
        b.Values["trade.status"] = TradeStatus;
        b.Values["trade.nearby_title"] = () => Local("ui.trade.nearby_title", "Nearby players");
        b.Values["trade.bag_title"] = () => Local("ui.trade.bag_title", "Your bag");
        b.Values["trade.your_title"] = () => Local("ui.trade.your_title", "Your offer");
        b.Values["trade.their_title"] = () => Local("ui.trade.their_title", "Their offer");
        b.Lists[TradeNearbyList] = TradeNearbyRows;
        b.Lists[TradeInventoryList] = TradeInventoryRows;
        b.Lists[TradeYourOffersList] = TradeYourOfferRows;
        b.Lists[TradeTheirOffersList] = TradeTheirOfferRows;
        b.Actions["rpg.toggle_trade"] = () => TradeOpen = !TradeOpen;
        b.Actions["rpg.close_trade"] = () => TradeOpen = false;
        b.Actions["rpg.trade_invite"] = () =>
        {
            if (_tradeWaiting || _tradeConfirmed)
            {
                return;
            }

            if (_tradeSelected.IsEmpty)
            {
                _tradeMessage = Local("ui.trade.no_target", "Choose a nearby player first.");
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
