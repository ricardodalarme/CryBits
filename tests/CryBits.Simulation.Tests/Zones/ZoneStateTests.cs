using CryBits.Content.Catalogs;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Zones;

/// <summary>
/// Verifies that a zone owns one world, index, and journal, and that a tick pins content and produces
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
    private static ZoneState NewZone(int journalCapacity = ReplicationJournal.DefaultCapacity, ulong worldSeed = 1)
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        return new ZoneState(
            Zone,
            world,
            ContentSnapshot.Empty,
            new ZoneSpatialIndex(),
            new ReplicationJournal(journalCapacity),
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
        Assert.NotNull(zone.Journal);
        Assert.Equal(zone.World.Tick, zone.Tick);
        Assert.False(zone.IsTickOpen);
        Assert.Equal(1UL, zone.WorldSeed);
        Assert.Equal(Zone, zone.Random.Zone);
        Assert.Equal(1UL, zone.Random.WorldSeed);
    }

    /// <summary>The zone keeps the exact world, index, and journal it was constructed with.</summary>
    [Fact]
    public void The_constructor_keeps_the_exact_instances_it_was_given()
    {
        var world = new World();
        var spatial = new ZoneSpatialIndex();
        var journal = new ReplicationJournal(8);

        var zone = new ZoneState(Zone, world, ContentSnapshot.Empty, spatial, journal);

        Assert.Same(world, zone.World);
        Assert.Same(spatial, zone.Spatial);
        Assert.Same(journal, zone.Journal);
        Assert.Same(ContentSnapshot.Empty, zone.Content);
        Assert.Equal(8, zone.Journal.Capacity);
    }

    /// <summary>An empty identity cannot name a zone.</summary>
    [Fact]
    public void The_constructor_rejects_an_empty_zone_id()
    {
        Assert.Throws<ArgumentException>(
            () => new ZoneState(ZoneId.Empty, new World(), ContentSnapshot.Empty, new ZoneSpatialIndex(), new ReplicationJournal()));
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

        Assert.Equal(0, zone.Journal.Latest!.Value.Tick.Value);
    }

    /// <summary>EndTick appends exactly one frame and clears the change set.</summary>
    [Fact]
    public void EndTick_appends_one_frame_and_clears_the_change_set()
    {
        var zone = NewZone();
        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), new TilePosition(1, 1), WorldPosition.Zero, Direction.None));
        Assert.NotEqual(0, zone.World.Changes.StructuralChanges.Length);

        zone.EndTick();

        Assert.Equal(1, zone.Journal.Count);
        Assert.Equal(3, zone.Journal.Latest!.Value.Tick.Value);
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
        _ = zone.World.Add(entity, new Position(Map(), new TilePosition(2, 2), WorldPosition.Zero, Direction.None));

        using (var scope = zone.World.Write<Position>(entity))
        {
            scope.Value = new Position(Map(), new TilePosition(3, 3), WorldPosition.Zero, Direction.Down);
        }

        zone.EndTick();

        var frame = zone.Journal.Latest!.Value;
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
        Assert.Equal(0, zone.Journal.Count);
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
        Assert.Equal(1, zone.Journal.Count);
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
        Assert.Equal(1, zone.Journal.Count);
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

    /// <summary>Each completed tick appends exactly one frame.</summary>
    [Fact]
    public void Each_tick_appends_exactly_one_frame()
    {
        var zone = NewZone(journalCapacity: 8);

        for (var tick = 1; tick <= 3; tick++)
        {
            zone.BeginTick(new Tick(tick), ContentSnapshot.Empty);
            zone.EndTick();
        }

        Assert.Equal(3, zone.Journal.Count);
        Assert.True(zone.Journal.TryGetSince(Tick.Zero, out var frames));
        Assert.Equal([1L, 2L, 3L], frames.Select(static frame => frame.Tick.Value).ToArray());
    }

    /// <summary>
    /// A rejected append leaves the tick open, and AbortTick unwedges it without a frame. The retained
    /// frame ahead of the aborted tick is a later valid frame, so the abort only seals the baseline and
    /// leaves it in place.
    /// </summary>
    [Fact]
    public void A_rejected_append_is_recoverable_through_AbortTick()
    {
        var journal = new ReplicationJournal(4);
        journal.Append(new ReplicationFrame(new Tick(5), [], []));
        var zone = new ZoneState(Zone, new World(), ContentSnapshot.Empty, new ZoneSpatialIndex(), journal);

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        _ = zone.World.Create(Key);

        Assert.Throws<ArgumentException>(() => zone.EndTick());
        Assert.True(zone.IsTickOpen);
        Assert.Equal(1, journal.Count);

        zone.AbortTick();

        Assert.False(zone.IsTickOpen);
        Assert.Equal(1, journal.Count);
        Assert.Equal(0, zone.World.Changes.DirtyCount);
        Assert.Empty(zone.World.Changes.StructuralChanges.ToArray());
        Assert.False(journal.TryGetSince(new Tick(3), out _));
        Assert.True(journal.TryGetSince(new Tick(5), out var frames));
        Assert.Empty(frames);

        zone.BeginTick(new Tick(6), ContentSnapshot.Empty);
        zone.EndTick();
        Assert.Equal(2, journal.Count);
        Assert.Equal(6, journal.Latest!.Value.Tick.Value);
        Assert.False(journal.TryGetSince(new Tick(3), out _));
    }

    /// <summary>Aborting a tick invalidates every baseline a pre-abort consumer could have held.</summary>
    [Fact]
    public void AbortTick_invalidates_the_pre_abort_baseline()
    {
        var zone = NewZone(journalCapacity: 8);

        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        zone.EndTick();
        Assert.True(zone.Journal.TryGetSince(new Tick(1), out _));

        zone.BeginTick(new Tick(2), ContentSnapshot.Empty);
        _ = zone.World.Create(Key);
        zone.AbortTick();

        Assert.Null(zone.Journal.Latest);
        Assert.False(zone.Journal.TryGetSince(new Tick(1), out var frames));
        Assert.Empty(frames);
        Assert.False(zone.Journal.TryGetSince(new Tick(2), out _));

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.True(zone.Journal.TryGetSince(new Tick(3), out frames));
        Assert.Empty(frames);
        Assert.False(zone.Journal.TryGetSince(new Tick(2), out _));
        Assert.False(zone.Journal.TryGetSince(new Tick(1), out _));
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
        Assert.Equal(1, zone.Journal.Count);
    }

    /// <summary>Aborting the very first tick, tick zero, still seals that tick in the journal.</summary>
    [Fact]
    public void AbortTick_on_tick_zero_invalidates_tick_zero()
    {
        var zone = NewZone(journalCapacity: 4);

        zone.BeginTick(Tick.Zero, ContentSnapshot.Empty);
        _ = zone.World.Create(Key);
        zone.AbortTick();

        Assert.Null(zone.Journal.Latest);
        Assert.False(zone.Journal.TryGetSince(Tick.Zero, out var frames));
        Assert.Empty(frames);

        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.True(zone.Journal.TryGetSince(new Tick(1), out frames));
        Assert.Empty(frames);
        Assert.False(zone.Journal.TryGetSince(Tick.Zero, out _));
    }

    /// <summary>Two aborts in a row keep the invalid bound at the later tick.</summary>
    [Fact]
    public void Two_consecutive_aborts_invalidate_through_the_later_tick()
    {
        var zone = NewZone(journalCapacity: 4);

        zone.BeginTick(new Tick(1), ContentSnapshot.Empty);
        zone.AbortTick();

        zone.BeginTick(new Tick(2), ContentSnapshot.Empty);
        _ = zone.World.Create(Key);
        zone.AbortTick();

        Assert.Null(zone.Journal.Latest);
        Assert.False(zone.Journal.TryGetSince(new Tick(1), out _));
        Assert.False(zone.Journal.TryGetSince(new Tick(2), out _));
        Assert.Throws<ArgumentException>(
            () => zone.Journal.Append(new ReplicationFrame(new Tick(2), [], [])));

        zone.BeginTick(new Tick(3), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.True(zone.Journal.TryGetSince(new Tick(3), out var frames));
        Assert.Empty(frames);
        Assert.False(zone.Journal.TryGetSince(new Tick(2), out _));
    }

    /// <summary>An abort drops an evicted ring too: the retained window cannot survive it.</summary>
    [Fact]
    public void AbortTick_after_ring_eviction_clears_the_retained_window()
    {
        var zone = NewZone(journalCapacity: 2);

        for (var tick = 1; tick <= 3; tick++)
        {
            zone.BeginTick(new Tick(tick), ContentSnapshot.Empty);
            zone.EndTick();
        }

        Assert.Equal(2, zone.Journal.Count);

        zone.BeginTick(new Tick(4), ContentSnapshot.Empty);
        zone.AbortTick();

        Assert.Equal(0, zone.Journal.Count);
        Assert.Null(zone.Journal.Latest);
        Assert.False(zone.Journal.TryGetSince(new Tick(3), out _));
        Assert.False(zone.Journal.TryGetSince(new Tick(2), out _));
        Assert.Throws<ArgumentException>(
            () => zone.Journal.Append(new ReplicationFrame(new Tick(4), [], [])));

        zone.BeginTick(new Tick(5), ContentSnapshot.Empty);
        zone.EndTick();

        Assert.True(zone.Journal.TryGetSince(new Tick(5), out var frames));
        Assert.Empty(frames);
        Assert.False(zone.Journal.TryGetSince(new Tick(4), out _));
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
            new ReplicationJournal(),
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

        var firstFrame = first.Journal.Latest!.Value;
        var secondFrame = second.Journal.Latest!.Value;

        Assert.Equal(firstFrame.Tick, secondFrame.Tick);
        Assert.Equal(firstFrame.Changes.ToArray(), secondFrame.Changes.ToArray());
        Assert.Equal(firstFrame.Structural.ToArray(), secondFrame.Structural.ToArray());
    }

    /// <summary>Applies one representative tick to a zone.</summary>
    private static void Drive(ZoneState zone)
    {
        zone.BeginTick(new Tick(8), ContentSnapshot.Empty);
        var entity = zone.World.Create(Key);
        _ = zone.World.Add(entity, new Position(Map(), new TilePosition(6, 7), WorldPosition.Zero, Direction.Left));
        zone.Spatial.Add(entity, zone.World.Read<Position>(entity), collidable: true);

        using (var scope = zone.World.Write<Position>(entity))
        {
            scope.Value = new Position(Map(), new TilePosition(6, 8), WorldPosition.Zero, Direction.Down);
        }

        zone.Spatial.Move(
            entity,
            new Position(Map(), new TilePosition(6, 7), WorldPosition.Zero, Direction.Left),
            zone.World.Read<Position>(entity),
            collidable: true);

        zone.EndTick();
        zone.Spatial.Validate(zone.World);
    }

    /// <summary>The map used by the zone fixtures.</summary>
    private static MapId Map() => new(Guid.Parse("55555555-5555-5555-5555-555555555555"));
}
