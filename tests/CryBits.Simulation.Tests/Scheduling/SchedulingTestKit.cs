using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>
/// Shared fixtures for the scheduling tests: a registered world, a zone identity, and a tick context.
/// </summary>
internal static class SchedulingTestKit
{
    /// <summary>The zone identity every scheduling context belongs to.</summary>
    internal static readonly ZoneId Zone = new(Guid.Parse("0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d"));

    /// <summary>The content revision every scheduling context pins.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("0f0e0d0c-0b0a-4908-8706-050403020100"));

    /// <summary>The world seed every scheduling context derives its streams from.</summary>
    internal const ulong WorldSeed = 4242UL;

    /// <summary>The content snapshot whose revision matches the tick context of every scheduling test.</summary>
    internal static readonly ContentSnapshot Content = ContentSnapshot.Empty.WithRevision(Revision);

    /// <summary>Creates a world with the three scheduling component types registered.</summary>
    internal static World NewWorld()
    {
        var world = new World();
        world.Components.Register<SchedulingPosition>(1);
        world.Components.Register<SchedulingVelocity>(2);
        world.Components.Register<SchedulingHealth>(3);
        return world;
    }

    /// <summary>Creates a component registry with the three scheduling component types registered.</summary>
    internal static ComponentRegistry NewComponents() => NewWorld().Components;

    /// <summary>Creates the tick context used by the scheduling tests.</summary>
    internal static SystemContext NewContext(World world, long tick = 0)
    {
        return new SystemContext(
            world,
            Content,
            new TickContext(new Tick(tick), new TickRate(20), Revision, WorldSeed),
            new ZoneSpatialIndex(),
            new ReplicationJournal(8),
            new ZoneRandomStreams(WorldSeed, Zone));
    }
}
