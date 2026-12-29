using System.Collections.Immutable;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using CryBits.Persistence.Tests.Models;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>A trade stores both characters or neither, wherever the write stops.</summary>
public sealed class TradeSaveTests
{
    private const int Items = 5;

    [Fact]
    public async Task Sqlite_keeps_every_item_when_the_trade_write_stops_at_any_step()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await StopAtEveryStepAsync(database);
    }

    [Fact]
    public async Task A_joint_save_reports_pending_by_its_change_identity_and_keeps_its_outbox_type()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var (giver, taker) = Pair();
        var worker = new CharacterPersistenceWorker(
            gateway,
            new CharacterPersistenceWorkerOptions { IdlePollInterval = TimeSpan.FromMilliseconds(1) }
        );
        var change = new OutboxMessage(
            Guid.CreateVersion7(),
            "item.custody.pickup",
            /*lang=json,strict*/
            "{\"schema\":1}",
            TestData.Updated,
            ProcessedAt: null,
            Attempts: 0
        );

        Assert.False(worker.IsJointSavePending(change.Id));
        Assert.True(worker.TryEnqueueTogether(giver, taker, change));
        Assert.True(worker.IsJointSavePending(change.Id));
        Assert.False(worker.IsJointSavePending(Guid.CreateVersion7()));

        var flush = await worker.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.True(flush.IsComplete);
        Assert.False(worker.IsJointSavePending(change.Id));
        Assert.Equal("item.custody.pickup", Assert.Single(Assert.Single(gateway.JointChanges)).Type);
    }

    [Fact]
    public async Task A_failed_trade_save_is_retried_as_a_pair_with_the_newest_state()
    {
        var gateway = new FakeCharacterPersistenceGateway { FailJointSaves = 2 };
        var (giver, taker) = Pair();
        var worker = new CharacterPersistenceWorker(
            gateway,
            new CharacterPersistenceWorkerOptions { IdlePollInterval = TimeSpan.FromMilliseconds(1) }
        );

        Assert.True(worker.TryEnqueue(giver, CharacterSnapshotPriority.Dirty));
        Assert.True(worker.TryEnqueueTogether(Holding(giver, 0), Holding(taker, Items), Trade()));
        var later = Holding(taker, Items);
        later = later.WithState(later.State with { Level = 7 }, later.ContentRevision, TestData.Updated, null);
        Assert.True(worker.TryEnqueue(later, CharacterSnapshotPriority.Disconnect));

        var flush = await worker.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.True(flush.IsComplete);
        Assert.Empty(gateway.Saves);
        var saved = Assert.Single(gateway.JointSaves);
        Assert.Equal(Items, saved.Sum(Count));
        Assert.Equal(7, saved.Single(record => record.Id == taker.Id).State.Level);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pair_that_cannot_be_written_as_is_recovers(bool takerDeleted)
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var (giver, taker) = Pair();
        // The store moved on: an earlier commit of the pair was never acknowledged.
        gateway.Seed(giver with { Version = 4 });
        if (!takerDeleted)
        {
            gateway.Seed(taker with { Version = 2 });
        }

        var worker = new CharacterPersistenceWorker(
            gateway,
            new CharacterPersistenceWorkerOptions { IdlePollInterval = TimeSpan.FromMilliseconds(1) }
        );
        Assert.True(worker.TryEnqueueTogether(Holding(giver, 0), Holding(taker, Items), Trade()));

        var flush = await worker.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.True(flush.IsComplete);
        Assert.Equal(takerDeleted ? 1 : 2, Assert.Single(gateway.JointSaves).Length);
        Assert.Equal(0, Count(gateway.Stored(giver.Id)));
    }

    [Fact]
    public async Task A_pair_in_persistent_conflict_reloads_versions_a_bounded_number_of_times()
    {
        var gateway = new FakeCharacterPersistenceGateway { AlwaysConflictJointSaves = true };
        var (giver, taker) = Pair();
        gateway.Seed(giver);
        gateway.Seed(taker);
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<CharacterPersistenceOutcome>();
        var worker = new CharacterPersistenceWorker(
            gateway,
            new CharacterPersistenceWorkerOptions { IdlePollInterval = TimeSpan.FromMilliseconds(1) },
            observer: outcomes.Add
        );
        Assert.True(worker.TryEnqueueTogether(Holding(giver, 0), Holding(taker, Items), Trade()));

        // Run until the pair was tried more often than it may reload. Attempts are counted, not timed.
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var running = worker.RunAsync(stop.Token);
        while (outcomes.Count < 2 * (CharacterPersistenceWorker.MaxJointConflictRetries + 2))
        {
            await Task.Delay(1, stop.Token);
        }

        await stop.CancelAsync();
        await running;
        var flush = await worker.FlushAsync(TimeSpan.FromMilliseconds(200));

        Assert.False(flush.IsComplete);
        Assert.True(worker.HasPending(giver.Id));
        Assert.True(worker.HasPending(taker.Id));
        Assert.Equal(2 * CharacterPersistenceWorker.MaxJointConflictRetries, gateway.Loads.Count);
        Assert.NotEmpty(outcomes);
        Assert.All(outcomes, outcome =>
        {
            Assert.Equal(CharacterPersistenceDisposition.Failed, outcome.Disposition);
            Assert.Equal(PersistenceErrors.Conflict, outcome.Error?.Code);
        });
        Assert.Empty(gateway.JointSaves);
    }

    [Fact]
    public async Task A_cancelled_write_releases_the_pair_for_a_retry()
    {
        var gateway = new FakeCharacterPersistenceGateway { CancelJointSaves = 1 };
        var (giver, taker) = Pair();
        var worker = new CharacterPersistenceWorker(
            gateway,
            new CharacterPersistenceWorkerOptions { IdlePollInterval = TimeSpan.FromMilliseconds(1) }
        );
        Assert.True(worker.TryEnqueueTogether(giver, taker, Trade()));

        var flush = await worker.FlushAsync(TimeSpan.FromSeconds(10));

        Assert.True(flush.IsComplete);
        Assert.Single(gateway.JointSaves);
    }

    [Fact]
    public async Task Reservation_refuses_negative_counts_and_accounts_for_staged_pairs()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var (giver, taker) = Pair();
        var worker = new CharacterPersistenceWorker(gateway, new CharacterPersistenceWorkerOptions { Capacity = 1 });

        Assert.Throws<ArgumentOutOfRangeException>(() => worker.CanEnqueueTogether(-1));
        Assert.True(worker.CanEnqueueTogether(0));
        Assert.True(worker.CanEnqueueTogether(1));
        Assert.False(worker.CanEnqueueTogether(2));

        Assert.True(worker.TryEnqueueTogether(giver, taker, Trade()));
        Assert.False(worker.CanEnqueueTogether(1));

        // The pair stays reserved until it is written; a completed queue refuses new pairs.
        var flush = await worker.FlushAsync(TimeSpan.FromSeconds(10));
        Assert.True(flush.IsComplete);
        Assert.False(worker.CanEnqueueTogether(1));
    }

    internal static async Task StopAtEveryStepAsync(ProviderTestDatabase database)
    {
        var (giver, taker) = Pair();
        var account = TestData.Account();
        await database.SeedAsync(giver, account);
        await database.SeedAsync(taker, account);
        var gateway = new EfCharacterPersistenceGateway(database.CreateStore);
        ImmutableArray<CharacterRecord> after = [Holding(giver, 0), Holding(taker, Items)];

        // Stops after the first character: the second cannot be written.
        var secondFails = await gateway.SaveTogetherAsync(
            [after[0], after[1] with { Version = 40 }],
            [Trade()],
            CancellationToken.None
        );
        Assert.True(secondFails.IsFailure);
        await AssertStoredAsync(gateway, giver.Id, taker.Id, giverItems: Items, takerItems: 0);

        // Stops after both characters: the trade record cannot be written.
        await database.ExecuteSqlAsync("ALTER TABLE outbox_messages RENAME TO outbox_hidden");
        try
        {
            var recordFails = await gateway.SaveTogetherAsync(after, [Trade()], CancellationToken.None);
            Assert.True(recordFails.IsFailure);
        }
        finally
        {
            await database.ExecuteSqlAsync("ALTER TABLE outbox_hidden RENAME TO outbox_messages");
        }

        await AssertStoredAsync(gateway, giver.Id, taker.Id, giverItems: Items, takerItems: 0);

        // Nothing stops it.
        var trade = Trade();
        var committed = await gateway.SaveTogetherAsync(after, [trade], CancellationToken.None);
        Assert.True(committed.IsSuccess, committed.IsFailure ? committed.Error.Message : null);
        await AssertStoredAsync(gateway, giver.Id, taker.Id, giverItems: 0, takerItems: Items);

        // The answer to that commit was lost: the retry finds the record already stored and still succeeds.
        var retried = await gateway.SaveTogetherAsync([.. committed.Value], [trade], CancellationToken.None);
        Assert.True(retried.IsSuccess, retried.IsFailure ? retried.Error.Message : null);
        await AssertStoredAsync(gateway, giver.Id, taker.Id, giverItems: 0, takerItems: Items);
    }

    private static async Task AssertStoredAsync(
        EfCharacterPersistenceGateway gateway,
        Guid giver,
        Guid taker,
        int giverItems,
        int takerItems
    )
    {
        var first = await gateway.LoadAsync(giver, CancellationToken.None);
        var second = await gateway.LoadAsync(taker, CancellationToken.None);
        Assert.Equal(giverItems, Count(first.Value));
        Assert.Equal(takerItems, Count(second.Value));
    }

    private static (CharacterRecord Giver, CharacterRecord Taker) Pair() =>
        (
            Holding(TestData.Character(), Items),
            Holding(TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "zoe", nameDisplay: "Zoe"), 0)
        );

    private static CharacterRecord Holding(CharacterRecord character, int amount) =>
        character.WithState(
            character.State with
            {
                Inventory = amount == 0 ? [] : [new InventorySlotState(0, TestData.ItemId, amount)],
            },
            character.ContentRevision,
            TestData.Updated,
            null
        );

    private static int Count(CharacterRecord record) => record.State.Inventory.Sum(slot => slot.Amount);

    private static OutboxMessage Trade() =>
        new(Guid.CreateVersion7(), "trade.committed", "{}", TestData.Updated, ProcessedAt: null, Attempts: 0);
}
