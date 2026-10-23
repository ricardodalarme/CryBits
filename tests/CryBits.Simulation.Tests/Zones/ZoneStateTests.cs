using CryBits.Content.Catalogs;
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
    private static readonly EntityKey Key = new(Guid.Parse("44444444-4444-4444-4444-444444444444"));
    private static readonly ContentRevision RevisionOne = new(Guid.Parse("66666666-6666-6666-6666-666666666666"));
    private static readonly ContentRevision RevisionTwo = new(Guid.Parse("77777777-7777-7777-7777-777777777777"));

    /// <summary>Creates a zone whose world has the Position component registered.</summary>
    private static ZoneState NewZone(int journalCapacity = ReplicationJournal.DefaultCapacity)
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        return new ZoneState(Zone, world, ContentSnapshot.Empty, new ZoneSpatialIndex(), new ReplicationJournal(journalCapacity));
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
