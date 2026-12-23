using CryBits.Core.Ids;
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
    public void A_trade_is_handed_over_as_one_pair_and_drops_the_older_queued_saves()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var first = PersistenceTestKit.Record();
        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(PersistenceTestKit.Key, first);
        persistence.BindCharacter(secondKey, second);
        persistence.BeginTick(new Tick(10));
        var older = PersistenceTestKit.Snapshot(hp: 17);
        Assert.True(persistence.TryEnqueue(in older));

        var item = new CryBits.Contracts.Components.ItemStack(
            new CryBits.Core.Ids.ContentId<CryBits.Content.Definitions.ItemDefinition>(Guid.CreateVersion7()), 3);
        var entry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            default,
            new Tick(10),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty.WithSlot(0, item))
        {
            // Unequipped everything earlier in the same tick.
            EquipmentA = default(CryBits.Contracts.Components.EquipmentState),
        };

        Assert.True(persistence.TryRecord(in entry));

        var trade = Assert.Single(worker.Trades);
        Assert.Empty(trade.First.State.Inventory);
        Assert.Empty(trade.First.State.Equipment);
        Assert.Equal(17, trade.First.State.Vitals.Hp);
        Assert.Equal(3, Assert.Single(trade.Second.State.Inventory).Amount);
        Assert.Equal(0, persistence.Queue.Count);

        worker.Accept = false;
        Assert.False(persistence.TryRecord(in entry));
    }

    [Fact]
    public void A_trade_with_a_character_that_cannot_be_saved_is_refused()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        persistence.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        var entry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            default, new Tick(1), PersistenceTestKit.Key, new EntityKey(Guid.CreateVersion7()), default, default);

        Assert.False(persistence.TryRecord(in entry));
        Assert.Empty(worker.Trades);
    }

    [Fact]
    public void Played_time_sums_the_interval_of_every_save()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);

        persistence.BeginTick(new Tick(10));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Equal(record.State.PlayedTicks + 10, worker.Enqueued[0].Record.State.PlayedTicks);

        persistence.BeginTick(new Tick(50));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 50)));
        Assert.Equal(1, persistence.Pump(new Tick(80)).Enqueued);
        Assert.Equal(record.State.PlayedTicks + 50, worker.Enqueued[1].Record.State.PlayedTicks);
    }

    [Fact]
    public void Played_time_survives_an_unbind_and_the_drain_save()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);

        persistence.BeginTick(new Tick(10));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Equal(record.State.PlayedTicks + 10, worker.Enqueued[0].Record.State.PlayedTicks);

        persistence.BeginTick(new Tick(70));
        Assert.True(persistence.UnbindCharacter(PersistenceTestKit.Key));

        var session = SessionSnapshot(record, PersistenceTestKit.Key);
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(70)).Enqueued);
        Assert.Equal(record.State.PlayedTicks + 70, worker.Enqueued[1].Record.State.PlayedTicks);
    }

    [Fact]
    public void A_trade_stays_pending_until_the_worker_reports_the_pair_stored()
    {
        var worker = new FakeWorker { TrackPending = true };
        var persistence = NewPersistence(worker, metrics: null);
        var first = PersistenceTestKit.Record();
        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(PersistenceTestKit.Key, first);
        persistence.BindCharacter(secondKey, second);
        persistence.BeginTick(new Tick(10));

        var trade = new CryBits.Simulation.Domain.Trade.TradeId(7);
        var entry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            trade,
            new Tick(10),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);

        Assert.True(persistence.TryRecord(in entry));
        Assert.False(persistence.IsStored(trade));

        // Enqueued is not stored: the pair is still pending and the pump must not release the event.
        persistence.Pump(new Tick(11));
        Assert.False(persistence.IsStored(trade));

        worker.CompletePendingTrades();
        persistence.Pump(new Tick(12));
        Assert.True(persistence.IsStored(trade));

        // A second trade starts pending again and is released only when its own pair is stored.
        var later = new CryBits.Simulation.Domain.Trade.TradeId(8);
        var laterEntry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            later,
            new Tick(13),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);
        Assert.True(persistence.TryRecord(in laterEntry));
        Assert.False(persistence.IsStored(later));
        persistence.Pump(new Tick(14));
        Assert.False(persistence.IsStored(later));
        worker.CompletePendingTrades();
        persistence.Pump(new Tick(15));
        Assert.True(persistence.IsStored(later));
    }

    [Fact]
    public async Task A_reconnect_waits_while_a_trade_pair_is_not_stored()
    {
        var worker = new FakeWorker { TrackPending = true };
        var persistence = NewPersistence(worker, metrics: null);
        var first = PersistenceTestKit.Record();
        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(PersistenceTestKit.Key, first);
        persistence.BindCharacter(secondKey, second);
        persistence.BeginTick(new Tick(10));

        var trade = new CryBits.Simulation.Domain.Trade.TradeId(7);
        var entry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            trade,
            new Tick(10),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);
        Assert.True(persistence.TryRecord(in entry));

        // Both traders left: the claim must wait until the pair is stored, not load the old inventory.
        Assert.True(persistence.UnbindCharacter(PersistenceTestKit.Key));
        Assert.True(persistence.UnbindCharacter(secondKey));
        Assert.True(persistence.HasPendingSave(first.Id));
        Assert.True(persistence.HasPendingSave(second.Id));

        var claims = new CryBits.Server.Characters.CharacterClaims(
            id => persistence.HasPendingSave(id),
            TimeSpan.FromSeconds(5));
        Task<IDisposable?> pendingClaim = claims.TryClaimAsync(first.Id, TestContext.Current.CancellationToken);
        Assert.False(pendingClaim.IsCompleted);

        worker.CompletePendingTrades();
        persistence.Pump(new Tick(11));
        Assert.True(persistence.IsStored(trade));
        Assert.False(persistence.HasPendingSave(first.Id));
        Assert.False(persistence.HasPendingSave(second.Id));

        using var claim = await pendingClaim.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.NotNull(claim);
    }

    [Fact]
    public void A_stuck_trade_pair_is_logged_after_the_threshold()
    {
        var worker = new FakeWorker { TrackPending = true };
        var logger = new RecordingLogger<TickCharacterPersistence>();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { Capacity = 16, DebounceSeconds = 1, StuckTradeTicks = 5 },
            logger: logger);
        var first = PersistenceTestKit.Record();
        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(PersistenceTestKit.Key, first);
        persistence.BindCharacter(secondKey, second);
        persistence.BeginTick(new Tick(10));

        var trade = new CryBits.Simulation.Domain.Trade.TradeId(7);
        var entry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            trade,
            new Tick(10),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);
        Assert.True(persistence.TryRecord(in entry));

        persistence.Pump(new Tick(14));
        Assert.Empty(logger.Messages);

        persistence.Pump(new Tick(15));
        var message = Assert.Single(logger.Messages);
        Assert.Contains("threshold 5", message, StringComparison.Ordinal);
        Assert.Contains("5 ticks", message, StringComparison.Ordinal);

        // A second pump before another full threshold does not repeat the log.
        persistence.Pump(new Tick(16));
        Assert.Single(logger.Messages);
    }

    private sealed class RecordingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    [Fact]
    public void A_drop_keeps_the_stack_with_its_owner_until_pickup()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        var pickerKey = new EntityKey(Guid.CreateVersion7());
        var picker = TestData.Character(name: "Picker", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(ownerKey, owner);
        persistence.BindCharacter(pickerKey, picker);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var zone = owner.State.Zone;
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));

        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        // Stop before the pickup: the durable owner still holds the whole stack, so nothing is lost.
        var storedOwner = worker.Enqueued[0].Record;
        Assert.Equal(2, storedOwner.State.Inventory[0].Amount);

        // The other player picks it up: one pair save moves owner minus one and picker plus one.
        var pickedInventory = CryBits.Contracts.Components.InventoryState.Empty.WithSlot(0, new CryBits.Contracts.Components.ItemStack(item, 1));
        var pickup = new CryBits.Simulation.Systems.GroundItems.ItemPickupCustody(
            zone,
            groundKey,
            pickerKey,
            new Tick(45),
            pickedInventory)
        {
            Owner = ownerKey,
            OwnerInventory = afterDrop,
            HasOwnerState = true,
        };
        Assert.True(persistence.TryRecordPickup(in pickup));

        var pair = Assert.Single(worker.Trades);
        Assert.Equal(1, pair.First.State.Inventory[0].Amount);
        Assert.Equal(1, pair.Second.State.Inventory[0].Amount);

        // Stop after the pair: the total is conserved across both characters.
        Assert.Equal(2, pair.First.State.Inventory.Sum(slot => slot.Amount) + pair.Second.State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void A_destroyed_ground_stack_releases_owner_custody()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            PersistenceTestKit.Key,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Equal(2, worker.Enqueued[0].Record.State.Inventory[0].Amount);

        persistence.DiscardGround(owner.State.Zone, groundKey);

        persistence.BeginTick(new Tick(50));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 50, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(80)).Enqueued);
        Assert.Equal(1, worker.Enqueued[1].Record.State.Inventory[0].Amount);
    }

    [Fact]
    public void Staged_custody_is_discarded_on_abort_and_applied_on_commit()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var zone = owner.State.Zone;
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            zone,
            groundKey,
            PersistenceTestKit.Key,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);

        // A zone tick that faults discards the staged drop and never changes custody.
        persistence.BeginZoneEffects(zone);
        Assert.True(persistence.TryRecordDrop(in drop));
        persistence.PrepareZoneEffects();
        persistence.DiscardZoneEffects();

        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Equal(1, worker.Enqueued[0].Record.State.Inventory[0].Amount);

        // A zone tick that commits applies custody before the snapshot is stored.
        persistence.BeginTick(new Tick(50));
        persistence.BeginZoneEffects(zone);
        Assert.True(persistence.TryRecordDrop(in drop));
        persistence.PrepareZoneEffects();
        persistence.CommitZoneEffects();

        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 50, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(80)).Enqueued);
        Assert.Equal(2, worker.Enqueued[1].Record.State.Inventory[0].Amount);
    }

    [Fact]
    public void A_staged_drop_and_pickup_commits_one_atomic_pair()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        var pickerKey = new EntityKey(Guid.CreateVersion7());
        var picker = TestData.Character(name: "Picker", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(ownerKey, owner);
        persistence.BindCharacter(pickerKey, picker);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var zone = owner.State.Zone;
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        var pickedInventory = CryBits.Contracts.Components.InventoryState.Empty.WithSlot(0, new CryBits.Contracts.Components.ItemStack(item, 1));
        var pickup = new CryBits.Simulation.Systems.GroundItems.ItemPickupCustody(
            zone,
            groundKey,
            pickerKey,
            new Tick(10),
            pickedInventory)
        {
            Owner = ownerKey,
            OwnerInventory = afterDrop,
            HasOwnerState = true,
        };

        // A worker that cannot take the pair refuses the tick in Prepare before custody is applied.
        worker.Accept = false;
        persistence.BeginZoneEffects(zone);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryRecordPickup(in pickup));
        Assert.Throws<InvalidOperationException>(persistence.PrepareZoneEffects);
        persistence.DiscardZoneEffects();
        Assert.Empty(worker.Trades);

        // With capacity the pair commits as one change.
        worker.Accept = true;
        persistence.BeginZoneEffects(zone);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryRecordPickup(in pickup));
        persistence.PrepareZoneEffects();
        persistence.CommitZoneEffects();

        var pair = Assert.Single(worker.Trades);
        Assert.Equal(1, pair.First.State.Inventory[0].Amount);
        Assert.Equal(1, pair.Second.State.Inventory[0].Amount);
    }

    [Fact]
    public void A_reconnect_while_a_dropped_stack_is_live_loads_and_saves_it_once()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        persistence.BindCharacter(ownerKey, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        var durable = worker.Enqueued[0].Record;
        Assert.Equal(2, durable.State.Inventory.Sum(slot => slot.Amount));

        // Reconnect: the live escrow is subtracted before the spawn components and snapshot are built.
        var adjusted = persistence.ExcludeLiveEscrow(durable);
        Assert.Equal(1, adjusted.State.Inventory.Sum(slot => slot.Amount));
        var spawn = CharacterStateMapper.ToSpawn(adjusted, ownerKey, accessLevel: 0);
        Assert.True(spawn.IsSuccess);
        Assert.Equal(1, spawn.Value.Components.Inventory.GetSlot(3).Amount);

        Assert.True(persistence.UnbindCharacter(ownerKey));
        persistence.BindCharacter(ownerKey, adjusted);
        persistence.BeginTick(new Tick(50));
        Assert.True(persistence.TryEnqueue(
            PersistenceTestKit.Snapshot(tick: 50, inventoryOverride: spawn.Value.Components.Inventory)));
        Assert.Equal(1, persistence.Pump(new Tick(80)).Enqueued);

        // The next snapshot overlays the one live escrow once, never a second copy from the reloaded stack.
        var saved = worker.Enqueued[1].Record;
        Assert.Equal(2, saved.State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void An_immediate_disconnect_after_reconnect_writes_the_live_escrow_once()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        persistence.BindCharacter(ownerKey, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        var adjusted = persistence.ExcludeLiveEscrow(worker.Enqueued[0].Record);
        Assert.True(persistence.UnbindCharacter(ownerKey));
        persistence.BindCharacter(ownerKey, adjusted);
        persistence.BeginTick(new Tick(50));

        Assert.True(persistence.RequestSave(SessionSnapshot(adjusted, ownerKey), CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(50)).Enqueued);

        // The drain fallback uses the same adjusted record and overlays the escrow once, not twice.
        var saved = worker.Enqueued[1].Record;
        Assert.Equal(2, saved.State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void A_full_inventory_refuses_the_save_instead_of_dropping_the_escrow()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        persistence.BindCharacter(ownerKey, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));

        var other = new ContentId<CryBits.Content.Definitions.ItemDefinition>(Guid.CreateVersion7());
        var full = CryBits.Contracts.Components.InventoryState.Empty;
        for (var slot = 0; slot < CryBits.Contracts.Components.InventoryState.Capacity; slot++)
        {
            full = full.WithSlot(slot, new CryBits.Contracts.Components.ItemStack(other, 1));
        }

        Assert.False(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: full)));
        Assert.Equal(0, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Empty(worker.Enqueued);

        // Once there is room again the save carries the escrow exactly once.
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 50, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(80)).Enqueued);
        Assert.Equal(2, worker.Enqueued[0].Record.State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void The_overlay_splits_a_stack_to_respect_the_item_stack_cap()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        persistence.BindCharacter(ownerKey, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var existing = CryBits.Contracts.Components.InventoryState.Empty.WithSlot(
            0,
            new CryBits.Contracts.Components.ItemStack(item, 1));
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            ownerKey,
            0,
            item,
            2,
            new Tick(10),
            existing)
        {
            MaxStack = 2,
        };
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: existing)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        var saved = worker.Enqueued[0].Record;
        Assert.All(saved.State.Inventory, slot => Assert.InRange(slot.Amount, 1, 2));
        Assert.Equal(2, saved.State.Inventory.Single(slot => slot.Slot == 0).Amount);
        Assert.Equal(1, saved.State.Inventory.Single(slot => slot.Slot == 1).Amount);
    }

    [Fact]
    public void Releasing_a_zone_returns_its_escrow_and_clears_the_stale_key()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        persistence.BindCharacter(ownerKey, owner);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var zone = owner.State.Zone;
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);
        Assert.Equal(2, worker.Enqueued[0].Record.State.Inventory.Sum(slot => slot.Amount));

        Assert.True(persistence.UnbindCharacter(ownerKey));
        persistence.ReleaseZoneEscrows(zone);
        Assert.True(persistence.RequestSave(SessionSnapshot(owner, ownerKey), CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(70)).Enqueued);

        // The stack is returned to its owner once and the stale key no longer subtracts or overlays it.
        var returned = worker.Enqueued[1].Record;
        Assert.Equal(2, returned.State.Inventory.Sum(slot => slot.Amount));
        var adjusted = persistence.ExcludeLiveEscrow(returned);
        Assert.Equal(2, adjusted.State.Inventory.Sum(slot => slot.Amount));

        persistence.ReleaseZoneEscrows(zone);
        Assert.Equal(2, persistence.ExcludeLiveEscrow(returned).State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void A_pickup_by_another_character_pairs_with_an_unbound_dropper_from_the_escrow()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var owner = PersistenceTestKit.Record();
        var ownerKey = PersistenceTestKit.Key;
        var pickerKey = new EntityKey(Guid.CreateVersion7());
        var picker = TestData.Character(name: "Picker", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(ownerKey, owner);
        persistence.BindCharacter(pickerKey, picker);
        persistence.BeginTick(new Tick(10));

        var snapshot = PersistenceTestKit.Snapshot(tick: 10);
        var item = snapshot.Inventory.GetSlot(3).Item;
        var afterDrop = snapshot.Inventory.WithAmount(3, 1);
        var groundKey = new EntityKey(Guid.CreateVersion7());
        var drop = new CryBits.Simulation.Systems.GroundItems.ItemDropCustody(
            owner.State.Zone,
            groundKey,
            ownerKey,
            3,
            item,
            1,
            new Tick(10),
            afterDrop);
        Assert.True(persistence.TryRecordDrop(in drop));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 10, inventoryOverride: afterDrop)));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        Assert.True(persistence.UnbindCharacter(ownerKey));
        Assert.True(persistence.RequestSave(SessionSnapshot(owner, ownerKey), CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(45)).Enqueued);

        var pickedInventory = CryBits.Contracts.Components.InventoryState.Empty.WithSlot(
            0,
            new CryBits.Contracts.Components.ItemStack(item, 1));
        var pickup = new CryBits.Simulation.Systems.GroundItems.ItemPickupCustody(
            owner.State.Zone,
            groundKey,
            pickerKey,
            new Tick(50),
            pickedInventory);
        Assert.True(persistence.TryRecordPickup(in pickup));

        var pair = Assert.Single(worker.Trades);
        Assert.Equal("item.custody.pickup", pair.ChangeType);
        Assert.Contains("\"schema\":1", pair.ChangeJson, StringComparison.Ordinal);
        Assert.Equal(1, pair.First.State.Inventory.Sum(slot => slot.Amount));
        Assert.Equal(1, pair.Second.State.Inventory.Sum(slot => slot.Amount));
    }

    [Fact]
    public void A_drain_save_consumes_the_projection_tick()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(10));

        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(tick: 40, hp: 33)));
        var field = typeof(TickCharacterPersistence).GetField(
            "_projectedTicks",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        var ticks = (Dictionary<EntityKey, long>)field!.GetValue(persistence)!;
        Assert.True(ticks.ContainsKey(PersistenceTestKit.Key));

        Assert.True(persistence.RequestSave(
            SessionSnapshot(record, PersistenceTestKit.Key),
            CharacterSavePriority.Disconnect));
        Assert.False(ticks.ContainsKey(PersistenceTestKit.Key));
    }

    [Fact]
    public void A_joint_save_releases_only_the_trade_whose_change_identity_was_stored()
    {
        var worker = new FakeWorker { TrackPending = true };
        var persistence = NewPersistence(worker, metrics: null);
        var first = PersistenceTestKit.Record();
        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(PersistenceTestKit.Key, first);
        persistence.BindCharacter(secondKey, second);
        persistence.BeginTick(new Tick(10));

        var firstTrade = new CryBits.Simulation.Domain.Trade.TradeId(7);
        var firstEntry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            firstTrade,
            new Tick(10),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);
        Assert.True(persistence.TryRecord(in firstEntry));

        var secondTrade = new CryBits.Simulation.Domain.Trade.TradeId(8);
        var secondEntry = new CryBits.Simulation.Domain.Trade.TradeJournalEntry(
            secondTrade,
            new Tick(11),
            PersistenceTestKit.Key,
            secondKey,
            CryBits.Contracts.Components.InventoryState.Empty,
            CryBits.Contracts.Components.InventoryState.Empty);
        Assert.True(persistence.TryRecord(in secondEntry));

        Assert.Equal(2, worker.Trades.Count);
        Assert.Equal("trade.committed", worker.Trades[0].ChangeType);
        worker.CompleteJointSave(worker.Trades[0].ChangeId);
        persistence.Pump(new Tick(12));

        Assert.True(persistence.IsStored(firstTrade));
        Assert.False(persistence.IsStored(secondTrade));

        worker.CompleteJointSave(worker.Trades[1].ChangeId);
        persistence.Pump(new Tick(13));
        Assert.True(persistence.IsStored(secondTrade));
    }

    [Fact]
    public void ARefusedDrainSaveRetainsTheProjectionForARetry()
    {
        var worker = new FakeWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            ThirtyHertz,
            new TickPersistenceOptions { Capacity = 1, DebounceSeconds = 1 });

        var blocking = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, blocking);
        persistence.BeginTick(new Tick(10));

        // A pending disconnect save fills the single slot, so nothing else can be admitted yet.
        Assert.True(persistence.RequestSave(blocking, CharacterSavePriority.Disconnect));

        var secondKey = new EntityKey(Guid.CreateVersion7());
        var second = TestData.Character(name: "Rival", characterId: Guid.CreateVersion7());
        persistence.BindCharacter(secondKey, second);

        // The projection is committed even though the queue refuses it, and the queue is still full.
        var simulated = PersistenceTestKit.Snapshot(key: secondKey, hp: 42);
        Assert.False(persistence.TryEnqueue(in simulated));
        Assert.Equal(1, persistence.Queue.Count);

        var session = SessionSnapshot(second, secondKey);

        // The drain is refused too. The projection must survive the refusal, not be consumed by it.
        Assert.False(persistence.RequestSave(session, CharacterSavePriority.Disconnect));

        Assert.Equal(1, persistence.Pump(new Tick(10)).Enqueued);
        Assert.Equal(0, persistence.Queue.Count);

        // The retry now succeeds and writes the simulated state, not the selection-time record.
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(11)).Enqueued);

        Assert.Equal(2, worker.Enqueued.Count);
        Assert.Equal(42, worker.Enqueued[1].Record.State.Vitals.Hp);
        Assert.Equal(second.State.Vitals.Hp, worker.Enqueued[0].Record.State.Vitals.Hp);
    }

    [Fact]
    public void ASuccessfulDrainSaveConsumesTheProjection()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(10));

        var simulated = PersistenceTestKit.Snapshot(hp: 17);
        Assert.True(persistence.TryEnqueue(in simulated));

        var session = SessionSnapshot(record, PersistenceTestKit.Key);

        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(10)).Enqueued);

        var first = Assert.Single(worker.Enqueued);
        Assert.Equal(17, first.Record.State.Vitals.Hp);
        Assert.NotEqual(record.State.Vitals.Hp, first.Record.State.Vitals.Hp);

        // Consumed: a later drain has no projection to prefer, so it falls back to the snapshot it was given
        // instead of resurrecting the state the first save already wrote.
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(11)).Enqueued);

        Assert.Equal(2, worker.Enqueued.Count);
        Assert.Equal(record.State.Vitals.Hp, worker.Enqueued[1].Record.State.Vitals.Hp);
    }

    [Fact]
    public async Task TheSessionDrainAdapterQueuesThroughTheBoundaryAndReportsARefusal()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(10));
        var adapter = new TickCharacterSessionPersistence(persistence);
        var session = SessionSnapshot(record, PersistenceTestKit.Key);

        var queued = await adapter.EnqueueAsync(session, TestContext.Current.CancellationToken);

        Assert.True(queued.IsSuccess);
        Assert.Equal(1, persistence.Pump(new Tick(10)).Enqueued);

        var written = Assert.Single(worker.Enqueued);
        Assert.True(written.DisconnectPriority);
        Assert.Equal(record.State.Vitals.Hp, written.Record.State.Vitals.Hp);

        // Once the boundary is sealed the adapter must surface the refusal: reporting success for a save that
        // never happened is how a disconnect silently loses a character.
        Assert.True(await persistence.FlushAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        var refused = await adapter.EnqueueAsync(session, TestContext.Current.CancellationToken);

        Assert.True(refused.IsFailure);
        Assert.Equal(CryBits.Persistence.PersistenceErrors.Unavailable, refused.Error.Code);
        Assert.Single(worker.Enqueued);
    }

    [Fact]
    public void ConcurrentProjectionsAndDrainsKeepTheBoundaryConsistent()
    {
        var worker = new FakeWorker();
        var persistence = NewPersistence(worker, metrics: null);
        var record = PersistenceTestKit.Record();
        persistence.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(10));
        var session = SessionSnapshot(record, PersistenceTestKit.Key);

        Exception? projectionFailure = null;
        Exception? drainFailure = null;

        // The tick thread commits a projection every iteration while the session-drain thread reads, consumes,
        // unbinds, and rebinds. Unguarded dictionaries fail this with a torn resize on either thread.
        var projection = new Thread(() =>
        {
            try
            {
                for (var step = 0; step < 2_000; step++)
                {
                    // The kit's vitals cap HP at 100, so the sweep stays inside the projection's bounds.
                    var snapshot = PersistenceTestKit.Snapshot(hp: (step % 100) + 1);
                    _ = persistence.TryEnqueue(in snapshot);
                }
            }
            catch (Exception error)
            {
                projectionFailure = error;
            }
        })
        {
            Name = "simulation-tick",
        };

        var drain = new Thread(() =>
        {
            try
            {
                for (var attempt = 0; attempt < 2_000; attempt++)
                {
                    _ = persistence.RequestSave(session, CharacterSavePriority.Disconnect);
                    _ = persistence.BoundCharacterCount;
                    _ = persistence.UnbindCharacter(PersistenceTestKit.Key);
                    persistence.BindCharacter(PersistenceTestKit.Key, record);
                }
            }
            catch (Exception error)
            {
                drainFailure = error;
            }
        })
        {
            Name = "session-drain",
        };

        projection.Start();
        drain.Start();

        Assert.True(projection.Join(TimeSpan.FromSeconds(60)), "the projection thread did not finish.");
        Assert.True(drain.Join(TimeSpan.FromSeconds(60)), "the drain thread did not finish.");
        Assert.Null(projectionFailure);
        Assert.Null(drainFailure);

        // Whatever interleaved before it, the newest simulated state is what the final drain writes.
        persistence.BindCharacter(PersistenceTestKit.Key, record);

        var newest = PersistenceTestKit.Snapshot(hp: 99);

        Assert.True(persistence.TryEnqueue(in newest));
        Assert.True(persistence.RequestSave(session, CharacterSavePriority.Disconnect));
        Assert.Equal(1, persistence.Pump(new Tick(40)).Enqueued);

        var queued = Assert.Single(worker.Enqueued);
        Assert.Equal(99, queued.Record.State.Vitals.Hp);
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

    private static CryBits.Server.Characters.CharacterSnapshot SessionSnapshot(CharacterRecord record, EntityKey key)
    {
        var spawn = CharacterStateMapper.ToSpawn(record, key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);
        return CharacterStateMapper.ToSnapshot(spawn.Value);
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
        private readonly HashSet<Guid> _pendingTrades = [];
        private readonly HashSet<Guid> _pendingChanges = [];

        public List<(CharacterRecord Record, bool DisconnectPriority)> Enqueued { get; } = [];

        public bool Accept { get; set; } = true;

        public bool FlushResult { get; set; } = true;

        /// <summary>Whether accepted trade pairs stay pending until completed.</summary>
        public bool TrackPending { get; set; }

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

        public List<(CharacterRecord First, CharacterRecord Second, string ChangeType, string ChangeJson, Guid ChangeId)> Trades { get; } = [];

        public bool HasPending(Guid characterId) => _pendingTrades.Contains(characterId);

        public bool CanEnqueueTrades(int count) => Accept;

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId)
        {
            if (!Accept)
            {
                return false;
            }

            Trades.Add((first, second, changeType, changeJson, changeId));
            if (TrackPending)
            {
                _pendingTrades.Add(first.Id);
                _pendingTrades.Add(second.Id);
                _pendingChanges.Add(changeId);
            }

            return true;
        }

        public bool IsJointSavePending(Guid changeId) => _pendingChanges.Contains(changeId);

        public void CompletePendingTrades()
        {
            _pendingTrades.Clear();
            _pendingChanges.Clear();
        }

        public void CompleteJointSave(Guid changeId) => _pendingChanges.Remove(changeId);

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

        public bool HasPending(Guid characterId) => false;

        public bool CanEnqueueTrades(int count) => _worker.CanEnqueueTogether(count);

        public bool TryEnqueueJointSave(
            CharacterRecord first,
            CharacterRecord second,
            string changeType,
            string changeJson,
            Guid changeId) => false;

        public bool IsJointSavePending(Guid changeId) => false;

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

        public Task<CryBits.Core.Results.Result<System.Collections.Immutable.ImmutableArray<CharacterRecord>>> SaveTogetherAsync(
            System.Collections.Immutable.ImmutableArray<CharacterRecord> records,
            System.Collections.Immutable.ImmutableArray<CryBits.Persistence.Outbox.OutboxMessage> changes,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
