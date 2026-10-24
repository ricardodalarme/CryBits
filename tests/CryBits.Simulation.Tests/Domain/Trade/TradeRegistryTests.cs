using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Trade;
using CryBits.Simulation.Tests.Systems.Inventory;

namespace CryBits.Simulation.Tests.Domain.Trade;

/// <summary>
/// Covers the trade aggregate: reservations, both-sided commit conservation, journal failure, stale
/// confirmation, cancellation, expiry, and concurrent trade attempts.
/// </summary>
public sealed class TradeRegistryTests
{
    private static readonly EntityKey A = DomainTestKit.Key(1);
    private static readonly EntityKey B = DomainTestKit.Key(2);
    private static readonly EntityKey C = DomainTestKit.Key(3);
    private static readonly EntityHandle HandleA = new(0, 1);
    private static readonly EntityHandle HandleB = new(1, 1);
    private static readonly EntityHandle HandleC = new(2, 1);

    /// <summary>An invite opens a session that reserves nothing until an offer is made.</summary>
    [Fact]
    public void Invite_opens_a_session_without_reservations()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();

        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out var failure));
        Assert.Equal(TradeFailure.None, failure);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Inviting, session.State);
        Assert.True(session.HasParticipant(B));
        Assert.Equal(HandleA, session.HandleOf(A));
        Assert.True(registry.IsTrading(A));
        Assert.True(registry.IsTrading(B));
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.Empty(journal.Entries);
    }

    /// <summary>An offer reserves exactly the offered slot of the offering participant.</summary>
    [Fact]
    public void Offer_reserves_the_offered_slot()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 10), (InventoryTestKit.Sword, 1));
        OpenSession(registry);

        Assert.True(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 5, out var failure));
        Assert.Equal(TradeFailure.None, failure);

        Assert.True(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(A, 1));
        Assert.False(registry.IsSlotReserved(B, 0));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Offering, session.State);
        Assert.Equal(1, session.OfferCountA);
        Assert.Equal(0, session.OfferCountB);

        var offers = registry.OffersOf(session.Id, A);
        Assert.Single(offers.ToArray());
        Assert.Equal(new TradeOffer(0, InventoryTestKit.Gold, 5), offers[0]);
    }

    /// <summary>One slot can be offered at most once per participant.</summary>
    [Fact]
    public void A_second_offer_from_the_same_slot_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 4, out _);

        Assert.False(registry.TryOffer(DomainTestKit.At(2), A, B, inventory, 0, 4, out var failure));
        Assert.Equal(TradeFailure.SlotAlreadyOffered, failure);
        Assert.Single(registry.OffersOf(SessionOf(registry, A), A).ToArray());
    }

    /// <summary>An offer larger than the slot, an empty slot, and an invalid amount are rejected.</summary>
    [Fact]
    public void Invalid_offers_are_rejected_without_reservation()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventory = DomainTestKit.Inventory((InventoryTestKit.Gold, 3));
        OpenSession(registry);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 4, out var tooMuch));
        Assert.Equal(TradeFailure.OfferChanged, tooMuch);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 1, 1, out var empty));
        Assert.Equal(TradeFailure.EmptySlot, empty);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, 0, 0, out var amount));
        Assert.Equal(TradeFailure.InvalidAmount, amount);

        Assert.False(registry.TryOffer(DomainTestKit.At(1), A, B, inventory, InventoryState.Capacity, 1, out var slot));
        Assert.Equal(TradeFailure.SlotOutOfRange, slot);

        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A both-confirmed commit moves the reserved stacks exactly once and conserves both sides.</summary>
    [Fact]
    public void Commit_transfers_both_sides_and_conserves_items()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);

        Assert.True(registry.TryConfirm(DomainTestKit.At(2), A, B, out _));
        Assert.True(registry.TryGetSession(A, out var offering));
        Assert.Equal(TradeState.Offering, offering.State);

        Assert.True(registry.TryConfirm(DomainTestKit.At(2), B, A, out _));
        Assert.True(registry.TryGetSession(A, out var confirmed));
        Assert.Equal(TradeState.Confirmed, confirmed.State);

        Assert.True(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            inventoryA,
            inventoryB,
            out var plan,
            out var failure));

        Assert.Equal(TradeFailure.None, failure);
        Assert.Equal(InventoryTestKit.Sword, plan.InventoryA.GetSlot(0).Item);
        Assert.Equal(1, plan.InventoryA.GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Gold, plan.InventoryB.GetSlot(0).Item);
        Assert.Equal(10, plan.InventoryB.GetSlot(0).Amount);

        Assert.True(registry.TryGetSession(A, out var committed));
        Assert.Equal(TradeState.Committed, committed.State);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(B, 0));
        Assert.False(registry.IsTrading(A));

        Assert.Single(journal.Entries);
        Assert.Equal(plan.InventoryA, journal.Entries[0].InventoryA);
        Assert.Equal(plan.InventoryB, journal.Entries[0].InventoryB);

        Assert.Equal(HandleA, plan.Event.A);
        Assert.Equal(HandleB, plan.Event.B);

        Assert.Equal(10, Count(plan.InventoryA, InventoryTestKit.Gold) + Count(plan.InventoryB, InventoryTestKit.Gold));
        Assert.Equal(1, Count(plan.InventoryA, InventoryTestKit.Sword) + Count(plan.InventoryB, InventoryTestKit.Sword));
    }

    /// <summary>A journal rejection cancels the trade and leaves both inventories untouched.</summary>
    [Fact]
    public void Journal_failure_is_not_a_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        journal.Accept = false;
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.False(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            inventoryA,
            inventoryB,
            out var plan,
            out var failure));

        Assert.Equal(TradeFailure.JournalRejected, failure);
        Assert.False(plan.Event.A.Equals(HandleA));
        Assert.Equal(1, journal.Attempts);
        Assert.Empty(journal.Entries);

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.JournalRejected, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsSlotReserved(B, 0));

        Assert.Equal(10, Count(inventoryA, InventoryTestKit.Gold));
        Assert.Equal(1, Count(inventoryB, InventoryTestKit.Sword));
    }

    /// <summary>An offer after a confirmation makes the earlier confirmation stale.</summary>
    [Fact]
    public void Stale_confirmation_cannot_commit_a_new_offer_version()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1), (InventoryTestKit.Plate, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);

        Assert.True(registry.TryGetSession(A, out var beforeOffer));
        Assert.True(beforeOffer.ConfirmedA);

        registry.TryOffer(DomainTestKit.At(3), B, A, inventoryB, 1, 1, out _);

        Assert.True(registry.TryGetSession(A, out var afterOffer));
        Assert.Equal(TradeState.Offering, afterOffer.State);
        Assert.False(afterOffer.ConfirmedA);
        Assert.False(afterOffer.ConfirmedB);

        registry.TryConfirm(DomainTestKit.At(4), B, A, out _);
        Assert.True(registry.TryGetSession(A, out var halfConfirmed));
        Assert.Equal(TradeState.Offering, halfConfirmed.State);
        Assert.True(halfConfirmed.ConfirmedB);
        Assert.False(halfConfirmed.ConfirmedA);

        Assert.False(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(5),
            trade,
            inventoryA,
            inventoryB,
            out _,
            out var failure));
        Assert.Equal(TradeFailure.NotConfirmed, failure);
    }

    /// <summary>An offer whose slot changed after confirmation cancels instead of moving a different item.</summary>
    [Fact]
    public void A_changed_offered_slot_cancels_the_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        var changed = inventoryA.WithSlot(0, new ItemStack(InventoryTestKit.Elixir, 1));

        Assert.False(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            changed,
            inventoryB,
            out _,
            out var failure));

        Assert.Equal(TradeFailure.OfferChanged, failure);
        Assert.Empty(journal.Entries);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.OfferChanged, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>Cancelling releases every reservation without moving an item.</summary>
    [Fact]
    public void Cancel_releases_reservations()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.True(registry.IsSlotReserved(A, 0));
        Assert.True(registry.TryCancel(DomainTestKit.At(2), A, B, out var failure));
        Assert.Equal(TradeFailure.None, failure);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.False(registry.IsTrading(A));

        Assert.False(registry.TryCancel(DomainTestKit.At(3), A, B, out var again));
        Assert.Equal(TradeFailure.SessionClosed, again);
    }

    /// <summary>A disconnect cancels the session and releases its reservations.</summary>
    [Fact]
    public void Disconnect_cancels_the_session()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.Equal(1, registry.CancelFor(B, TradeCancelReason.Disconnect));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.Disconnect, session.CancelReason);
        Assert.False(registry.IsSlotReserved(A, 0));
        Assert.Equal(0, registry.CancelFor(B, TradeCancelReason.Disconnect));
    }

    /// <summary>A failed zone handoff cancels the session with the handoff reason.</summary>
    [Fact]
    public void Zone_transfer_failure_cancels_the_session()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);

        Assert.Equal(1, registry.CancelFor(A, TradeCancelReason.ZoneTransfer));

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeCancelReason.ZoneTransfer, session.CancelReason);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A restart cancels every unfinished session and leaves a committed one alone.</summary>
    [Fact]
    public void Restart_cancels_the_unfinished_sessions()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Sword, 1));

        var first = OpenSession(registry);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 10, out _);
        registry.TryOffer(DomainTestKit.At(1), B, A, inventoryB, 0, 1, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);
        registry.TryCommit(DomainTestKit.Content(), DomainTestKit.At(3), first, inventoryA, inventoryB, out _, out _);

        Assert.True(registry.TryInvite(DomainTestKit.At(4), A, HandleA, C, HandleC, out _));
        Assert.Equal(1, registry.CancelAll(TradeCancelReason.Restart));

        Assert.True(registry.TryGetSession(A, out var restarted));
        Assert.Equal(TradeState.Cancelled, restarted.State);
        Assert.Equal(TradeCancelReason.Restart, restarted.CancelReason);
    }

    /// <summary>A participant cannot be in two unfinished trades at once.</summary>
    [Fact]
    public void Concurrent_trade_attempts_are_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        OpenSession(registry);

        Assert.False(registry.TryInvite(DomainTestKit.At(1), A, HandleA, C, HandleC, out var actorFailure));
        Assert.Equal(TradeFailure.AlreadyTrading, actorFailure);

        Assert.False(registry.TryInvite(DomainTestKit.At(1), C, HandleC, B, HandleB, out var targetFailure));
        Assert.Equal(TradeFailure.AlreadyTrading, targetFailure);

        Assert.Equal(1, registry.ActiveSessionCount);
    }

    /// <summary>A command invite to itself or with an empty handle is rejected.</summary>
    [Fact]
    public void Invalid_invites_are_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, HandleA, A, HandleA, out var self));
        Assert.Equal(TradeFailure.InvalidTarget, self);

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, HandleA, EntityKey.Empty, HandleB, out var emptyKey));
        Assert.Equal(TradeFailure.InvalidTarget, emptyKey);

        Assert.False(registry.TryInvite(DomainTestKit.At(0), A, EntityHandle.None, B, HandleB, out var noHandle));
        Assert.Equal(TradeFailure.InvalidTarget, noHandle);
    }

    /// <summary>An invite expires deterministically and no longer accepts an offer.</summary>
    [Fact]
    public void Invite_expires_on_its_deadline()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry(new TradeRules(inviteExpiryTicks: 5));
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        OpenSession(registry);

        Assert.Equal(0, registry.Advance(DomainTestKit.At(4)));

        Assert.False(registry.TryOffer(DomainTestKit.At(5), A, B, inventoryA, 0, 10, out var failure));
        Assert.Equal(TradeFailure.InviteExpired, failure);

        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(TradeFailure.InviteExpired, session.Failure);
        Assert.False(registry.IsSlotReserved(A, 0));
    }

    /// <summary>A receiver with no unreserved room cancels the commit instead of overwriting a slot.</summary>
    [Fact]
    public void A_full_receiver_cancels_the_commit()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 5));
        var inventoryB = InventoryTestKit.Full(InventoryTestKit.Plate);
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.False(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            inventoryA,
            inventoryB,
            out _,
            out var failure));

        Assert.Equal(TradeFailure.InventoryFull, failure);
        Assert.Empty(journal.Entries);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Cancelled, session.State);
        Assert.Equal(5, Count(inventoryA, InventoryTestKit.Gold));
    }

    /// <summary>Multiple offers stack into unreserved slots and conserve both item kinds.</summary>
    [Fact]
    public void Multiple_offers_stack_and_conserve_items()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory(
            (InventoryTestKit.Gold, 5),
            (InventoryTestKit.Elixir, 3));
        var inventoryB = DomainTestKit.Inventory((InventoryTestKit.Gold, 20));
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 1, 3, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(2), B, A, out _);

        Assert.True(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            inventoryA,
            inventoryB,
            out var plan,
            out var failure));
        Assert.Equal(TradeFailure.None, failure);

        // The gold stacks onto B's existing stack; the elixir uses B's first free slot.
        Assert.Equal(25, plan.InventoryB.GetSlot(0).Amount);
        Assert.Equal(InventoryTestKit.Elixir, plan.InventoryB.GetSlot(1).Item);
        Assert.Equal(3, plan.InventoryB.GetSlot(1).Amount);

        Assert.Equal(0, Count(plan.InventoryA, InventoryTestKit.Gold));
        Assert.Equal(0, Count(plan.InventoryA, InventoryTestKit.Elixir));
        Assert.Equal(25, Count(plan.InventoryB, InventoryTestKit.Gold));
        Assert.Equal(3, Count(plan.InventoryB, InventoryTestKit.Elixir));
        Assert.Single(journal.Entries);
    }

    /// <summary>An empty both-confirmed trade commits and journals nothing that moves.</summary>
    [Fact]
    public void An_empty_trade_commits_without_moving_items()
    {
        var (registry, journal) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 1));
        var inventoryB = InventoryState.Empty;
        var trade = OpenSession(registry);

        registry.TryConfirm(DomainTestKit.At(1), A, B, out _);
        registry.TryConfirm(DomainTestKit.At(1), B, A, out _);

        Assert.True(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(2),
            trade,
            inventoryA,
            inventoryB,
            out var plan,
            out var failure));

        Assert.Equal(TradeFailure.None, failure);
        Assert.Equal(inventoryA, plan.InventoryA);
        Assert.Equal(inventoryB, plan.InventoryB);
        Assert.Single(journal.Entries);
    }

    /// <summary>A commit attempt before both confirmations is rejected without cancelling.</summary>
    [Fact]
    public void Commit_before_both_confirmations_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewTradeRegistry();
        var inventoryA = DomainTestKit.Inventory((InventoryTestKit.Gold, 10));
        var inventoryB = InventoryState.Empty;
        var trade = OpenSession(registry);

        registry.TryOffer(DomainTestKit.At(1), A, B, inventoryA, 0, 5, out _);
        registry.TryConfirm(DomainTestKit.At(2), A, B, out _);

        Assert.False(registry.TryCommit(
            DomainTestKit.Content(),
            DomainTestKit.At(3),
            trade,
            inventoryA,
            inventoryB,
            out _,
            out var failure));

        Assert.Equal(TradeFailure.NotConfirmed, failure);
        Assert.True(registry.TryGetSession(A, out var session));
        Assert.Equal(TradeState.Offering, session.State);
        Assert.True(registry.IsSlotReserved(A, 0));
    }

    /// <summary>Counts one item across every slot of an inventory.</summary>
    private static int Count(in InventoryState inventory, ContentId<CryBits.Content.Definitions.ItemDefinition> item)
    {
        var total = 0;
        var slots = inventory.Slots;

        for (var index = 0; index < slots.Length; index++)
        {
            if (!slots[index].IsEmpty && slots[index].Item.Equals(item))
            {
                total += slots[index].Amount;
            }
        }

        return total;
    }

    /// <summary>Opens one A-to-B session and returns its identity.</summary>
    private static TradeId OpenSession(TradeRegistry registry)
    {
        Assert.True(registry.TryInvite(DomainTestKit.At(0), A, HandleA, B, HandleB, out _));
        Assert.True(registry.TryGetSession(A, out var session));
        return session.Id;
    }

    /// <summary>Reads the identity of the session a participant is in.</summary>
    private static TradeId SessionOf(TradeRegistry registry, EntityKey participant)
    {
        Assert.True(registry.TryGetSession(participant, out var session));
        return session.Id;
    }
}
