using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Trade;

namespace CryBits.Client.Trade;

/// <summary>One item stack the local player offered in the open trade.</summary>
/// <param name="InventorySlot">The zero-based bag slot it came from.</param>
/// <param name="Item">The offered item definition.</param>
/// <param name="Amount">The number of items offered.</param>
public sealed record TradeOfferLine(int InventorySlot, ContentId<ItemDefinition> Item, int Amount);

/// <summary>The trade the local player is in: who with, both offers and both confirmations.</summary>
public sealed class TradeState(ScreenContext context, PlayerNames names) : ScreenPart(context)
{
    private readonly PlayerNames _names = names;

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
    private (int Slot, ContentId<ItemDefinition> Item, int Amount)? _tradePendingOffer;
    private int _tradeUnconfirmedOfferIndex = -1;
    private bool _tradeWaiting;
    private bool _tradeInviteUnconfirmed;
    private long _tradeSince;
    private string _tradeMessage = string.Empty;

    /// <summary>Whether the trade is on screen; an invitation opens it and its end closes it.</summary>
    public bool IsOpen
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

    /// <summary>Whether a trade request is in flight or the local player already confirmed.</summary>
    public bool Waiting => _tradeWaiting || OwnConfirmed;

    /// <summary>The other participant's durable identity, or <see cref="EntityKey.Empty"/> when no trade is open.</summary>
    public EntityKey Partner { get; private set; }

    /// <summary>The nearby player selected for a trade invite, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Selected { get; private set; }

    /// <summary>The local player's offered stacks in offer order.</summary>
    public IReadOnlyList<TradeOfferLine> Offers => [.. _tradeOffers];

    /// <summary>The other participant's offered stacks in offer order.</summary>
    public IReadOnlyList<TradeOfferLine> PartnerOffers => [.. _tradePartnerOffers];

    /// <summary>The offer version the last visible trade update named.</summary>
    public int Version { get; private set; }

    /// <summary>Whether the local player confirmed the current offer version.</summary>
    public bool OwnConfirmed { get; private set; }

    /// <summary>Whether the other participant confirmed the current offer version.</summary>
    public bool PartnerConfirmed { get; private set; }

    /// <summary>The readable status line of the trade window.</summary>
    public string Summary => TradeStatus();

    /// <summary>Selects one nearby player as the trade invite target.</summary>
    /// <param name="player">The nearby player's durable identity.</param>
    /// <returns><see langword="true"/> when the player is another player currently in the replica.</returns>
    public bool Select(EntityKey player)
    {
        if (player.IsEmpty || player == Context.Player.Key || !_names.IsNearby(player))
        {
            return false;
        }

        Selected = player;
        _names.Remember(player);
        _tradeMessage = string.Empty;
        Context.Changed();
        return true;
    }

    /// <summary>Moves the selected nearby trade target up or down through the sorted nearby player list.</summary>
    /// <param name="delta">The direction to move (negative for previous, positive for next).</param>
    /// <returns><see langword="true"/> when a nearby player is selected.</returns>
    public bool MoveSelection(int delta)
    {
        var players = _names.Nearby();
        if (players.Length == 0)
        {
            return false;
        }

        var current = players.IndexOf(Selected);
        var next =
            current < 0
                ? (delta < 0 ? players.Length - 1 : 0)
                : ((current + delta) % players.Length + players.Length) % players.Length;
        return Select(players[next]);
    }

    /// <summary>Invites a nearby player to trade.</summary>
    /// <param name="target">The nearby player to trade with.</param>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool Invite(EntityKey target)
    {
        if (_tradeWaiting || OwnConfirmed)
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
        if (!Partner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.busy", "Finish or cancel the current trade first.");
            return false;
        }

        Selected = target;
        Partner = target;
        _names.Remember(target);
        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Context.Texts.Format("ui.trade.inviting", "Inviting {0} to trade...", _names.Name(target));
        _ = Context.Requests.Run(() =>
            CompleteTradeCommandAsync(TradePending.Invite, target, () =>
                Context.Session.Commands.TradeInviteAsync(target)
            )
        );
        return true;
    }

    /// <summary>Invites the selected player, or says that one has to be chosen.</summary>
    /// <returns><see langword="true"/> when the invite request was started.</returns>
    public bool InviteSelected()
    {
        if (_tradeWaiting || OwnConfirmed)
        {
            return false;
        }

        if (Selected.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_target", "Choose a nearby player first.");
            return false;
        }

        return Invite(Selected);
    }

    /// <summary>Offers the whole stack of one bag slot in the open trade.</summary>
    /// <param name="inventorySlot">The zero-based bag slot.</param>
    /// <returns><see langword="true"/> when the offer request was started.</returns>
    public bool Offer(int inventorySlot) =>
        Offer(
            inventorySlot,
            Context.Self?.Inventory is { } inventory
            && inventorySlot >= 0
            && inventorySlot < inventory.Slots.Length
            && !inventory[inventorySlot].IsEmpty
                ? inventory[inventorySlot].Amount
                : 0
        );

    /// <summary>Offers part of one bag stack in the open trade.</summary>
    /// <param name="inventorySlot">The zero-based bag slot.</param>
    /// <param name="amount">The number of items to offer.</param>
    /// <returns><see langword="true"/> when the offer request was started.</returns>
    public bool Offer(int inventorySlot, int amount)
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (Partner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (
            Context.Self?.Inventory is not { } inventory
            || inventorySlot < 0
            || inventorySlot >= inventory.Slots.Length
        )
        {
            _tradeMessage = Context.Texts.Local("ui.trade.bad_slot", "That bag slot is not there.");
            return false;
        }

        var stack = inventory[inventorySlot];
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
        OwnConfirmed = false;
        _tradeMessage = Context.Texts.Format(
            "ui.trade.offering",
            "Offering {0} x{1}...",
            Context.Names.Item(stack.Item),
            amount
        );
        var target = Partner;
        _ = Context.Requests.Run(() =>
            CompleteTradeCommandAsync(TradePending.Offer, target, () =>
                Context.Session.Commands.TradeOfferAsync(target, inventorySlot, amount)
            )
        );
        return true;
    }

    /// <summary>Confirms the local player's side of the open trade.</summary>
    /// <returns><see langword="true"/> when the confirm request was started.</returns>
    public bool Confirm()
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (Partner.IsEmpty)
        {
            _tradeMessage = Context.Texts.Local("ui.trade.no_partner", "Invite someone to trade first.");
            return false;
        }

        if (OwnConfirmed)
        {
            _tradeMessage = Context.Texts.Local(
                "ui.trade.already_confirmed",
                "You already confirmed. Waiting for the other player."
            );
            return true;
        }

        _tradeWaiting = true;
        _tradeSince = Environment.TickCount64;
        _tradeMessage = Context.Texts.Local("ui.trade.confirming", "Confirming...");
        var target = Partner;
        var offerVersion = Version;
        _ = Context.Requests.Run(() =>
            CompleteTradeCommandAsync(TradePending.Confirm, target, () =>
                Context.Session.Commands.TradeConfirmAsync(target, offerVersion)
            )
        );
        return true;
    }

    /// <summary>Cancels the open trade, releasing every reservation on the server.</summary>
    /// <returns><see langword="true"/> when the cancel request was started or the empty trade was cleared.</returns>
    public bool Cancel()
    {
        if (_tradeWaiting)
        {
            return false;
        }

        if (Partner.IsEmpty)
        {
            if (_tradeOffers.Count == 0 && !OwnConfirmed)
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
        var target = Partner;
        _ = Context.Requests.Run(() =>
            CompleteTradeCommandAsync(TradePending.Cancel, target, () =>
                Context.Session.Commands.TradeCancelAsync(target)
            )
        );
        return true;
    }

    private async Task CompleteTradeCommandAsync(
        TradePending pending,
        EntityKey target,
        Func<Task<ClientCommandResult>> request
    )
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
                Partner = EntityKey.Empty;
            }

            _tradeMessage = Context.Texts.Friendly(result.Error!);
            Context.State<ChatLog>().Add(_tradeMessage);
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
                    _names.Name(target)
                );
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
                        offer.Amount
                    );
                }

                _tradePendingOffer = null;
                break;

            case TradePending.Confirm:
                OwnConfirmed = true;
                _tradeInviteUnconfirmed = false;
                _tradeMessage = Context.Texts.Local(
                    "ui.trade.confirmed_waiting",
                    "Confirmed. Waiting for the other player."
                );
                break;

            case TradePending.Cancel:
                ClearTradeState(Context.Texts.Local("ui.trade.cancelled", "Trade cancelled."));
                break;
        }
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        switch (raised)
        {
            case TradeRaised:
                RecordTrade(raised);
                break;
            case TradeUpdatedRaised:
                RecordTradeUpdate(raised);
                break;
            case ReplicaResetRaised:
                ResetTradeOnZoneChange();
                break;
        }
    }

    private void RecordTradeUpdate(in ClientEvent raised)
    {
        var change = (TradeChangeKind)raised.Detail;
        var self = Context.Player.Key;
        if (self.IsEmpty)
        {
            return;
        }

        // An offer or confirmation for a trade the window already closed (for example a late update
        // racing a commit) must not reopen it, restore stale offers, or leave the waiting flag stuck.
        if (change is TradeChangeKind.OfferChanged or TradeChangeKind.Confirmed && Partner.IsEmpty)
        {
            return;
        }

        var partner = raised.Target;
        if (!partner.IsEmpty)
        {
            Partner = partner;
            _names.Remember(partner);
        }

        Version = raised.Amount;
        OwnConfirmed = raised.OwnConfirmed;
        PartnerConfirmed = raised.PartnerConfirmed;
        _tradeOffers.Clear();
        foreach (var offer in raised.OwnOffers)
        {
            _tradeOffers.Add(new TradeOfferLine(offer.InventorySlot, offer.Item, offer.Amount));
        }

        _tradePartnerOffers.Clear();
        foreach (var offer in raised.PartnerOffers)
        {
            _tradePartnerOffers.Add(new TradeOfferLine(offer.InventorySlot, offer.Item, offer.Amount));
        }

        var invitedByMe = _tradeInviteUnconfirmed;
        _tradeWaiting = false;
        _tradeInviteUnconfirmed = false;
        _tradePendingOffer = null;
        _tradeUnconfirmedOfferIndex = -1;

        switch (change)
        {
            case TradeChangeKind.Invited:
                IsOpen = true;
                _tradeMessage =
                    Partner.IsEmpty ? Context.Texts.Local("ui.trade.invited_unknown", "A trade invitation arrived.")
                    : invitedByMe
                        ? Context.Texts.Format(
                            "ui.trade.invite_sent",
                            "Invite sent to {0}. Waiting for an answer.",
                            _names.Name(Partner)
                        )
                    : Context.Texts.Format(
                        "ui.trade.invited",
                        "{0} wants to trade. Offer items or confirm.",
                        _names.Name(Partner)
                    );
                if (!invitedByMe)
                {
                    Context.State<ChatLog>().Add(_tradeMessage);
                    Context.State<ChatLog>().Announce(_tradeMessage, seconds: 6);
                }

                break;

            case TradeChangeKind.OfferChanged:
                _tradeMessage = Context.Texts.Local("ui.trade.offer_updated", "Trade offers changed.");
                break;

            case TradeChangeKind.Confirmed:
                _tradeMessage = raised.OwnConfirmed
                    ? (
                        raised.PartnerConfirmed
                            ? Context.Texts.Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                            : Context.Texts.Local(
                                "ui.trade.confirmed_waiting",
                                "Confirmed. Waiting for the other player."
                            )
                    )
                    : Context.Texts.Format(
                        "ui.trade.partner_confirmed",
                        "{0} confirmed. Confirm to trade.",
                        _names.Name(Partner)
                    );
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
        var self = Context.Player.Key;
        if (self.IsEmpty)
        {
            return;
        }

        var involved =
            raised.Subject == self
            || raised.Target == self
            || (!Partner.IsEmpty && (Partner == raised.Subject || Partner == raised.Target));
        if (!involved)
        {
            return;
        }

        var partner = raised.Subject == self ? raised.Target : raised.Subject;
        var partnerName = partner.IsEmpty ? _names.Name(Partner) : _names.Name(partner);
        ClearTradeState(Context.Texts.Format("ui.trade.complete", "Trade complete with {0}.", partnerName));
        IsOpen = false;
        Context.State<ChatLog>().Add(_tradeMessage);
    }

    private void CompleteTradeRefusal(string message)
    {
        if (_tradeUnconfirmedOfferIndex >= 0 && _tradeUnconfirmedOfferIndex < _tradeOffers.Count)
        {
            _tradeOffers.RemoveAt(_tradeUnconfirmedOfferIndex);
        }

        if (_tradeInviteUnconfirmed && _tradeOffers.Count == 0 && !OwnConfirmed)
        {
            Partner = EntityKey.Empty;
        }

        _tradeUnconfirmedOfferIndex = -1;
        _tradeInviteUnconfirmed = false;
        _tradeWaiting = false;
        OwnConfirmed = false;
        _tradePendingOffer = null;
        _tradeMessage = message;
    }

    /// <inheritdoc />
    public override bool OnRefused(string reason)
    {
        if (
            !_tradeWaiting
            && !OwnConfirmed
            && !_tradeInviteUnconfirmed
            && _tradeUnconfirmedOfferIndex < 0
            && _tradePendingOffer is null
        )
        {
            return false;
        }

        CompleteTradeRefusal(reason);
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
        Partner = EntityKey.Empty;
        _tradePendingOffer = null;
        _tradeUnconfirmedOfferIndex = -1;
        _tradeInviteUnconfirmed = false;
        _tradeWaiting = false;
        OwnConfirmed = false;
        PartnerConfirmed = false;
        Version = 0;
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

        if (OwnConfirmed)
        {
            return PartnerConfirmed
                ? Context.Texts.Local("ui.trade.both_confirmed", "Both confirmed. Committing...")
                : Context.Texts.Local("ui.trade.confirmed_waiting", "Confirmed. Waiting for the other player.");
        }

        if (PartnerConfirmed)
        {
            return Context.Texts.Format(
                "ui.trade.partner_confirmed",
                "{0} confirmed. Confirm to trade.",
                _names.Name(Partner)
            );
        }

        if (Partner.IsEmpty)
        {
            return Context.Texts.Local("ui.trade.hint_none", "Choose a nearby player and press Invite.");
        }

        return Context.Texts.Format(
            "ui.trade.hint_partner",
            "Trading with {0}. Click bag items to offer, then Confirm.",
            _names.Name(Partner)
        );
    }
}
