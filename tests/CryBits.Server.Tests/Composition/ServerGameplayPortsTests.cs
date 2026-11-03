using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Composition;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Domain.Trade;

namespace CryBits.Server.Tests.Composition;

/// <summary>
/// Covers the composed durability ports: a bounded trade journal refuses a commit instead of dropping it, and a
/// bounded party store does the same for membership writes.
/// </summary>
public sealed class ServerGameplayPortsTests
{
    private static readonly EntityKey First = new(Guid.Parse("d4000000-0000-4000-8000-000000000001"));
    private static readonly EntityKey Second = new(Guid.Parse("d4000000-0000-4000-8000-000000000002"));

    /// <summary>A full journal refuses the next commit; the refusal is counted, not a silent drop.</summary>
    [Fact]
    public void A_full_trade_journal_refuses_the_commit_and_counts_it()
    {
        var journal = new BoundedTradeJournal(capacity: 2);

        Assert.True(journal.TryRecord(Entry(1)));
        Assert.True(journal.TryRecord(Entry(2)));

        Assert.False(journal.TryRecord(Entry(3)));

        Assert.Equal(2, journal.PendingCount);
        Assert.Equal(2, journal.AcceptedCount);
        Assert.Equal(1, journal.DroppedCount);

        // The drain is the outbox owner's job (W7-H); nothing is lost by draining.
        TradeJournalEntry[] drained = journal.Drain();

        Assert.Equal(2, drained.Length);
        Assert.Equal(0, journal.PendingCount);
        Assert.Equal([1L, 2L], drained.Select(entry => entry.Tick.Value));
    }

    /// <summary>A full party store refuses the write and counts it.</summary>
    [Fact]
    public void A_full_party_store_refuses_the_write_and_counts_it()
    {
        var store = new BoundedPartyStore(capacity: 1);

        Assert.True(store.TryQueue(new PartyMembershipWrite(PartyId.Empty, First, First, IsMember: false, Tick.Zero)));
        Assert.False(store.TryQueue(new PartyMembershipWrite(PartyId.Empty, First, Second, IsMember: false, Tick.Zero)));

        Assert.Equal(1, store.PendingCount);
        Assert.Equal(1, store.AcceptedCount);
        Assert.Equal(1, store.DroppedCount);
        Assert.Single(store.Drain());
    }

    /// <summary>Creates one journal entry for a fake commit.</summary>
    private static TradeJournalEntry Entry(long tick) => new(
        default,
        new Tick(tick),
        First,
        Second,
        InventoryState.Empty,
        InventoryState.Empty);
}
