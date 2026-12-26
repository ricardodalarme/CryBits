using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;
using CryBits.Server.Tests.Durability;
using CryBits.Server.Ticking;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the tick persistence boundary as the composed runtime uses it: no durable write on the tick
/// thread, played time from authoritative ticks, and backpressure that never throws into the tick.
/// </summary>
public sealed class PersistenceIntegrationTests
{
    [Fact]
    public async Task The_durable_write_never_runs_on_the_tick_thread()
    {
        var worker = new LoopbackPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 1 });

        persistence.Roster.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());

        using var loop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task run = worker.RunAsync(loop.Token);

        string? previousName = Thread.CurrentThread.Name;
        Thread.CurrentThread.Name = LoopbackPersistenceWorker.TickThreadName;

        try
        {
            persistence.BeginTick(new Tick(10));
            Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(hp: 40)));

            // The debounce window at 30 Hz is thirty ticks, so the snapshot becomes due at tick forty.
            PersistencePumpResult pump = persistence.Pump(new Tick(40));
            Assert.Equal(1, pump.Enqueued);
        }
        finally
        {
            Thread.CurrentThread.Name = previousName;
        }

        await Wait.UntilAsync(() => worker.Written.Count == 1, "the durable write to complete");
        await loop.CancelAsync();

        // The handoff is the tick-thread call; the write is the worker loop's, which is the contract.
        Assert.True(worker.EnqueuedOnTickThread);
        Assert.False(worker.WroteOnTickThread);
        Assert.Single(worker.Written);

        await run;
    }

    [Fact]
    public void Played_time_accumulates_from_authoritative_ticks()
    {
        var worker = new LoopbackPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 1 });

        var record = PersistenceTestKit.Record();
        persistence.Roster.BindCharacter(PersistenceTestKit.Key, record);

        persistence.BeginTick(new Tick(40));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(hp: 55)));

        // The dirty snapshot is debounced for thirty ticks at 30 Hz, so it becomes due at tick seventy.
        Assert.Equal(1, persistence.Pump(new Tick(70)).Enqueued);

        // The extracted snapshot is stamped tick twelve; the binding started at tick zero, so the save
        // advances the played total by exactly those twelve authoritative ticks.
        Assert.Equal(1, worker.Drain());
        var saved = Assert.Single(worker.Written);
        Assert.Equal(record.State.PlayedTicks + 12, saved.State.PlayedTicks);
        Assert.Equal(4321, saved.State.Experience);
        Assert.Equal(55, saved.State.Vitals.Hp);
    }

    [Fact]
    public void A_drain_save_uses_the_same_accumulator()
    {
        var worker = new LoopbackPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 1 });

        var record = PersistenceTestKit.Record();
        persistence.Roster.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(25));

        var spawn = CharacterStateMapper.ToSpawn(record, PersistenceTestKit.Key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        // The drain path goes through the tick boundary, so its played time is the same accumulator the
        // periodic path uses.
        Assert.True(
            persistence.RequestSave(
                CharacterStateMapper.ToSnapshot(spawn.Value),
                CharacterSavePriority.Disconnect));

        Assert.Equal(1, persistence.Pump(new Tick(55)).Enqueued);
        Assert.Equal(1, worker.Drain());

        var saved = Assert.Single(worker.Written);
        Assert.Equal(record.State.PlayedTicks + 25, saved.State.PlayedTicks);
    }

    [Fact]
    public async Task A_drain_save_writes_the_last_projected_state()
    {
        var worker = new LoopbackPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 5 });

        var record = PersistenceTestKit.Record();
        persistence.Roster.BindCharacter(PersistenceTestKit.Key, record);

        using var loop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task run = worker.RunAsync(loop.Token);

        // The character simulates: vitals and position moved off the loaded record. The dirty save is
        // debounced for a hundred and fifty ticks, so it never becomes due before the disconnect.
        persistence.BeginTick(new Tick(10));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot(hp: 17)));

        // The session drains with the snapshot it loaded at selection time (hp 80, tile 4,5).
        var spawn = CharacterStateMapper.ToSpawn(record, PersistenceTestKit.Key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        Assert.True(
            persistence.RequestSave(
                CharacterStateMapper.ToSnapshot(spawn.Value),
                CharacterSavePriority.Disconnect));

        Assert.True(
            await persistence.Scheduler.FlushAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        await loop.CancelAsync();
        await run;

        var saved = Assert.Single(worker.Written);
        Assert.Equal(17, saved.State.Vitals.Hp);
        Assert.Equal(new TilePosition(7, 9), saved.State.Tile);
    }

    [Fact]
    public void A_drain_save_of_a_character_that_never_projected_keeps_the_session_state()
    {
        var worker = new LoopbackPersistenceWorker();
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 1 });

        var record = PersistenceTestKit.Record();
        persistence.Roster.BindCharacter(PersistenceTestKit.Key, record);
        persistence.BeginTick(new Tick(5));

        var spawn = CharacterStateMapper.ToSpawn(record, PersistenceTestKit.Key, accessLevel: 0);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        // Nothing was ever projected, so the session snapshot is the only durable state there is.
        Assert.True(
            persistence.RequestSave(
                CharacterStateMapper.ToSnapshot(spawn.Value),
                CharacterSavePriority.Disconnect));

        Assert.Equal(1, persistence.Pump(new Tick(35)).Enqueued);
        Assert.Equal(1, worker.Drain());

        var saved = Assert.Single(worker.Written);
        Assert.Equal(record.State.Vitals.Hp, saved.State.Vitals.Hp);
        Assert.Equal(record.State.Tile, saved.State.Tile);
    }

    [Fact]
    public void Backpressure_is_retried_instead_of_thrown_into_the_tick()
    {
        var worker = new LoopbackPersistenceWorker { Accept = false };
        var persistence = new TickCharacterPersistence(
            worker,
            new TickRate(30),
            new TickPersistenceOptions { DebounceSeconds = 1 });

        persistence.Roster.BindCharacter(PersistenceTestKit.Key, PersistenceTestKit.Record());
        persistence.BeginTick(new Tick(40));
        Assert.True(persistence.TryEnqueue(PersistenceTestKit.Snapshot()));

        PersistencePumpResult pump = persistence.Pump(new Tick(70));

        Assert.Equal(0, pump.Enqueued);
        Assert.Equal(1, pump.Rejected);
        Assert.Equal(1, persistence.Scheduler.Queue.Count);

        // The boundary reports the rejection; the next pump retries the same snapshot.
        worker.Accept = true;
        Assert.Equal(1, persistence.Pump(new Tick(71)).Enqueued);
        Assert.Empty(worker.Written);
    }
}
