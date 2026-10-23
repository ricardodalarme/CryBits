using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Verifies that the tick context exposes exactly the zone state it was given and rejects absent parts.
/// </summary>
public sealed class SystemContextTests
{
    /// <summary>The context exposes the world, content, timing, index, journal, and streams it was handed.</summary>
    [Fact]
    public void The_context_exposes_its_state()
    {
        var world = SchedulingTestKit.NewWorld();
        var spatial = new ZoneSpatialIndex();
        var journal = new ReplicationJournal(4);
        var random = new ZoneRandomStreams(SchedulingTestKit.WorldSeed, SchedulingTestKit.Zone);
        var tick = new TickContext(
            new Tick(11),
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);

        var context = new SystemContext(world, SchedulingTestKit.Content, tick, spatial, journal, random);

        Assert.Same(world, context.World);
        Assert.Same(SchedulingTestKit.Content, context.Content);
        Assert.Equal(tick, context.Tick);
        Assert.Same(spatial, context.Spatial);
        Assert.Same(journal, context.Journal);
        Assert.Equal(SchedulingTestKit.Zone, context.Random.Zone);
        Assert.Equal(SchedulingTestKit.WorldSeed, context.Random.WorldSeed);
    }

    /// <summary>A context cannot exist without the zone state a system is allowed to touch.</summary>
    [Fact]
    public void The_context_rejects_absent_parts()
    {
        var world = SchedulingTestKit.NewWorld();
        var tick = new TickContext(
            Tick.Zero,
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);
        var random = new ZoneRandomStreams(SchedulingTestKit.WorldSeed, SchedulingTestKit.Zone);

        Assert.Throws<ArgumentNullException>(() => new SystemContext(
            null!, ContentSnapshot.Empty, tick, new ZoneSpatialIndex(), new ReplicationJournal(), random));
        Assert.Throws<ArgumentNullException>(() => new SystemContext(
            world, null!, tick, new ZoneSpatialIndex(), new ReplicationJournal(), random));
        Assert.Throws<ArgumentNullException>(() => new SystemContext(
            world, ContentSnapshot.Empty, tick, null!, new ReplicationJournal(), random));
        Assert.Throws<ArgumentNullException>(() => new SystemContext(
            world, ContentSnapshot.Empty, tick, new ZoneSpatialIndex(), null!, random));
    }

    /// <summary>A default tick context cannot drive a deterministic tick, so it is rejected at construction.</summary>
    [Fact]
    public void The_context_rejects_a_default_tick_context()
    {
        var world = SchedulingTestKit.NewWorld();
        var random = new ZoneRandomStreams(SchedulingTestKit.WorldSeed, SchedulingTestKit.Zone);

        Assert.Throws<InvalidOperationException>(() => new SystemContext(
            world,
            ContentSnapshot.Empty,
            default,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            random));
    }

    /// <summary>Random streams that belong to no zone cannot seed a deterministic tick.</summary>
    [Fact]
    public void The_context_rejects_random_streams_without_a_zone()
    {
        var world = SchedulingTestKit.NewWorld();
        var tick = new TickContext(
            new Tick(3),
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);
        var random = new ZoneRandomStreams(SchedulingTestKit.WorldSeed, ZoneId.Empty);

        Assert.Throws<ArgumentException>(() => new SystemContext(
            world,
            SchedulingTestKit.Content,
            tick,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            random));
    }

    /// <summary>The tick and the random streams must agree on the world seed the tick declares.</summary>
    [Fact]
    public void The_context_rejects_a_world_seed_disagreement()
    {
        var world = SchedulingTestKit.NewWorld();
        var tick = new TickContext(
            new Tick(3),
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);

        Assert.Throws<ArgumentException>(() => new SystemContext(
            world,
            SchedulingTestKit.Content,
            tick,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            new ZoneRandomStreams(SchedulingTestKit.WorldSeed + 1, SchedulingTestKit.Zone)));
    }

    /// <summary>The tick and the content snapshot must agree on the revision the tick declares.</summary>
    [Fact]
    public void The_context_rejects_a_content_revision_disagreement()
    {
        var world = SchedulingTestKit.NewWorld();
        var tick = new TickContext(
            new Tick(3),
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);

        Assert.Throws<ArgumentException>(() => new SystemContext(
            world,
            ContentSnapshot.Empty,
            tick,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            new ZoneRandomStreams(SchedulingTestKit.WorldSeed, SchedulingTestKit.Zone)));
    }

    /// <summary>The context exposes the buffers of the phase boundary when it is built with them.</summary>
    [Fact]
    public void The_context_exposes_the_phase_boundary_buffers()
    {
        var world = SchedulingTestKit.NewWorld();
        var boundary = new BuffersPhaseBoundary(world);
        var tick = new TickContext(
            new Tick(5),
            new TickRate(20),
            SchedulingTestKit.Revision,
            SchedulingTestKit.WorldSeed);

        var context = new SystemContext(
            world,
            SchedulingTestKit.Content,
            tick,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            new ZoneRandomStreams(SchedulingTestKit.WorldSeed, SchedulingTestKit.Zone),
            boundary.Commands,
            boundary.Events,
            boundary.Structural);

        Assert.Same(boundary.Commands, context.Commands);
        Assert.Same(boundary.Events, context.Events);
        Assert.Same(boundary.Structural, context.Structural);
    }

    /// <summary>A context built without a boundary carries no buffers, so a system cannot emit into nothing.</summary>
    [Fact]
    public void The_context_without_a_boundary_carries_no_buffers()
    {
        var context = SchedulingTestKit.NewContext(SchedulingTestKit.NewWorld());

        Assert.Null(context.Commands);
        Assert.Null(context.Events);
        Assert.Null(context.Structural);
    }
}
