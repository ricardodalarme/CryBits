using CryBits.Client.Replication;
using CryBits.Client.Startup;
using CryBits.Core.Ids;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Replication;

public sealed class ClientSkyClockTests
{
    private const double Frame = 1.0 / 60;
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Sky_clock_advances_ten_seconds_with_no_position_updates()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var runtime = new ClientRuntime(sync);
        var sky = new SkyState();

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    serverTick: 300,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)]
                )
            )
        );

        Assert.Equal(300ul, runtime.ServerTick);
        sky.Advance(Frame, runtime.ServerTick, 30);
        var start = sky.Seconds;
        var previous = start;

        uint sequence = 1;
        ulong tick = 300;
        for (var frame = 0; frame < 600; frame++)
        {
            if (frame % 2 == 1)
            {
                var baseline = sequence;
                sequence++;
                tick++;
                runtime.ApplySnapshot(
                    SnapshotFactory.Decode(
                        SnapshotFactory.Encode(sequence, baselineSequence: baseline, serverTick: tick)
                    )
                );
            }

            sky.Advance(Frame, runtime.ServerTick, 30);
            Assert.True(sky.Seconds >= previous);
            previous = sky.Seconds;
        }

        Assert.Equal(600ul, runtime.ServerTick);
        Assert.Equal(start + 10, sky.Seconds, 2);

        // An out-of-order stale snapshot must not pull ServerTick backwards.
        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(2, baselineSequence: 1, serverTick: 301)));
        Assert.Equal(600ul, runtime.ServerTick);
    }
}
