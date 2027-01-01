using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Records;
#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using CryBits.Persistence.Tests.Models;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// The character persistence worker's debounce, priority, conflict, and shutdown behavior.
/// </summary>
public sealed class CharacterPersistenceWorkerTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task WaitingSnapshotsOfOneCharacter_BecomeOneWrite()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway);

        for (var level = 1; level <= 3; level++)
        {
            var snapshot = character.WithState(
                character.State with
                {
                    Level = level,
                },
                character.ContentRevision,
                TestData.Updated,
                null
            );
            Assert.True(worker.TryEnqueue(snapshot, CharacterSnapshotPriority.Dirty));
        }

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        var save = Assert.Single(gateway.Saves);
        Assert.Equal(3, save.Record.State.Level);
        Assert.Equal(1, worker.SavedCount);
    }

    [Fact]
    public async Task ACharacterThatKeepsChanging_IsStillWritten()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway);
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        // Snapshots arrive faster than any waiting time, the way a fighting character produces them.
        for (var level = 1; level <= 100 && worker.SavedCount == 0; level++)
        {
            var snapshot = character.WithState(
                character.State with
                {
                    Level = level,
                },
                character.ContentRevision,
                TestData.Updated,
                null
            );
            Assert.True(worker.TryEnqueue(snapshot, CharacterSnapshotPriority.Dirty));
            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        }

        var written = worker.SavedCount;
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);

        Assert.True(written > 0, "Two seconds of changes were never written.");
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
            var worker = CreateWorker(gateway);
            using var stop = new CancellationTokenSource();
            var run = worker.RunAsync(stop.Token);

            Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
            var flush = await worker.FlushAsync(WaitLimit);

            Assert.True(flush.IsComplete);
            Assert.True(
                worker.SavedCount == 1,
                $"Attempt {attempt}: the flush completed before the snapshot was written."
            );
            await stop.CancelAsync();
            await run.WaitAsync(WaitLimit);
        }
    }

    [Fact]
    public async Task Flush_ReportsATimeoutWhenASaveDoesNotFinish()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeSave = _ => release.Task;
        var worker = CreateWorker(gateway);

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
            updatedAt: TestData.Created.AddMinutes(30)
        );
        gateway.Seed(newer);
        gateway.ConflictOn(1);
        var outcomes = new List<CharacterPersistenceOutcome>();
        var worker = CreateWorker(gateway, outcomes.Add);

        var staleSnapshot = stale.WithState(
            stale.State with
            {
                Level = 2,
                PlayedTicks = 6000,
            },
            stale.ContentRevision,
            TestData.Updated,
            TestData.Updated
        );
        Assert.True(worker.TryEnqueue(staleSnapshot, CharacterSnapshotPriority.Shutdown));

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Contains(outcomes, outcome =>
            outcome.Disposition == CharacterPersistenceDisposition.MergedAfterConflict
        );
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
        var worker = CreateWorker(gateway);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
        // Long enough for a second attempt on a busy machine.
        var outage = await worker.FlushAsync(TimeSpan.FromSeconds(2));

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
        var worker = CreateWorker(gateway);
        var played = character.WithState(
            character.State with
            {
                Level = 9,
            },
            character.ContentRevision,
            TestData.Updated,
            TestData.Updated
        );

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
        var worker = CreateWorker(gateway, outcomes.Add);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Shutdown));
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(1, flush.Failed);
        Assert.Contains(outcomes, outcome =>
            outcome.Disposition == CharacterPersistenceDisposition.Failed
            && outcome.Error?.Code == PersistenceErrors.Conflict
        );
        Assert.Equal(1, gateway.Stored(character.Id).Version);
    }

    [Fact]
    public async Task OnlyOneSaveRunsPerCharacterAtATime()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var firstSaveStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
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

        var worker = CreateWorker(gateway);
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
        await firstSaveStarted.Task.WaitAsync(WaitLimit);

        var second = (character with { Version = 1 }).WithState(
            character.State with
            {
                Level = 4,
            },
            character.ContentRevision,
            TestData.Updated,
            null
        );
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
    public void Capacity_RefusesARoutineSnapshotAndKeepsWhatItAccepted()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var worker = CreateWorker(gateway, capacity: 1);

        Assert.True(worker.TryEnqueue(TestData.Character(), CharacterSnapshotPriority.Dirty));
        Assert.False(
            worker.TryEnqueue(
                TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "other", nameDisplay: "Other"),
                CharacterSnapshotPriority.Periodic
            )
        );
    }

    [Theory]
    [InlineData(CharacterSnapshotPriority.Shutdown)]
    [InlineData(CharacterSnapshotPriority.Disconnect)]
    public async Task Capacity_Full_AcceptsSomeoneLeaving_AndDropsNobody(CharacterSnapshotPriority priority)
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var dirty = TestData.Character();
        var urgent = TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "other", nameDisplay: "Other");
        gateway.Seed(dirty);
        gateway.Seed(urgent);
        var worker = CreateWorker(gateway, capacity: 1);

        Assert.True(worker.TryEnqueue(dirty, CharacterSnapshotPriority.Dirty));
        Assert.True(worker.TryEnqueue(urgent, priority));

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        Assert.Equal(new[] { dirty.Id, urgent.Id }.Order(), gateway.Saves.Select(save => save.Record.Id).Order());
    }

    [Fact]
    public async Task ANewerSnapshot_ReplacesAWaitingUrgentOne()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        var worker = CreateWorker(gateway);

        Assert.True(
            worker.TryEnqueue(
                character.WithState(
                    character.State with
                    {
                        Level = 2,
                    },
                    character.ContentRevision,
                    TestData.Updated,
                    null
                ),
                CharacterSnapshotPriority.Disconnect
            )
        );
        Assert.True(
            worker.TryEnqueue(
                character.WithState(
                    character.State with
                    {
                        Level = 9,
                    },
                    character.ContentRevision,
                    TestData.Updated,
                    null
                ),
                CharacterSnapshotPriority.Dirty
            )
        );
        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete);
        var save = Assert.Single(gateway.Saves);
        Assert.Equal(9, save.Record.State.Level);
    }

    [Fact]
    public async Task Flush_BoundsGlobalSaveConcurrency()
    {
        const int CharacterCount = 40;
        const int MaxConcurrentSaves = 4;

        var gateway = new FakeCharacterPersistenceGateway();
        var characters = new CharacterRecord[CharacterCount];
        for (var index = 0; index < CharacterCount; index++)
        {
            var bytes = new byte[16];
            BitConverter.GetBytes(index).CopyTo(bytes, 0);
            bytes[15] = 0x5a;
            var record = TestData.Character(
                id: new Guid(bytes),
                nameNormalized: $"character-{index}",
                nameDisplay: $"Character {index}"
            );
            characters[index] = record;
            gateway.Seed(record);
        }

        var active = 0;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.BeforeSave = _ =>
        {
            if (Interlocked.Increment(ref active) >= MaxConcurrentSaves)
            {
                barrier.TrySetResult();
            }

            return barrier.Task;
        };

        var worker = CreateWorker(gateway, capacity: CharacterCount, maxConcurrentSaves: MaxConcurrentSaves);
        foreach (var character in characters)
        {
            Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Shutdown));
        }

        var flush = await worker.FlushAsync(WaitLimit);

        Assert.True(flush.IsComplete, "Every snapshot should be written before the flush deadline.");
        Assert.Equal(CharacterCount, gateway.Saves.Count);
        Assert.Equal(MaxConcurrentSaves, gateway.MaxConcurrentSaves);
    }

    [Fact]
    public async Task SuccessiveSnapshotsAtTheSameServerVersion_AreBothStored()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character(version: 0);
        gateway.Seed(character);
        var first = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var second = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var outcomes = 0;
        var worker = CreateWorker(gateway, observer: outcome =>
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
            character.State with
            {
                Level = 6,
                PlayedTicks = 1000,
            },
            character.ContentRevision,
            TestData.Updated,
            null
        );
        Assert.True(worker.TryEnqueue(firstSnapshot, CharacterSnapshotPriority.Dirty));
        Assert.Equal(CharacterPersistenceDisposition.Saved, (await first.Task.WaitAsync(WaitLimit)).Disposition);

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
            null
        );
        Assert.True(worker.TryEnqueue(secondSnapshot, CharacterSnapshotPriority.Dirty));
        Assert.Equal(CharacterPersistenceDisposition.Saved, (await second.Task.WaitAsync(WaitLimit)).Disposition);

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
        var worker = CreateWorker(gateway);
        using var stop = new CancellationTokenSource();

        var run = worker.RunAsync(stop.Token);
        await stop.CancelAsync();

        await run.WaitAsync(WaitLimit);
    }

    [Fact]
    public async Task RunAsync_CannotStartTwice()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var worker = CreateWorker(gateway);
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
                Capacity = 16,
                FlushTimeout = WaitLimit,
                IdlePollInterval = TimeSpan.FromMilliseconds(5),
            }
        );

        var snapshot = character.WithState(
            character.State with
            {
                Level = 8,
                PlayedTicks = 4200,
            },
            character.ContentRevision,
            TestData.Updated,
            TestData.Updated
        );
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
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var second = new TaskCompletionSource<CharacterPersistenceOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var outcomes = 0;
        var worker = new CharacterPersistenceWorker(
            EfCharacterPersistenceGateway.For(PersistenceProvider.Sqlite, database.ConnectionString),
            new CharacterPersistenceWorkerOptions
            {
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
            }
        );
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        Assert.True(
            worker.TryEnqueue(
                character.WithState(
                    character.State with
                    {
                        Level = 6,
                        PlayedTicks = 1000,
                    },
                    character.ContentRevision,
                    TestData.Updated,
                    null
                ),
                CharacterSnapshotPriority.Dirty
            )
        );
        Assert.Equal(CharacterPersistenceDisposition.Saved, (await first.Task.WaitAsync(WaitLimit)).Disposition);

        Assert.True(
            worker.TryEnqueue(
                character.WithState(
                    character.State with
                    {
                        Level = 7,
                        PlayedTicks = 2000,
                    },
                    character.ContentRevision,
                    TestData.Updated.AddMinutes(1),
                    null
                ),
                CharacterSnapshotPriority.Dirty
            )
        );
        Assert.Equal(CharacterPersistenceDisposition.Saved, (await second.Task.WaitAsync(WaitLimit)).Disposition);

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
        var worker = CreateWorker(gateway);
        using var stop = new CancellationTokenSource();

        var run = worker.RunAsync(stop.Token);
        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);
        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Dirty));

        Assert.Empty(gateway.Saves);
    }

    [Fact]
    public async Task Forget_evicts_cached_version_after_drain_and_relogin_uses_fresh_db_version()
    {
        var gateway = new FakeCharacterPersistenceGateway();
        var character = TestData.Character();
        gateway.Seed(character);
        using var worker = CreateWorker(gateway);
        using var stop = new CancellationTokenSource();
        var run = worker.RunAsync(stop.Token);

        // Save once so the worker caches version 2.
        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Dirty));
        await WaitForAsync(() => worker.SavedCount == 1);
        Assert.Equal(1, worker.TrackedVersionCount);

        // Enqueue disconnect save and forget while pending -> evicted once drained.
        Assert.True(worker.TryEnqueue(character, CharacterSnapshotPriority.Disconnect));
        worker.Forget(character.Id);
        await WaitForAsync(() => worker.SavedCount == 2 && !worker.HasPending(character.Id));
        Assert.Equal(0, worker.TrackedVersionCount);

        // Re-login loads the latest version from the database (version 3) and saves without conflict.
        var reloaded = (await gateway.LoadAsync(character.Id, CancellationToken.None)).Value;
        Assert.Equal(character.Version + 2, reloaded.Version);
        Assert.True(worker.TryEnqueue(reloaded, CharacterSnapshotPriority.Dirty));
        await WaitForAsync(() => worker.SavedCount == 3);
        Assert.Equal(0, worker.FailedCount);

        // Immediate Forget when idle evicts synchronously.
        worker.Forget(character.Id);
        Assert.Equal(0, worker.TrackedVersionCount);

        await stop.CancelAsync();
        await run.WaitAsync(WaitLimit);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow + WaitLimit;
        while (!condition() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(5);
        }

        Assert.True(condition());
    }

    private static CharacterPersistenceWorker CreateWorker(
        FakeCharacterPersistenceGateway gateway,
        Action<CharacterPersistenceOutcome>? observer = null,
        int capacity = 16,
        int maxConcurrentSaves = 8
    ) =>
        new(
            gateway,
            new CharacterPersistenceWorkerOptions
            {
                Capacity = capacity,
                MaxConcurrentSaves = maxConcurrentSaves,
                FlushTimeout = WaitLimit,
                IdlePollInterval = TimeSpan.FromMilliseconds(5),
            },
            observer: observer
        );
}
