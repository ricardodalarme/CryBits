using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Models;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The character persistence worker's debounce, priority, conflict, and shutdown behavior.
/// </summary>
public sealed class CharacterPersistenceWorkerTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Debounce_CoalescesDirtySnapshotsIntoOneWrite()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMilliseconds(50));

        for (var level = 1; level <= 3; level++)
        {
            var snapshot = character.WithState(
                character.State with { Level = level },
                character.ContentRevision,
                TestData.Updated,
                null);
            Assert.True(worker.TryEnqueue(snapshot, CharacterSnapshotPriority.Dirty));
        }

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        var save = Assert.Single(gateway.Saves);
        Assert.Equal(3, save.Record.State.Level);
        Assert.Equal(1, worker.SavedCount);
    }

    [Fact]
    public async Task Disconnect_BypassesTheDebounce()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var saved = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = CreateWorker(
            gateway,
            debounce: TimeSpan.FromSeconds(30),
            observer: outcome => saved.TrySetResult(outcome));
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));

        var outcome = await saved.Task.WaitAsync(WaitLimit);
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.Equal(CharacterPersistenceDisposition.Saved, outcome.Disposition);
        Assert.Single(gateway.Saves);
    }

    [Fact]
    public async Task ShutdownFlush_WritesASnapshotTheRunningLoopIsTakingFromTheQueue()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);

        // The flush has to land while the loop is between waking up and scheduling the snapshot. That window
        // cannot be held open from outside, so the race is offered many times.
        for (var attempt = 0; attempt < 2_000; attempt++)
        {
            var worker = CreateWorker(gateway, debounce: TimeSpan.Zero);
            using var stop = new CancellationTokenSource();
            var run = worker.RunAsync(stop.Token);

            Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
            var flush = await worker.FlushAsync(WaitLimit);

            Assert.True(flush.IsComplete);
            Assert.True(worker.SavedCount == 1, $"Attempt {attempt}: the flush completed before the snapshot was written.");
            await stop.CancelAsync();
            await run.WaitAsync(WaitLimit);
        }
    }

    [Fact]
    public async Task ShutdownFlush_WritesSnapshotsThatAreStillDebouncing()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMinutes(5));

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Dirty));
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(1, flush.Saved);
        Assert.Single(gateway.Saves);
    }

    [Fact]
    public async Task Flush_ReportsATimeoutWhenASaveDoesNotFinish()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeSave = _ => release.Task;
        var worker = CreateWorker(gateway, debounce: TimeSpan.Zero);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Dirty));
        var flush = await worker.FlushAsync(TimeSpan.FromMilliseconds(100));

        Assert.True(flush.TimedOut);
        Assert.True(flush.Pending > 0);

        release.SetResult();
        var drained = await worker.FlushAsync(WaitLimit);
        Assert.True(drained.IsComplete);
    }

    [Fact]
    public async Task Conflict_MergesOnlySafeFields()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var stale = TestData.Character(version: 0);
        var newer = TestData.Character(
            version: 5,
            state: TestData.State() with
            {
                Level = 20,
                PlayedTicks = 5000,
                LastSeenAt = TestData.Created.AddMinutes(30),
            },
            updatedAt: TestData.Created.AddMinutes(30));
        gateway.Seed(newer);
        gateway.ConflictOn(1);
        var outcomes = new List<CharacterPersistenceOutcome>();
        var worker = CreateWorker(gateway, TimeSpan.Zero, outcomes.Add);

        var staleSnapshot = stale.WithState(
            stale.State with { Level = 2, PlayedTicks = 6000 },
            stale.ContentRevision,
            TestData.Updated,
            TestData.Updated);
        Assert.True(worker.TryEnqueue(staleSnapshot, CharacterSnapshotPriority.Shutdown));

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Contains(outcomes, outcome =>
            outcome.Disposition == CharacterPersistenceDisposition.MergedAfterConflict);
        var stored = gateway.Stored(stale.Id);
        Assert.Equal(20, stored.State.Level);
        Assert.Equal(6000, stored.State.PlayedTicks);
        Assert.Equal(newer.Version + 1, stored.Version);
        Assert.Equal(TestData.Updated, stored.LastSeenAt);
    }

    [Fact]
    public async Task AFailedSave_StaysPendingUntilItIsStored()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        gateway.FailSaves = int.MaxValue;
        var worker = CreateWorker(gateway, TimeSpan.Zero);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
        var outage = await worker.FlushAsync(TimeSpan.FromMilliseconds(300));

        Assert.False(outage.IsComplete);
        Assert.True(outage.Failed > 1);
        Assert.True(worker.HasPending(character.Id));
        Assert.Equal(1, worker.FailingCount);

        gateway.FailSaves = 0;
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(0, worker.FailingCount);
        Assert.Equal(1, gateway.Stored(character.Id).Version);
        Assert.False(worker.HasPending(character.Id));
    }

    [Fact]
    public async Task ASaveThatLostItsAnswer_IsWrittenAgainInFull()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        gateway.LoseAnswers = 1;
        var worker = CreateWorker(gateway, TimeSpan.Zero);
        var played = character.WithState(
            character.State with { Level = 9 },
            character.ContentRevision,
            TestData.Updated,
            TestData.Updated);

        Assert.True(worker.TryEnqueue(played, CharacterSnapshotPriority.Disconnect));
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(9, gateway.Stored(character.Id).State.Level);
        Assert.Equal(2, gateway.Stored(character.Id).Version);
    }

    [Fact]
    public async Task ASecondConflict_IsReportedAndRetried()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        gateway.ConflictOn(1, 2);
        var outcomes = new List<CharacterPersistenceOutcome>();
        var worker = CreateWorker(gateway, TimeSpan.Zero, outcomes.Add);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Shutdown));
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(1, flush.Failed);
        Assert.Contains(outcomes, outcome =>
            outcome.Disposition == CharacterPersistenceDisposition.Failed
            && outcome.Error?.Code == PersistenceErrors.Conflict);
        Assert.Equal(1, gateway.Stored(character.Id).Version);
    }

    [Fact]
    public async Task OnlyOneSaveRunsPerCharacterAtATime()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var firstSaveStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeSave = saveNumber =>
        {
            if (saveNumber == 1)
            {
                firstSaveStarted.TrySetResult(true);
                return releaseFirst.Task;
            }

            return Task.CompletedTask;
        };

        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMilliseconds(10));
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
        await firstSaveStarted.Task.WaitAsync(WaitLimit);

        var second = (character with { Version = 1 }).WithState(
            character.State with { Level = 4 },
            character.ContentRevision,
            TestData.Updated,
            null);
        Assert.True(worker.TryEnqueue(second, CharacterSnapshotPriority.Disconnect));

        releaseFirst.SetResult();
        var flush = await worker.FlushAsync(WaitLimit);
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(2, gateway.Saves.Count);
        Assert.Equal(1, gateway.MaxConcurrentSaves);
        Assert.Equal(4, gateway.Stored(character.Id).State.Level);
    }

    [Fact]
    public void Capacity_DropsPeriodicSnapshotsFirst()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var worker = CreateWorker(gateway, TimeSpan.Zero, capacity: 1);

        Assert.True(worker.TryEnqueue(TestData.Character(), CharacterSnapshotPriority.Dirty));
        Assert.False(worker.TryEnqueue(
            TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "other", nameDisplay: "Other"),
            CharacterSnapshotPriority.Periodic));
    }

    [Theory]
    [InlineData(CharacterSnapshotPriority.Shutdown)]
    [InlineData(CharacterSnapshotPriority.Disconnect)]
    public async Task Capacity_FullDirtyQueue_AcceptsTheUrgentSnapshot(CharacterSnapshotPriority priority)
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var dirty = TestData.Character();
        var urgent = TestData.Character(
            id: TestData.OtherCharacterId,
            nameNormalized: "other",
            nameDisplay: "Other");
        gateway.Seed(dirty);
        gateway.Seed(urgent);
        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMinutes(5), capacity: 1);

        Assert.True(worker.TryEnqueue(dirty, CharacterSnapshotPriority.Dirty));
        Assert.True(worker.TryEnqueue(urgent, priority));

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        var save = Assert.Single(gateway.Saves);
        Assert.Equal(urgent.Id, save.Record.Id);
    }

    [Fact]
    public async Task ALowerPrioritySnapshot_DoesNotReplaceADueHigherPriorityOne()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMinutes(5));
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        var higher = character.WithState(
            character.State with { Level = 9 },
            character.ContentRevision,
            TestData.Updated,
            null);
        Assert.True(worker.TryEnqueue(higher, CharacterSnapshotPriority.Dirty));

        // Let the loop move the dirty snapshot out of the queue and into the due set.
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        var lower = character.WithState(
            character.State with { Level = 2 },
            character.ContentRevision,
            TestData.Updated,
            null);
        Assert.True(worker.TryEnqueue(lower, CharacterSnapshotPriority.Periodic));
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        var flush = await worker.FlushAsync(WaitLimit);
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        var save = Assert.Single(gateway.Saves);
        Assert.Equal(9, save.Record.State.Level);
    }

    [Fact]
    public async Task Flush_BoundsGlobalSaveConcurrency()
    {
        const int characterCount = 40;
        const int maxConcurrentSaves = 4;

        var gateway = new FakeCharacterPersistenceGateway();
        var characters = new CharacterRecord[characterCount];
        for (var index = 0; index < characterCount; index++)
        {
            var bytes = new byte[16];
            BitConverter.GetBytes(index).CopyTo(bytes, 0);
            bytes[15] = 0x5a;
            var record = TestData.Character(
                id: new Guid(bytes),
                nameNormalized: $"character-{index}",
                nameDisplay: $"Character {index}");
            characters[index] = record;
            gateway.Seed(record);
        }

        var active = 0;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeSave = _ =>
        {
            if (Interlocked.Increment(ref active) >= maxConcurrentSaves)
            {
                barrier.TrySetResult();
            }

            return barrier.Task;
        };

        var worker = CreateWorker(
            gateway,
            debounce: TimeSpan.Zero,
            capacity: characterCount,
            maxConcurrentSaves: maxConcurrentSaves);
        foreach (var character in characters)
        {
            Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Shutdown));
        }

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete, "Every snapshot should be written before the flush deadline.");
        Assert.Equal(characterCount, gateway.Saves.Count);
        Assert.Equal(maxConcurrentSaves, gateway.MaxConcurrentSaves);
    }

    [Fact]
    public async Task SuccessiveSnapshotsAtTheSameServerVersion_AreBothStored()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character(version: 0);
        gateway.Seed(character);
        var first = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var outcomes = 0;
        var worker = CreateWorker(
            gateway,
            debounce: TimeSpan.FromMilliseconds(10),
            observer: outcome =>
            {
                if (Interlocked.Increment(ref outcomes) == 1)
                {
                    first.TrySetResult(outcome);
                }
                else
                {
                    second.TrySetResult(outcome);
                }
            });
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        var firstSnapshot = character.WithState(
            character.State with { Level = 6, PlayedTicks = 1000 },
            character.ContentRevision,
            TestData.Updated,
            null);
        Assert.True(worker.TryEnqueue(firstSnapshot, CharacterSnapshotPriority.Dirty));
        Assert.Equal(
            CharacterPersistenceDisposition.Saved,
            (await first.Task.WaitAsync(WaitLimit)).Disposition);

        var newItem = new ContentId<ItemDefinition>(Guid.Parse("88888888-0000-0000-0000-0000000000bb"));
        var secondSnapshot = character.WithState(
            firstSnapshot.State with
            {
                Level = 7,
                PlayedTicks = 2000,
                Inventory = [new InventorySlotState(0, newItem, 9)],
            },
            character.ContentRevision,
            TestData.Updated.AddMinutes(1),
            null);
        Assert.True(worker.TryEnqueue(secondSnapshot, CharacterSnapshotPriority.Dirty));
        Assert.Equal(
            CharacterPersistenceDisposition.Saved,
            (await second.Task.WaitAsync(WaitLimit)).Disposition);

        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.Equal(2, gateway.Saves.Count);
        Assert.Equal(1, gateway.Saves[1].ExpectedVersion);
        Assert.Equal(1, gateway.Saves[1].Record.Version);

        var stored = gateway.Stored(character.Id);
        Assert.Equal(2, stored.Version);
        Assert.Equal(7, stored.State.Level);
        Assert.Equal(2000, stored.State.PlayedTicks);
        Assert.Equal(newItem, Assert.Single(stored.State.Inventory).Item);
    }

    [Fact]
    public async Task RunAsync_StopsWhenCancelled()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var worker = CreateWorker(gateway, TimeSpan.FromMinutes(5));
        using var stop = new CancellationTokenSource();

        var run = worker.RunAsync(stop.Token);
        await stop.CancelAsync();

        await run.WaitAsync(WaitLimit);
    }

    [Fact]
    public async Task RunAsync_CannotStartTwice()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var worker = CreateWorker(gateway, TimeSpan.FromMinutes(5));
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => worker.RunAsync(stop.Token));

        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);
    }

    [Fact]
    public async Task SqliteGateway_WritesTheLatestSnapshotDurably()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character();
        await database.SeedAsync(character);
        var worker = new CharacterPersistenceWorker(
            EfCharacterPersistenceGateway.For(PersistenceProvider.Sqlite, database.ConnectionString),
            new CharacterPersistenceWorkerOptions
            {
                Debounce = TimeSpan.FromMilliseconds(50),
                Capacity = 16,
                FlushTimeout = WaitLimit,
                IdlePollInterval = TimeSpan.FromMilliseconds(5),
            });

        var snapshot = character.WithState(
            character.State with { Level = 8, PlayedTicks = 4200 },
            character.ContentRevision,
            TestData.Updated,
            TestData.Updated);
        Assert.True(worker.TryEnqueue(snapshot, CharacterSnapshotPriority.Dirty));

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(1, flush.Saved);

        await using var restarted = database.CreateStore();
        var stored = await restarted.Characters.GetAsync(character.Id);
        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Message : null);
        Assert.Equal(8, stored.Value.State.Level);
        Assert.Equal(4200, stored.Value.State.PlayedTicks);
        Assert.Equal(1, stored.Value.Version);
    }

    [Fact]
    public async Task SqliteGateway_SuccessiveSnapshotsAtTheSameServerVersionAdvanceTheStoredVersion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var character = TestData.Character(version: 0);
        await database.SeedAsync(character);
        var first = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var outcomes = 0;
        var worker = new CharacterPersistenceWorker(
            EfCharacterPersistenceGateway.For(PersistenceProvider.Sqlite, database.ConnectionString),
            new CharacterPersistenceWorkerOptions
            {
                Debounce = TimeSpan.FromMilliseconds(20),
                Capacity = 16,
                MaxConcurrentSaves = 2,
                FlushTimeout = WaitLimit,
                IdlePollInterval = TimeSpan.FromMilliseconds(5),
            },
            observer: outcome =>
            {
                if (Interlocked.Increment(ref outcomes) == 1)
                {
                    first.TrySetResult(outcome);
                }
                else
                {
                    second.TrySetResult(outcome);
                }
            });
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        Assert.True(worker.TryEnqueue(
            character.WithState(
                character.State with { Level = 6, PlayedTicks = 1000 },
                character.ContentRevision,
                TestData.Updated,
                null),
            CharacterSnapshotPriority.Dirty));
        Assert.Equal(
            CharacterPersistenceDisposition.Saved,
            (await first.Task.WaitAsync(WaitLimit)).Disposition);

        Assert.True(worker.TryEnqueue(
            character.WithState(
                character.State with { Level = 7, PlayedTicks = 2000 },
                character.ContentRevision,
                TestData.Updated.AddMinutes(1),
                null),
            CharacterSnapshotPriority.Dirty));
        Assert.Equal(
            CharacterPersistenceDisposition.Saved,
            (await second.Task.WaitAsync(WaitLimit)).Disposition);

        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        await using var restarted = database.CreateStore();
        var stored = await restarted.Characters.GetAsync(character.Id);
        Assert.True(stored.IsSuccess, stored.IsFailure ? stored.Error.Message : null);
        Assert.Equal(2, stored.Value.Version);
        Assert.Equal(7, stored.Value.State.Level);
        Assert.Equal(2000, stored.Value.State.PlayedTicks);
    }

    [Fact]
    public async Task CancelledRun_DoesNotWriteAnySnapshot()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway, debounce: TimeSpan.FromMinutes(5));
        using var stop = new CancellationTokenSource();

        var run = worker.RunAsync(stop.Token);
        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Dirty));
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.Empty(gateway.Saves);
    }

    private static CharacterPersistenceWorker CreateWorker(
        FakeCharacterPersistenceGateway gateway,
        TimeSpan debounce,
        Action<CharacterPersistenceOutcome>? observer = null,
        int capacity = 16,
        int maxConcurrentSaves = 8) =>
        new(
            gateway,
            new CharacterPersistenceWorkerOptions
            {
                Debounce = debounce,
                Capacity = capacity,
                MaxConcurrentSaves = maxConcurrentSaves,
                FlushTimeout = WaitLimit,
                IdlePollInterval = TimeSpan.FromMilliseconds(5),
            },
            observer: observer);
}
