using CryBits.Contracts.Modules;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Simulation.Tests.Modules;

internal static class TestTick
{
    public static void Run(
        SystemGraph systems,
        World world,
        CommandBuffer commands,
        ContentSnapshot? content = null,
        long tick = 1)
    {
        content ??= ContentSnapshot.Empty.WithRevision(new ContentRevision(new Guid(1, 0, 0, new byte[8])));
        systems.Execute(new SystemContext(
            world,
            content,
            TickContext.Create(new Tick(tick), new TickRate(20), content.Revision, 7),
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            new ZoneRandomStreams(7, new ZoneId(new Guid(2, 0, 0, new byte[8]))),
            commands,
            new EventBuffer(),
            null));
    }
}
