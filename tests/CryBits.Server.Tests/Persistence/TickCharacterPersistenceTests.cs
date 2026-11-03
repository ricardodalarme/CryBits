using CryBits.Core.Time;
using CryBits.Persistence.EntityFrameworkCore.Workers;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Durability;

public sealed class TickCharacterPersistenceTests
{
    private static readonly TickRate ThirtyHertz = new(30);

    [Fact]
    public void BeginTickSetsTheDebounceOriginInsteadOfTickZero()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();

        persistence.BeginTick(new Tick(10));
        Assert.True(persistence.TryEnqueue(in snapshot));

        Assert.Equal(0, persistence.Pump(new Tick(39)).Enqueued);
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Single(worker.Enqueued);
    }

    [Fact]
    public void BeginTickRejectsANonMonotonicTick()
    {
        var persistence = NewPersistence(new FakeWorker(), metrics: null);
        persistence.BeginTick(new Tick(10));

        Assert.Throws<InvalidOperationException>(() => persistence.BeginTick(new Tick(9)));
    }

    [Fact]
    public void RebindingACharacterByItsIdentityDoesNotGrowTheBindingTable()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        Assert.Equal(1, persistence.BoundCharacterCount);

        // A reconnect hands over the same durable character under a fresh spawn key.
        var reconnectKey = new CryBits.Core.Ids.EntityKey(Guid.CreateVersion7());
        persistence.BindCharacter(reconnectKey, record);

        Assert.Equal(1, persistence.BoundCharacterCount);

        var oldKeySnapshot = PersistenceTestKit.Snapshot();
        Assert.False(persistence.TryEnqueue(in oldKeySnapshot));

        persistence.BeginTick(Tick.Zero);
        var newKeySnapshot = PersistenceTestKit.Snapshot(key: reconnectKey);
        Assert.True(persistence.TryEnqueue(in newKeySnapshot));
    }

    [Fact]
    public void UnbindingACharacterStopsSavingItAndReleasesTheSlot()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);

        Assert.True(persistence.UnbindCharacter(PersistenceTestKit.Key));
        Assert.False(persistence.UnbindCharacter(PersistenceTestKit.Key));
        Assert.Equal(0, persistence.BoundCharacterCount);

        var snapshot = PersistenceTestKit.Snapshot();
        Assert.False(persistence.TryEnqueue(in snapshot));

        persistence.BindCharacter(PersistenceTestKit.Key, record);
        Assert.True(persistence.UnbindCharacter(record.Id));
        Assert.Equal(0, persistence.BoundCharacterCount);
    }

    [Fact]
    public async Task FlushSealsTheBoundaryAgainstLaterTicks()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();
        persistence.TryEnqueue(in snapshot);

        Assert.True(await persistence.FlushAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        // The documented order is: stop the tick driver, then flush. A stray later tick is ignored.
        persistence.BeginTick(new Tick(100));
        Assert.False(persistence.TryEnqueue(in snapshot));
        Assert.False(persistence.RequestSave(PersistenceTestKit.Record(), CharacterSavePriority.Disconnect));

        var pump = persistence.Pump(new Tick(100));

        Assert.Equal(0, pump.Enqueued);
        Assert.Equal(0, pump.Deferred);
        Assert.Single(worker.Enqueued);
    }

    [Fact]
    public void QueueDepthIsReportedAndDegradedIsPropagated()
    {
        var worker = new FakeWorker { Accept = false };
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();
        persistence.TryEnqueue(in snapshot);

        var pump = persistence.Pump(new Tick(30));

        Assert.Equal(1, pump.Deferred);
        Assert.Equal(1, pump.Rejected);
        Assert.Equal(1, metrics.QueuedCount);
        Assert.Equal(persistence.IsDegraded, pump.Degraded);
    }

    [Fact]
    public void UnboundCharacterSnapshotIsRefused()
    {
        var worker = new FakeWorker();
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        var snapshot = PersistenceTestKit.Snapshot();

        Assert.False(persistence.TryEnqueue(in snapshot));
        Assert.Equal(1, metrics.RejectedCount);
        Assert.Empty(worker.Enqueued);
    }

    [Fact]
    public void BoundSnapshotIsDebouncedThenHandedToTheWorker()
    {
        var worker = new FakeWorker();
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        var snapshot = PersistenceTestKit.Snapshot();

        Assert.True(persistence.TryEnqueue(in snapshot));
        Assert.Equal(1, persistence.Queue.Count);

        var beforeDebounce = persistence.Pump(new Tick(29));
        Assert.Equal(0, beforeDebounce.Enqueued);
        Assert.Equal(1, beforeDebounce.Deferred);

        var due = persistence.Pump(new Tick(30));
        Assert.Equal(1, due.Enqueued);
        Assert.Equal(0, due.Deferred);
        Assert.Single(worker.Enqueued);
        Assert.False(worker.Enqueued[0].DisconnectPriority);
        Assert.Equal(90, worker.Enqueued[0].Record.State.Vitals.Hp);
        Assert.Equal(record.Id, worker.Enqueued[0].Record.Id);
        Assert.Equal(record.Version, worker.Enqueued[0].Record.Version);
    }

    [Fact]
    public void DisconnectRequestBypassesTheDebounceWindow()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();

        Assert.True(persistence.RequestSave(record, CharacterSavePriority.Disconnect));

        var result = persistence.Pump(Tick.Zero);

        Assert.Equal(1, result.Enqueued);
        Assert.True(worker.Enqueued[0].DisconnectPriority);
    }

    [Fact]
    public void AProjectionOutlivesTheBindingUntilTheDrainSaveConsumesIt()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);

        persistence.BeginTick(new Tick(10));
        var snapshot = PersistenceTestKit.Snapshot(hp: 17);
        Assert.True(persistence.TryEnqueue(in snapshot));

        // The tick releases a disconnecting observer, and unbinds its character, before the session drain
        // enqueues the save. The drain must still write the simulated state, not the selection-time record.
        Assert.True(persistence.UnbindCharacter(PersistenceTestKit.Key));

        var spawn = CharacterStateMapper.ToSpawn(record, PersistenceTestKit.Key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        Assert.True(
            persistence.RequestSave(
                CharacterStateMapper.ToSnapshot(spawn.Value),
                CharacterSavePriority.Disconnect));

        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        var queued = Assert.Single(worker.Enqueued);
        Assert.Equal(17, queued.Record.State.Vitals.Hp);
        Assert.True(queued.DisconnectPriority);
    }

    [Fact]
    public void AProjectionFailureIsCountedAndDoesNotQueueARow()
    {
        var worker = new FakeWorker();
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        var snapshot = PersistenceTestKit.Snapshot(classId: new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ClassDefinition>(Guid.CreateVersion7()));

        Assert.False(persistence.TryEnqueue(in snapshot));
        Assert.Equal(1, metrics.ProjectionFailureCount);
        Assert.Equal(0, persistence.Queue.Count);
    }

    [Fact]
    public void WorkerBackpressureIsRetriedAndReported()
    {
        var worker = new FakeWorker { Accept = false };
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        var snapshot = PersistenceTestKit.Snapshot();

        Assert.True(persistence.TryEnqueue(in snapshot));

        var result = persistence.Pump(new Tick(30));

        Assert.Equal(0, result.Enqueued);
        Assert.Equal(1, result.Rejected);
        Assert.Equal(1, result.Deferred);
        Assert.Equal(1, metrics.RejectedCount);
    }

    [Fact]
    public void RefusedSnapshotIsRetriedOnTheNextPump()
    {
        var worker = new FakeWorker { Accept = false };
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        var snapshot = PersistenceTestKit.Snapshot();

        persistence.TryEnqueue(in snapshot);
        persistence.Pump(new Tick(30));
        Assert.Equal(1, persistence.Queue.Count);

        worker.Accept = true;
        var retried = persistence.Pump(new Tick(31));

        Assert.Equal(1, retried.Enqueued);
        Assert.Equal(0, persistence.Queue.Count);
    }

    [Fact]
    public async Task FlushFailureMarksTheBoundaryDegraded()
    {
        var worker = new FakeWorker { FlushResult = false };
        using var metrics = new PersistenceMetrics();
        var persistence = NewPersistence(worker, metrics);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();
        persistence.TryEnqueue(in snapshot);

        var flushed = await persistence.FlushAsync(
            TimeSpan.FromSeconds(1),
            TestContext.Current.CancellationToken);

        Assert.False(flushed);
        Assert.True(persistence.IsDegraded);
        Assert.Equal(1, metrics.FailedFlushCount);
        Assert.Single(worker.Enqueued);
        Assert.True(worker.Enqueued[0].DisconnectPriority);
    }

    [Fact]
    public async Task FlushDrainsEveryQueuedSnapshot()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();
        persistence.TryEnqueue(in snapshot);

        var flushed = await persistence.FlushAsync(
            TimeSpan.FromSeconds(1),
            TestContext.Current.CancellationToken);

        Assert.True(flushed);
        Assert.False(persistence.IsDegraded);
        Assert.Equal(0, persistence.Queue.Count);
        Assert.Equal(1, worker.FlushCount);
        Assert.Single(worker.Enqueued);
        Assert.True(worker.Enqueued[0].DisconnectPriority);
    }

    [Fact]
    public async Task A_flush_the_worker_refuses_returns_false_and_keeps_the_snapshot()
    {
        var worker = new FakeWorker { Accept = false };
        var persistence = NewPersistence(worker, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var snapshot = PersistenceTestKit.Snapshot();
        Assert.True(persistence.TryEnqueue(in snapshot));

        var flushed = await persistence.FlushAsync(
            TimeSpan.FromSeconds(1),
            TestContext.Current.CancellationToken);

        // The handover refused the snapshot, so the flush is incomplete: the boundary stays sealed and
        // degraded, and the pending snapshot is still there instead of being silently dropped.
        Assert.False(flushed);
        Assert.True(persistence.IsDegraded);
        Assert.Equal(1, persistence.Queue.Count);
        Assert.Empty(worker.Enqueued);

        // Sealed: a tick after the failed flush cannot re-open the boundary.
        Assert.Equal(0, persistence.Pump(new Tick(500)).Enqueued);
        Assert.Equal(1, persistence.Queue.Count);
    }

    [Fact]
    public async Task NoDatabaseCallRunsOnTheTickThread()
    {
        var record = PersistenceTestKit.Record();
        var repository = new FakeCharacterRepository();
        repository.Characters[record.Id] = record;

        var worker = new CharacterPersistenceWorker(
            new RepositoryGateway(repository),
            new CharacterPersistenceWorkerOptions { Debounce = TimeSpan.Zero, IdlePollInterval = TimeSpan.FromMilliseconds(2) });

        var seam = new WorkerSeam(worker);
        var persistence = NewPersistence(seam, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        var snapshot = PersistenceTestKit.Snapshot();
        Assert.True(persistence.TryEnqueue(in snapshot));

        using var lifetime = new CancellationTokenSource();
        var workerLoop = worker.RunAsync(lifetime.Token);

        var tickThread = new Thread(() => persistence.Pump(new Tick(30))) { Name = "simulation-tick" };
        tickThread.Start();
        tickThread.Join();

        // Bounded wait: the worker has a zero debounce window and a two-millisecond idle poll.
        for (var attempt = 0; attempt < 2_000 && worker.SavedCount == 0; attempt++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        lifetime.Cancel();
        await workerLoop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(1, worker.SavedCount);
        Assert.False(repository.ObservedTickThread);
        Assert.False(persistence.IsDegraded);
    }

    private static TickCharacterPersistence NewPersistence(
        CryBits.Server.Persistence.ICharacterPersistenceWorker worker,
        PersistenceMetrics? metrics) =>
        new(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { Capacity = 16, DebounceSeconds = 1 },
            metrics: metrics);

    private sealed class FakeWorker : CryBits.Server.Persistence.ICharacterPersistenceWorker
    {
        public List<(CharacterRecord Record, bool DisconnectPriority)> Enqueued { get; } = [];

        public bool Accept { get; set; } = true;

        public bool FlushResult { get; set; } = true;

        public int SavedCount => 0;

        public int FailedCount => 0;

        public int FlushCount { get; private set; }

        public Task RunAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority)
        {
            if (!Accept)
            {
                return false;
            }

            Enqueued.Add((record, disconnectPriority));
            return true;
        }

        public Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            FlushCount++;
            return Task.FromResult(FlushResult);
        }
    }

    private sealed class WorkerSeam : CryBits.Server.Persistence.ICharacterPersistenceWorker
    {
        private readonly CharacterPersistenceWorker _worker;

        public WorkerSeam(CharacterPersistenceWorker worker) => _worker = worker;

        public int SavedCount => _worker.SavedCount;

        public int FailedCount => _worker.FailedCount;

        public Task RunAsync(CancellationToken cancellationToken) => _worker.RunAsync(cancellationToken);

        public bool TryEnqueue(CharacterRecord record, bool disconnectPriority) =>
            _worker.TryEnqueue(
                record,
                disconnectPriority ? CharacterSnapshotPriority.Disconnect : CharacterSnapshotPriority.Dirty);

        public async Task<bool> FlushAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            var result = await _worker.FlushAsync(timeout, cancellationToken).ConfigureAwait(false);
            return result.IsComplete;
        }
    }

    private sealed class RepositoryGateway : ICharacterPersistenceGateway
    {
        private readonly FakeCharacterRepository _repository;

        public RepositoryGateway(FakeCharacterRepository repository) => _repository = repository;

        public Task<CryBits.Core.Results.Result<CharacterRecord>> LoadAsync(
            Guid characterId,
            CancellationToken cancellationToken) =>
            _repository.GetAsync(characterId, cancellationToken);

        public Task<CryBits.Core.Results.Result<CharacterRecord>> SaveAsync(
            CharacterRecord record,
            long expectedVersion,
            CancellationToken cancellationToken) =>
            _repository.UpdateAsync(record, expectedVersion, cancellationToken);
    }
}
