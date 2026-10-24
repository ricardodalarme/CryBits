using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Tests.Replication;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the snapshot flow control the composed tick applies: the slow-client hint reaches the interest
/// policy, a deferred spawn is retried, and the local player is never starved.
/// </summary>
public sealed class SnapshotFlowControlTests
{
    private static readonly SnapshotBandwidthPolicy TinyBudget = new(1, 1);
    private static readonly SnapshotBandwidthPolicy DefaultBudget = new(24 * 1024, 8 * 1024);

    [Fact]
    public async Task A_slow_client_hint_lowers_the_interest_radius()
    {
        using var harness = new RuntimeHarness(
            radiusChunks: 2,
            flowPolicy: new SnapshotClientFlowPolicy
            {
                SlowClientBacklogSnapshots = 1,
                SlowClientIntervalTicks = 2,
            });

        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();

        // The first snapshot is unacknowledged, so the next build sees one snapshot of backlog.
        harness.Tick();
        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.IsSlowClient);
        Assert.Equal(1, observer.Policy.RadiusChunks);
    }

    [Fact]
    public async Task A_deferred_spawn_is_retried_until_it_fits()
    {
        using var harness = new RuntimeHarness(radiusChunks: 2, budget: TinyBudget);
        _ = harness.SpawnPlayer();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        EntityKey npcKey = harness.Zone.World.Entities.Key(npc);
        JoinedSession session = await harness.JoinAsync();

        harness.Tick();

        SnapshotReadResult first = DecodeLast(session);
        Assert.DoesNotContain(first.Spawns, spawn => spawn.Key == npcKey);
        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.Contains(observer.PendingSpawns.ToArray(), handle => handle == npc);

        // A budget that fits both entities: the spawn that was deferred is retried, not lost.
        harness.Interest.SetPolicy(
            session.Id,
            new InterestPolicy(2, budget: DefaultBudget));

        harness.Tick();

        SnapshotReadResult second = DecodeLast(session);
        Assert.Contains(second.Spawns, spawn => spawn.Key == npcKey);
    }

    [Fact]
    public async Task The_local_player_is_never_deferred()
    {
        using var harness = new RuntimeHarness(radiusChunks: 2, budget: TinyBudget);
        _ = harness.SpawnPlayer();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        JoinedSession session = await harness.JoinAsync();

        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        SnapshotReadResult decoded = DecodeLast(session);

        Assert.Contains(decoded.Spawns, spawn => spawn.Id == observer.LocalPlayer);
        Assert.Equal(1, harness.Metrics.SnapshotsDeferredCount);
    }

    private static SnapshotReadResult DecodeLast(JoinedSession session) =>
        SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[^1]));
}
