using CryBits.Core.Time;
using CryBits.Server.Saving;

namespace CryBits.Server.Tests.Saving;

public sealed class CharacterSaveQueueTests
{
    [Fact]
    public void DirtySaveWaitsForTheDebounceWindow()
    {
        var queue = new CharacterSaveQueue(capacity: 4, debounceTicks: 150);
        var record = PersistenceTestKit.Record();

        Assert.True(queue.TryEnqueue(record, CharacterSavePriority.Dirty, Tick.Zero));

        var buffer = new CharacterSaveRequest[4];

        Assert.Equal(0, queue.CollectDue(new Tick(149), buffer));
        Assert.Equal(1, queue.Count);
        Assert.Equal(1, queue.CollectDue(new Tick(150), buffer));
        Assert.Equal(record.Id, buffer[0].Record.Id);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void DisconnectAndShutdownIgnoreTheDebounceWindow()
    {
        var queue = new CharacterSaveQueue(capacity: 4, debounceTicks: 150);
        var disconnect = PersistenceTestKit.Record();
        var shutdown = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };
        var buffer = new CharacterSaveRequest[4];

        Assert.True(queue.TryEnqueue(disconnect, CharacterSavePriority.Disconnect, Tick.Zero));
        Assert.True(queue.TryEnqueue(shutdown, CharacterSavePriority.Shutdown, Tick.Zero));

        Assert.Equal(2, queue.CollectDue(Tick.Zero, buffer));
        Assert.Equal(CharacterSavePriority.Shutdown, buffer[0].Priority);
        Assert.Equal(CharacterSavePriority.Disconnect, buffer[1].Priority);
    }

    [Fact]
    public void SnapshotsLeaveInPriorityOrder()
    {
        var queue = new CharacterSaveQueue(capacity: 8, debounceTicks: 10);

        queue.TryEnqueue(
            PersistenceTestKit.Record() with
            {
                Id = Guid.CreateVersion7(),
            },
            CharacterSavePriority.Periodic,
            Tick.Zero
        );
        queue.TryEnqueue(
            PersistenceTestKit.Record() with
            {
                Id = Guid.CreateVersion7(),
            },
            CharacterSavePriority.Dirty,
            Tick.Zero
        );
        queue.TryEnqueue(
            PersistenceTestKit.Record() with
            {
                Id = Guid.CreateVersion7(),
            },
            CharacterSavePriority.Disconnect,
            Tick.Zero
        );
        queue.TryEnqueue(
            PersistenceTestKit.Record() with
            {
                Id = Guid.CreateVersion7(),
            },
            CharacterSavePriority.Shutdown,
            Tick.Zero
        );

        var buffer = new CharacterSaveRequest[8];
        var collected = queue.CollectAll(buffer);

        Assert.Equal(4, collected);
        Assert.Equal(
            [
                CharacterSavePriority.Shutdown,
                CharacterSavePriority.Disconnect,
                CharacterSavePriority.Dirty,
                CharacterSavePriority.Periodic,
            ],
            buffer[..collected].Select(request => request.Priority).ToArray()
        );
    }

    [Fact]
    public void OnePendingSnapshotPerCharacterKeepsTheHighestUrgency()
    {
        var queue = new CharacterSaveQueue(capacity: 8, debounceTicks: 10);
        var record = PersistenceTestKit.Record();

        queue.TryEnqueue(record, CharacterSavePriority.Periodic, Tick.Zero);
        queue.TryEnqueue(record, CharacterSavePriority.Dirty, Tick.Zero);
        queue.TryEnqueue(record, CharacterSavePriority.Periodic, Tick.Zero);

        Assert.Equal(1, queue.Count);

        var buffer = new CharacterSaveRequest[2];
        Assert.Equal(1, queue.CollectDue(new Tick(10), buffer));
        Assert.Equal(CharacterSavePriority.Dirty, buffer[0].Priority);
    }

    [Fact]
    public void AFullQueueTakesSomeoneLeavingAndDropsNobody()
    {
        var queue = new CharacterSaveQueue(capacity: 1, debounceTicks: 0);
        var waiting = PersistenceTestKit.Record();
        var leaving = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };
        queue.TryEnqueue(waiting, CharacterSavePriority.Dirty, Tick.Zero);

        Assert.True(queue.TryEnqueue(leaving, CharacterSavePriority.Disconnect, Tick.Zero));

        var buffer = new CharacterSaveRequest[4];
        Assert.Equal(2, queue.CollectAll(buffer));
        Assert.Equal([leaving.Id, waiting.Id], buffer[..2].Select(request => request.Record.Id));
    }

    [Fact]
    public void AFullQueueRefusesARoutineSaveOfOneMoreCharacter()
    {
        var queue = new CharacterSaveQueue(capacity: 1, debounceTicks: 0);
        queue.TryEnqueue(PersistenceTestKit.Record(), CharacterSavePriority.Disconnect, Tick.Zero);
        var other = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };

        Assert.False(queue.TryEnqueue(other, CharacterSavePriority.Dirty, Tick.Zero));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void ASaveGivenBackIsNeverDroppedAndNeverReplacesANewerOne()
    {
        var queue = new CharacterSaveQueue(capacity: 1, debounceTicks: 0);
        var older = PersistenceTestKit.Record();
        var other = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };

        // The queue filled up while the save was out with the worker.
        queue.TryEnqueue(other, CharacterSavePriority.Dirty, Tick.Zero);
        queue.Requeue(older, CharacterSavePriority.Dirty);
        Assert.Equal(2, queue.Count);

        // A newer snapshot arrived before the worker refused the older one.
        var newer = older with { Version = older.Version + 1 };
        queue.TryEnqueue(newer, CharacterSavePriority.Disconnect, Tick.Zero);
        queue.Requeue(older, CharacterSavePriority.Dirty);

        var buffer = new CharacterSaveRequest[4];
        Assert.Equal(2, queue.CollectAll(buffer));
        Assert.Equal(
            newer.Version,
            Assert.Single(buffer[..2], request => request.Record.Id == older.Id).Record.Version
        );
    }

    [Fact]
    public void QueueExposesItsConfiguredBounds()
    {
        var queue = new CharacterSaveQueue(capacity: 3, debounceTicks: 7);

        Assert.Equal(3, queue.Capacity);
        Assert.Equal(7, queue.DebounceTicks);
    }

    [Fact]
    public void InvalidBoundsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterSaveQueue(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CharacterSaveQueue(1, -1));
    }
}
