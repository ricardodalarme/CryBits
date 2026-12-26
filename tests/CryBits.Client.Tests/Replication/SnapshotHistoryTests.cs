using CryBits.Rendering.Tests;
using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

/// <summary>History ordering, bounded retention, and read-only sample access.</summary>
/// <remarks>
/// The history has no public mutator, so every test drives it through the replica, which is also the only
/// production caller. That is the point of the internal mutators: a renderer can read interpolation state
/// and cannot corrupt it.
/// </remarks>
public sealed class SnapshotHistoryTests
{
    private static readonly EntityKey Key = new(Guid.Parse("77777777-7777-4777-8777-777777777777"));
    private static readonly WireEntityId Alias = new(5);

    [Fact]
    public void Apply_KeepsTheNewestSamplesOldestFirst()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));
        world.Apply(Move(2, tick: 11, tileX: 1));
        world.Apply(Move(3, tick: 12, tileX: 2));

        SnapshotHistory<PositionView> history = History(world);

        Assert.Equal(3, history.Count);
        Assert.Equal(10ul, history.OldestTick);
        Assert.Equal(12ul, history.NewestTick);
        Assert.Equal(3u, history.Newest.Sequence);
        Assert.Equal(10ul, history.Samples[0].Tick);
        Assert.Equal(12ul, history.Samples[^1].Tick);
    }

    [Fact]
    public void Apply_BeyondCapacity_DropsTheOldestSample()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));
        world.Apply(Move(2, tick: 11, tileX: 1));
        world.Apply(Move(3, tick: 12, tileX: 2));
        world.Apply(Move(4, tick: 13, tileX: 3));

        SnapshotHistory<PositionView> history = History(world);

        Assert.Equal(SnapshotHistory<PositionView>.DefaultCapacity, history.Count);
        Assert.Equal(11ul, history.OldestTick);
        Assert.Equal(13ul, history.NewestTick);
    }

    [Fact]
    public void Apply_TwoSnapshotsOnTheSameTick_KeepOneSampleAndTheLaterSequence()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));
        world.Apply(Move(2, tick: 10, tileX: 3));

        SnapshotHistory<PositionView> history = History(world);

        Assert.Equal(1, history.Count);
        Assert.Equal(2u, history.Newest.Sequence);
        Assert.Equal(new TilePosition(3, 0), history.Newest.Value.Tile);
    }

    [Fact]
    public void Apply_ARegressingTick_NeverReordersTheHistory()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));
        world.Apply(Move(2, tick: 12, tileX: 1));

        // A late snapshot built on an older tick describes state the newest sample already superseded.
        world.Apply(Move(3, tick: 11, tileX: 2));

        SnapshotHistory<PositionView> history = History(world);

        Assert.Equal(2, history.Count);
        Assert.Equal(10ul, history.OldestTick);
        Assert.Equal(11ul, history.NewestTick);
        Assert.True(string.CompareOrdinal(
            history.Samples[0].Sequence.ToString(),
            history.Samples[^1].Sequence.ToString()) < 0);
    }

    [Fact]
    public void Samples_IsAReadOnlyViewACallerCannotMutate()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));

        SnapshotHistory<PositionView> history = History(world);
        IList<SnapshotSample<PositionView>> view =
            Assert.IsAssignableFrom<IList<SnapshotSample<PositionView>>>(history.Samples);

        Assert.True(view.IsReadOnly);
        Assert.Throws<NotSupportedException>(
            () => view.Add(new SnapshotSample<PositionView>(11, 2, Position(1, 0))));
        Assert.Throws<NotSupportedException>(
            () => view[0] = new SnapshotSample<PositionView>(11, 2, Position(1, 0)));
        Assert.Equal(1, history.Count);
    }

    [Fact]
    public void TryGetSample_ReportsWhetherTheIndexIsInRange()
    {
        var world = new ReplicaWorld();
        world.Apply(Spawn(1, tick: 10, tileX: 0));

        SnapshotHistory<PositionView> history = History(world);

        Assert.True(history.TryGetSample(0, out SnapshotSample<PositionView>? sample));
        Assert.Equal(10ul, sample!.Value.Tick);
        Assert.False(history.TryGetSample(1, out _));
    }

    private static SnapshotHistory<PositionView> History(ReplicaWorld world)
    {
        Assert.True(world.TryGet(Alias, out ReplicaEntity? entity));
        return entity!.PositionHistory;
    }

    private static ReplicaSnapshot Spawn(uint sequence, ulong tick, int tileX)
    {
        return new ReplicaSnapshot(
            tick,
            sequence,
            sequence - 1,
            0,
            keyframe: sequence == 1,
            spawns:
            [
                new ReplicaSpawn(
                    Alias,
                    Key,
                    EntityKind.Player,
                    ReplicaSets.Of(Position(tileX, 0), null, null, null)),
            ],
            updates: [],
            despawns: []);
    }

    private static ReplicaSnapshot Move(uint sequence, ulong tick, int tileX)
    {
        return new ReplicaSnapshot(
            tick,
            sequence,
            sequence - 1,
            0,
            keyframe: false,
            spawns: [],
            updates:
            [
                new ReplicaUpdate(Alias, ReplicaSets.Of(Position(tileX, 0), null, null, null)),
            ],
            despawns: []);
    }

    private static PositionView Position(int tileX, int tileY)
    {
        return new PositionView(
            new TilePosition(tileX, tileY),
            new WorldPosition((tileX * WorldUnits.PerTile) + 512, (tileY * WorldUnits.PerTile) + 512),
            Direction.Right);
    }
}
