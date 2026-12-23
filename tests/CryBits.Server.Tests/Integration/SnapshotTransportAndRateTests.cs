using System.Buffers;
using CryBits.Client.Replication;
using CryBits.Contracts.Components;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Interest;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers ADR-075 delivery and cadence: first view and warps on the reliable bulk lane, deltas on the
/// unreliable snapshot lane, snapshot rate independent of tick rate, and packet bandwidth under loss.
/// </summary>
public sealed class SnapshotTransportAndRateTests
{
    [Fact]
    public async Task The_first_view_travels_reliably_on_bulk_and_deltas_use_unreliable_snapshots()
    {
        using var harness = new RuntimeHarness();
        EntityHandle player = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync(supportsUnreliableSnapshots: true);

        harness.Tick();

        var first = Assert.Single(session.Transport.Sent);
        Assert.Equal(ChannelKind.Bulk, first.Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, first.Delivery);
        Assert.True(TryDecodeSnapshot(first.Channel, first.Payload, out SnapshotReadResult keyframe));
        Assert.True(keyframe.Success);
        Assert.True((keyframe.Header.Flags & SnapshotFlags.Keyframe) != 0);
        Assert.Equal(harness.ZoneId, keyframe.Header.Zone);
        Assert.Contains(
            keyframe.Spawns,
            spawn => spawn.Key == harness.Zone.World.Entities.Key(player));
        Assert.True(session.Actor.Observer.AcknowledgeSnapshot(keyframe.Header.SnapshotSequence));

        harness.Tick();

        var deltaFrame = Assert.Single(session.Transport.Sent.Skip(1));
        Assert.Equal(ChannelKind.Snapshots, deltaFrame.Channel);
        Assert.Equal(DeliveryMode.UnreliableSequenced, deltaFrame.Delivery);
        SnapshotReadResult delta = SnapshotCodec.Read(new ReadOnlySequence<byte>(deltaFrame.Payload));
        Assert.True(delta.Success);
        Assert.Equal(keyframe.Header.SnapshotSequence, delta.Header.BaselineSequence);
        Assert.Equal(keyframe.Header.SnapshotSequence + 1, delta.Header.SnapshotSequence);
        Assert.True(delta.Header.Flags == SnapshotFlags.None);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    public async Task Snapshot_rate_is_independent_of_the_tick_rate(int rate)
    {
        using var harness = new RuntimeHarness(snapshotRate: rate, systems: []);
        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync(supportsUnreliableSnapshots: true);

        const int TickRate = 30;
        const int Seconds = 30;
        int ticks = TickRate * Seconds;
        var processed = 0;
        var snapshots = 0;

        for (var tick = 1; tick <= ticks; tick++)
        {
            harness.Tick();
            while (processed < session.Transport.Sent.Count)
            {
                var frame = session.Transport.Sent[processed++];
                if (!TryDecodeSnapshot(frame.Channel, frame.Payload, out SnapshotReadResult snapshot)
                    || !snapshot.Success)
                {
                    continue;
                }

                snapshots++;
                Assert.True(session.Actor.Observer.AcknowledgeSnapshot(snapshot.Header.SnapshotSequence));
            }
        }

        Assert.Equal(rate * Seconds, snapshots);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    [InlineData(30)]
    public async Task Two_hundred_entities_update_within_six_seconds_under_five_percent_loss(int rate)
    {
        const int TickRate = 30;
        const int Entities = 200;
        const int Seconds = 12;
        const int MaxUpdateLagTicks = 6 * TickRate;

        var mutator = new MutateNpcsProbeSystem();
        using var harness = new RuntimeHarness(
            snapshotRate: rate,
            systems: [mutator]);
        var keys = new List<EntityKey>(Entities);
        for (var index = 0; index < Entities; index++)
        {
            EntityHandle npc = ReplicationTestKit.NewNpc(
                harness.Zone,
                2 + (index % 20),
                2 + (index / 20));
            keys.Add(harness.Zone.World.Entities.Key(npc));
        }

        _ = harness.SpawnPlayer();
        var keySet = keys.ToHashSet();
        JoinedSession session = await harness.JoinAsync(supportsUnreliableSnapshots: true);
        var random = DeterministicRandom.Create(0xE05_0400UL ^ (ulong)rate);
        var synchronizer = new ReplicaSynchronizer(new ReplicaWorld(), harness.ZoneId);
        var aliasKeys = new Dictionary<uint, EntityKey>();
        var lastSeen = new Dictionary<EntityKey, long>();
        var updated = new HashSet<EntityKey>();
        var maxLag = new Dictionary<EntityKey, long>();
        long receivedBytes = 0;
        var lost = 0;
        var processed = 0;
        var applied = 0;

        for (var tick = 1; tick <= TickRate * Seconds; tick++)
        {
            var tickResult = harness.Tick();
            Assert.True(tickResult.ZonesFaulted == 0, $"tick {tick}: {tickResult}");
            long now = harness.CurrentTick.Value;

            while (processed < session.Transport.Sent.Count)
            {
                var frame = session.Transport.Sent[processed++];
                if (!TryDecodeSnapshot(frame.Channel, frame.Payload, out SnapshotReadResult snapshot)
                    || !snapshot.Success)
                {
                    continue;
                }

                bool reliable = frame.Channel == ChannelKind.Bulk;
                if (!reliable && random.NextInt32(1000) < 50)
                {
                    lost++;
                    continue;
                }

                if (!synchronizer.Apply(snapshot).Applied)
                {
                    Assert.Fail($"Snapshot {snapshot.Header.SnapshotSequence} at {rate} Hz did not apply.");
                }

                applied++;
                receivedBytes += frame.Payload.Length;
                foreach (EntitySpawnSnapshot spawn in snapshot.Spawns)
                {
                    aliasKeys[spawn.Id.Value] = spawn.Key;
                    NoteSeen(spawn.Key, now, keySet, lastSeen, maxLag);
                }

                foreach (EntityUpdateSnapshot update in snapshot.Updates)
                {
                    if (aliasKeys.TryGetValue(update.Id.Value, out EntityKey key))
                    {
                        NoteSeen(key, now, keySet, lastSeen, maxLag);
                        if (keySet.Contains(key))
                        {
                            updated.Add(key);
                        }
                    }
                }

                Assert.True(session.Actor.Observer.AcknowledgeSnapshot(snapshot.Header.SnapshotSequence));
            }
        }

        double seconds = Seconds;
        double bytesPerSecond = receivedBytes / seconds;
        _ = harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{rate}Hz: snapshots={applied} lost={lost} bytesPerSecond={bytesPerSecond:F0} maxLagTicks={(maxLag.Count == 0 ? 0 : maxLag.Values.Max())} visible={observer?.VisibleEntityCount} assigned={observer?.AssignedAliases.Count} pending={observer?.PendingSpawns.Length} unaliased={observer?.UnaliasedCount}");

        Assert.True(lost > 0, "The 5% loss rule must have dropped at least one snapshot.");
        Assert.Equal(Entities, lastSeen.Count);
        Assert.Equal(Entities, updated.Count);
        Assert.All(
            keys,
            key => Assert.True(
                maxLag[key] <= MaxUpdateLagTicks,
                $"Entity {key} waited {maxLag[key]} ticks between updates at {rate} Hz; the stated bound is {MaxUpdateLagTicks}."));
        Assert.InRange(bytesPerSecond, 1, 40_000);
    }

    private static void NoteSeen(
        EntityKey key,
        long tick,
        HashSet<EntityKey> watched,
        Dictionary<EntityKey, long> lastSeen,
        Dictionary<EntityKey, long> maxLag)
    {
        if (!watched.Contains(key))
        {
            return;
        }

        long previous = lastSeen.TryGetValue(key, out long seen) ? seen : 0;
        long gapTicks = tick - previous;
        if (!maxLag.TryGetValue(key, out long current) || gapTicks > current)
        {
            maxLag[key] = gapTicks;
        }

        lastSeen[key] = tick;
    }

    private static bool TryDecodeSnapshot(
        ChannelKind channel,
        byte[] bytes,
        out SnapshotReadResult snapshot)
    {
        ReadOnlyMemory<byte> payload;
        if (channel == ChannelKind.Bulk)
        {
            FrameReadResult read = FrameCodec.Read(new ReadOnlySequence<byte>(bytes));
            if (!read.Success || read.Header.MessageId != MessageIds.KeyframeResponse)
            {
                snapshot = default;
                return false;
            }

            byte[] message = read.Payload.IsSingleSegment
                ? read.Payload.FirstSpan.ToArray()
                : read.Payload.ToArray();
            if (!MessageRegistry.TryRead(MessageIds.KeyframeResponse, message, out object? decoded)
                || decoded is not CryBits.Networking.Messages.KeyframeResponse response)
            {
                snapshot = default;
                return false;
            }

            payload = response.Payload;
        }
        else if (channel == ChannelKind.Snapshots)
        {
            payload = bytes;
        }
        else
        {
            snapshot = default;
            return false;
        }

        snapshot = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));
        return true;
    }

}

/// <summary>Mutates every NPC's vitals once per tick so the packet budget has to share updates.</summary>
[System(Phase = SystemPhase.Simulation, Reads = [typeof(NpcState)], Writes = [typeof(Vitals)])]
internal sealed class MutateNpcsProbeSystem : ISystem
{
    /// <summary>Whether the probe mutates entities on this tick.</summary>
    public bool Enabled { get; set; } = true;

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (!Enabled)
        {
            return;
        }

        foreach (EntityHandle handle in context.World.Entities.Alive())
        {
            if (!context.World.Has<NpcState>(handle) || !context.World.Has<Vitals>(handle))
            {
                continue;
            }

            using var write = context.World.Write<Vitals>(handle);
            write.Value = write.Value with { Hp = write.Value.Hp == 3 ? 7 : 3 };
        }
    }
}
