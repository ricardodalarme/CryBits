using CryBits.Contracts.Movement;
using CryBits.Content.Catalogs;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Gameplay.Server.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Zones;

/// <summary>
/// Verifies that a zone owns one world, index, and change table, and that a tick pins content and produces
/// exactly one replication frame.
/// </summary>
public sealed class ZoneStateTests
{
    private static readonly ZoneId Zone = new(Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly ZoneId OtherZone = new(Guid.Parse("88888888-8888-8888-8888-888888888888"));
    private static readonly EntityKey Key = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));
    private static readonly ContentRevision RevisionOne = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));
    private static readonly ContentRevision RevisionTwo = new(Guid.Parse("77777777-7777-7777-7777-777777777777"));

    /// <summary>Creates a zone whose world has the Position component registered.</summary>
    private static ZoneState NewZone(ulong worldSeed = 1)
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        return new ZoneState(
            Zone,
            world,
            ContentSnapshot.Empty,
            new ZoneSpatialIndex(),
            worldSeed);
    }

    /// <summary>Draws a sequence of values from one zone stream.</summary>
    private static ulong[] Draw(ZoneState zone, Tick tick, uint stream, int count)
    {
        var random = zone.Random.For(tick, stream);
        var values = new ulong[count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = random.NextUInt64();
        }

        return values;
    }

    /// <summary>The constructor exposes exactly the state it was handed and starts at the world tick.</summary>
    [Fact]
    public void The_constructor_exposes_its_state()
    {
        var zone = NewZone();

        Assert.Equal(Zone, zone.Id);
        Assert.NotNull(zone.World);
        Assert.Same(ContentSnapshot.Empty, zone.Content);
        Assert.NotNull(zone.Spatial);
        Assert.NotNull(zone.Changes);
        Assert.Equal(zone.World.Tick, zone.Tick);
        Assert.False(zone.IsTickOpen);
        Assert.Equal(1UL, zone.WorldSeed);
        Assert.Equal(Zone, zone.Random.Zone);
        Assert.Equal(1UL, zone.Random.WorldSeed);
    }

    /// <summary>The zone keeps the exact world and index it was constructed with.</summary>
    [Fact]
    public void The_constructor_keeps_the_exact_instances_it_was_given()
    {
        var world = new World();
        var spatial = new ZoneSpatialIndex();

        var zone = new ZoneState(Zone, world, ContentSnapshot.Empty, spatial);

        Assert.Same(world, zone.World);
        Assert.Same(spatial, zone.Spatial);
        Assert.Same(ContentSnapshot.Empty, zone.Content);
    }

    /// <summary>An empty identity cannot name a zone.</summary>
    [Fact]
    public void The_constructor_rejects_an_empty_zone_id()
    {
        Assert.Throws<ArgumentException>(
            () => new ZoneState(ZoneId.Empty, new World(), ContentSnapshot.Empty, new ZoneSpatialIndex()));
    }

    /// <summary>BeginTick advances the zone and the world and pins the supplied content.</summary>
    [Fact]
    public void BeginTick_pins_the_content_and_advances_the_tick()
    {
        var zone = NewZone();
        var content = ContentSnapshot.Empty.WithRevision(RevisionOne);

        zone.BeginTick(new Tick(12), content);

        Assert.Equal(12, zone.Tick.Value);
        Assert.Equal(12, zone.World.Tick.Value);
        Assert.Same(content, zone.Content);
        Assert.True(zone.IsTickOpen);
    }

    /// <summary>A zone can begin at tick zero, the world's starting tick.</summary>
    [Fact]
    public void BeginTick_accepts_tick_zero()
    {
        var zone = NewZone();

        zone.BeginTick(Tick.Zero, ContentSnapshot.Empty);
        zone.EndTick();

        Assert.Equal(0, zone.Changes.Latest!.Value.Tick.Value);
    }

    /// <summary>EndTick appends exactly one frame and clears the change set.</summary>
    [Fact]
    public void EndTick_appends_one_frame_and_clears_the_change_set()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), WorldPosition.Zero, Direction.None));
        Assert.NotEqual(0, zone.World.Changes.StructuralChanges.Length);

        zone.EndTick();

        Assert.NotNull(zone.Changes.Latest);
        Assert.Equal(3, zone.Changes.Latest!.Value.Tick.Value);
        Assert.Equal(0, zone.World.Changes.DirtyCount);
        Assert.Empty(zone.World.Changes.StructuralChanges.ToArray());
        Assert.False(zone.IsTickOpen);
    }

    /// <summary>The frame carries the written component mask and the structural facts in order.</summary>
    [Fact]
    public void The_frame_records_writes_and_structural_changes()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), WorldPosition.Zero, Direction.None));

        using (var scope = zone.World.Write<Position>(entity))
        {
            scope.Value = new Position(Map(), WorldPosition.Zero, Direction.Down);
        }

        zone.EndTick();

        var frame = zone.Changes.Latest!.Value;
        Assert.Single(frame.Changes);
        Assert.Equal(entity, frame.Changes[0].Handle);
        Assert.True(frame.Changes[0].ChangedComponents.Has(ComponentId.Position));

        Assert.Equal(2, frame.Structural.Length);
        Assert.Equal(StructuralChangeKind.Spawned, frame.Structural[0].Kind);
        Assert.Equal(StructuralChangeKind.ComponentAdded, frame.Structural[1].Kind);
        Assert.Equal(ComponentId.Position, frame.Structural[1].ComponentId);
    }

    /// <summary>EndTick demands an open tick instead of fabricating an empty frame.</summary>
    [Fact]
    public void EndTick_requires_an_open_tick()
    {
        var zone = NewZone();

        Assert.Throws<InvalidOperationException>(() => zone.EndTick());
        Assert.Null(zone.Changes.Latest);
    }

    /// <summary>Two begins without an end would merge two ticks into one frame.</summary>
    [Fact]
    public void BeginTick_rejects_a_second_open_tick()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);

        Assert.Throws<InvalidOperationException>(() => zone.BeginTick(new Tick(2), ContentSnapshot.Empty));
        Assert.Equal(1, zone.Tick.Value);
    }

    /// <summary>Zone time never moves backwards.</summary>
    [Fact]
    public void BeginTick_rejects_a_tick_before_the_current_tick()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(5), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => zone.BeginTick(new Tick(4), ContentSnapshot.Empty));
        Assert.Equal(5, zone.Tick.Value);
    }

    /// <summary>Content is pinned for the whole tick and swaps only at the next begin.</summary>
    [Fact]
    public void Content_swaps_only_at_begin_tick()
    {
        var zone = NewZone();
        var first = ContentSnapshot.Empty.WithRevision(RevisionOne);
        var second = ContentSnapshot.Empty.WithRevision(RevisionTwo);

        zone.BeginTick(new Tick(1), first);
        Assert.Same(first, zone.Content);
        zone.EndTick();
        Assert.Same(first, zone.Content);

        zone.BeginTick(new Tick(2), second);
        Assert.Same(second, zone.Content);
    }

    /// <summary>A tick without content cannot be simulated.</summary>
    [Fact]
    public void BeginTick_rejects_null_content()
    {
        var zone = NewZone();

        Assert.Throws<ArgumentNullException>(() => zone.BeginTick(new Tick(1), null!));
        Assert.False(zone.IsTickOpen);
        Assert.Equal(0, zone.Tick.Value);
        Assert.Same(ContentSnapshot.Empty, zone.Content);
    }

    /// <summary>A consumed tick cannot be simulated again.</summary>
    [Fact]
    public void BeginTick_rejects_a_repeated_tick()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(4), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => zone.BeginTick(new Tick(4), ContentSnapshot.Empty));
        Assert.False(zone.IsTickOpen);
        Assert.Equal(4, zone.Tick.Value);
        Assert.NotNull(zone.Changes.Latest);
    }

    /// <summary>The starting tick can be simulated once and never again.</summary>
    [Fact]
    public void BeginTick_accepts_the_current_tick_only_once()
    {
        var zone = NewZone();
        zone.BeginTick(Tick.Zero, ContentSnapshot.Empty);
        zone.EndTick();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => zone.BeginTick(Tick.Zero, ContentSnapshot.Empty));
        Assert.Equal(0, zone.Tick.Value);
        Assert.NotNull(zone.Changes.Latest);
    }

    /// <summary>Repeating a tick that is still open is rejected before time advances.</summary>
    [Fact]
    public void BeginTick_rejects_the_same_tick_twice_in_one_cycle()
    {
        var zone = NewZone();

        zone.BeginTick(new Tick(6), ContentSnapshot.Empty);

        Assert.Throws<InvalidOperationException>(() => zone.BeginTick(new Tick(6), ContentSnapshot.Empty));
        Assert.Equal(6, zone.Tick.Value);
        Assert.True(zone.IsTickOpen);
    }

    /// <summary>The table answers for any tick a client has seen, however old.</summary>
    [Fact]
    public void A_component_written_once_stays_changed_for_every_older_tick()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), WorldPosition.Zero, Direction.None));
        using (var scope = zone.World.Write<Position>(entity))
        {
            scope.Value = new Position(Map(), WorldPosition.Zero, Direction.Down);
        }

        zone.EndTick();

        for (var tick = 2; tick <= 1000; tick++)
        {
            zone.BeginTick(new Tick(tick), ContentSnapshot.Empty);
            zone.EndTick();
        }

        Assert.True(zone.Changes.ChangedSince(entity, 0).Has(ComponentId.Position));
        Assert.True(zone.Changes.ChangedSince(entity, -1).Has(ComponentId.Position));
        Assert.True(zone.Changes.ChangedSince(entity, 1).IsEmpty);
    }

    /// <summary>A reused slot does not inherit what was written to the entity that had it before.</summary>
    [Fact]
    public void A_reused_slot_starts_with_nothing_changed()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        var first = zone.World.Create(Key);
        _ = zone.World.Add(first, new Position(Map(), WorldPosition.Zero, Direction.None));
        using (var scope = zone.World.Write<Position>(first))
        {
            scope.Value = new Position(Map(), WorldPosition.Zero, Direction.Down);
        }

        zone.EndTick();

        zone.BeginTick(new Tick(2), ContentSnapshot.Empty);
        zone.World.Destroy(first);
        zone.EndTick();

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        var second = zone.World.Create(Key);
        zone.EndTick();

        Assert.Equal(first.Index, second.Index);
        Assert.False(zone.Changes.ChangedSince(second, 0).Has(ComponentId.Position));
    }

    /// <summary>A rejected commit leaves the tick open, and AbortTick unwedges it.</summary>
    [Fact]
    public void A_rejected_commit_is_recoverable_through_AbortTick()
    {
        var zone = NewZone();
        zone.Changes.Commit(new ReplicationFrame(new Tick(5), [], []));

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        _ = zone.World.Create(Key);

        Assert.Throws<ArgumentException>(() => zone.EndTick());
        Assert.True(zone.IsTickOpen);

        zone.AbortTick();

        Assert.False(zone.IsTickOpen);
        Assert.Equal(0, zone.World.Changes.DirtyCount);
        Assert.Empty(zone.World.Changes.StructuralChanges.ToArray());

        zone.BeginTick(new Tick(6), ContentSnapshot.Empty);
        zone.EndTick();
        Assert.Equal(6, zone.Changes.Latest!.Value.Tick.Value);
    }

    /// <summary>An abort raises the epoch: what was written in the tick is unknown to every client.</summary>
    [Fact]
    public void Every_AbortTick_raises_the_epoch()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        zone.EndTick();
        Assert.Equal(0, zone.Changes.Epoch);

        zone.BeginTick(new Tick(2), ContentSnapshot.Empty);
        zone.AbortTick();
        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        zone.AbortTick();

        Assert.Equal(2, zone.Changes.Epoch);
        Assert.Null(zone.Changes.Latest);
        Assert.Throws<ArgumentException>(
            () => zone.Changes.Commit(new ReplicationFrame(new Tick(3), [], [])));
    }

    /// <summary>Aborting without an open tick is a caller error, like ending one.</summary>
    [Fact]
    public void AbortTick_requires_an_open_tick()
    {
        var zone = NewZone();

        Assert.Throws<InvalidOperationException>(() => zone.AbortTick());
    }

    /// <summary>Aborting consumes the tick: the zone never rewinds time.</summary>
    [Fact]
    public void AbortTick_does_not_rewind_the_tick()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(2), ContentSnapshot.Empty);

        zone.AbortTick();

        Assert.Equal(2, zone.Tick.Value);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => zone.BeginTick(new Tick(2), ContentSnapshot.Empty));

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        zone.EndTick();
        Assert.NotNull(zone.Changes.Latest);
    }

    /// <summary>The same zone, tick, and stream always produce the same sequence.</summary>
    [Fact]
    public void Random_streams_are_deterministic()
    {
        var first = NewZone(worldSeed: 42);
        var second = NewZone(worldSeed: 42);
        var tick = new Tick(9);

        Assert.Equal(
            Draw(first, tick, RandomStream.Loot, 4),
            Draw(second, tick, RandomStream.Loot, 4));
        Assert.Equal(first.Random.Seed(tick, RandomStream.Loot), second.Random.Seed(tick, RandomStream.Loot));
    }

    /// <summary>Different world seeds, zones, and ticks produce different sequences.</summary>
    [Fact]
    public void Random_streams_vary_with_the_seed_zone_and_tick()
    {
        var tick = new Tick(3);
        var baseline = Draw(NewZone(worldSeed: 1), tick, RandomStream.Loot, 4);

        Assert.NotEqual(baseline, Draw(NewZone(worldSeed: 2), tick, RandomStream.Loot, 4));
        Assert.NotEqual(baseline, Draw(NewZone(worldSeed: 1), tick.Next, RandomStream.Loot, 4));

        var otherZone = new ZoneState(
            OtherZone,
            new World(),
            ContentSnapshot.Empty,
            new ZoneSpatialIndex(),
            worldSeed: 1);
        Assert.NotEqual(baseline, Draw(otherZone, tick, RandomStream.Loot, 4));
    }

    /// <summary>Each named stream advances independently of the others.</summary>
    [Fact]
    public void Random_streams_are_isolated_from_each_other()
    {
        var tick = new Tick(3);
        var zone = NewZone(worldSeed: 7);

        var loot = Draw(zone, tick, RandomStream.Loot, 6);
        var ai = Draw(zone, tick, RandomStream.Ai, 6);
        var aiAfterLoot = Draw(NewZone(worldSeed: 7), tick, RandomStream.Ai, 6);

        Assert.NotEqual(loot, ai);
        Assert.Equal(ai, aiAfterLoot);
        Assert.NotEqual(zone.Random.Seed(tick, RandomStream.Loot), zone.Random.Seed(tick, RandomStream.Ai));
    }

    /// <summary>Two zones that apply the same operations produce byte-identical frames.</summary>
    [Fact]
    public void Equal_operation_sequences_produce_equal_frames()
    {
        var first = NewZone();
        var second = NewZone();

        Drive(first);
        Drive(second);

        var firstFrame = first.Changes.Latest!.Value;
        var secondFrame = second.Changes.Latest!.Value;

        Assert.Equal(firstFrame.Tick, secondFrame.Tick);
        Assert.Equal(firstFrame.Changes.ToArray(), secondFrame.Changes.ToArray());
        Assert.Equal(firstFrame.Structural.ToArray(), secondFrame.Structural.ToArray());
    }

    /// <summary>Applies one representative tick to a zone.</summary>
    private static void Drive(ZoneState zone)
    {
        zone.BeginTick(new Tick(8), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), WorldPosition.Zero, Direction.Left));
        zone.Spatial.Add(entity, zone.World.Read<Position>(entity), collidable: false);

        using (var scope = zone.World.Write<Position>(entity))
        {
            scope.Value = new Position(Map(), WorldPosition.Zero, Direction.Down);
        }

        zone.Spatial.Move(
            entity,
            new Position(Map(), WorldPosition.Zero, Direction.Left),
            zone.World.Read<Position>(entity),
            collidable: false);

        zone.EndTick();
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>The map used by the zone fixtures.</summary>
    private static MapId Map() => new(Guid.Parse("55555555-5555-5555-5555-555555555555"));
}
