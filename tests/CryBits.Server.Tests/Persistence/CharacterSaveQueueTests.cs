using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Durability;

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

        queue.TryEnqueue(PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() }, CharacterSavePriority.Periodic, Tick.Zero);
        queue.TryEnqueue(PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() }, CharacterSavePriority.Dirty, Tick.Zero);
        queue.TryEnqueue(PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() }, CharacterSavePriority.Disconnect, Tick.Zero);
        queue.TryEnqueue(PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() }, CharacterSavePriority.Shutdown, Tick.Zero);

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
            buffer[..collected].Select(request => request.Priority).ToArray());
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
    public void FullQueueEvictsALowerPrioritySnapshot()
    {
        var queue = new CharacterSaveQueue(capacity: 1, debounceTicks: 0);
        queue.TryEnqueue(PersistenceTestKit.Record(), CharacterSavePriority.Periodic, Tick.Zero);

        var urgent = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };

        Assert.True(queue.TryEnqueue(urgent, CharacterSavePriority.Disconnect, Tick.Zero));

        var buffer = new CharacterSaveRequest[1];
        Assert.Equal(1, queue.CollectAll(buffer));
        Assert.Equal(urgent.Id, buffer[0].Record.Id);
    }

    [Fact]
    public void FullQueueRefusesAnEqualOrLowerPrioritySnapshot()
    {
        var queue = new CharacterSaveQueue(capacity: 1, debounceTicks: 0);
        queue.TryEnqueue(PersistenceTestKit.Record(), CharacterSavePriority.Disconnect, Tick.Zero);

        var other = PersistenceTestKit.Record() with { Id = Guid.CreateVersion7() };

        Assert.False(queue.TryEnqueue(other, CharacterSavePriority.Dirty, Tick.Zero));
        Assert.False(queue.TryEnqueue(other, CharacterSavePriority.Disconnect, Tick.Zero));
        Assert.Equal(1, queue.Count);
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
