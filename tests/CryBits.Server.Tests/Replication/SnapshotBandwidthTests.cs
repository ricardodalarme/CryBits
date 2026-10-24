using CryBits.Core.Ids;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the bandwidth policy: priority ordering, deferral, the slow-client budget, and the guarantee
/// that the builder never waits for a client.
/// </summary>
public sealed class SnapshotBandwidthTests
{
    [Fact]
    public void TheLocalPlayerIsAlwaysSentEvenOverBudget()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(1, 1));
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        SnapshotBuildResult result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.Equal(1, result.SpawnCount);
        Assert.Equal(1, result.DeferredCount);

        SnapshotReadResult decoded = ReplicationHarness.Decode(result);
        Assert.Single(decoded.Spawns);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), decoded.Spawns[0].Id);
    }

    [Fact]
    public void ADeferredEntityIsRetriedUntilItFits()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(1, 1));
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        SnapshotBuildResult first = harness.Tick();
        Assert.Equal(1, first.DeferredCount);
        Assert.DoesNotContain(
            harness.Zone.World.Entities.Key(npc),
            ReplicationHarness.Decode(first).Spawns.Select(spawn => spawn.Key));

        harness.Ack(first.SnapshotSequence);
        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024)));

        SnapshotBuildResult second = harness.Tick();

        Assert.Equal(0, second.DeferredCount);
        Assert.Equal(1, second.SpawnCount);
        Assert.Contains(
            harness.Zone.World.Entities.Key(npc),
            ReplicationHarness.Decode(second).Spawns.Select(spawn => spawn.Key));
    }

    [Fact]
    public void ADeferredSpawnThatLeavesBeforeItIsAcknowledgedProducesNoDespawn()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(1, 1));
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        SnapshotBuildResult first = harness.Tick();
        Assert.Equal(1, first.DeferredCount);
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Despawn(zone, npc));

        Assert.Equal(0, second.DespawnCount);
        Assert.Equal(0, second.SpawnCount);
    }

    [Fact]
    public void DespawnsAreNeverBudgeted()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));
        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Despawn(zone, npc));

        Assert.Equal(1, second.DespawnCount);
        Assert.Single(ReplicationHarness.Decode(second).Despawns);
    }

    [Fact]
    public void ASlowClientGetsTheReducedBudgetAndAReducedRadiusHint()
    {
        var harness = new ReplicationHarness(radiusChunks: 3);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 14, 10);

        SnapshotBuildResult healthy = harness.Tick();
        Assert.False(healthy.Flow.ReducedBudget);
        Assert.Equal(3, healthy.Flow.SuggestedRadiusChunks);

        harness.Interest.SetSlowClient(harness.Session, true);
        SnapshotBuildResult slow = harness.Tick();

        Assert.True(slow.Flow.ReducedBudget);
        Assert.True(slow.Flow.SuggestedSlowClient);
        Assert.Equal(2, slow.Flow.SuggestedRadiusChunks);
        Assert.True(slow.BytesUsed <= healthy.BytesUsed);
    }

    [Fact]
    public void ASlowClientSkipsTicksInsteadOfQueueingWork()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetSlowClient(harness.Session, true);

        var statuses = new List<SnapshotBuildStatus>();
        for (var tick = 0; tick < 12; tick++)
        {
            statuses.Add(harness.Tick().Status);
        }

        Assert.Contains(SnapshotBuildStatus.Skipped, statuses);
        Assert.Contains(SnapshotBuildStatus.Delta, statuses);
    }

    [Fact]
    public void TheBuilderNeverWaitsForAClient()
    {
        var harness = new ReplicationHarness();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        for (var tick = 0; tick < 100; tick++)
        {
            // A synchronous build is the proof that no code path waits for an acknowledgement.
            SnapshotBuildResult result = harness.Tick();
            Assert.True(result.Status is SnapshotBuildStatus.Delta or SnapshotBuildStatus.Keyframe or SnapshotBuildStatus.Skipped);
        }

        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.True(ledger.Backlog <= ObserverReplicationLedger.MaxUnacknowledgedSnapshots);
    }

    [Fact]
    public void ALosingClientFallsBackToAKeyframeInsteadOfGrowingTheRing()
    {
        var harness = new ReplicationHarness();
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        var statuses = new List<SnapshotBuildStatus>();
        for (var tick = 0; tick < 400; tick++)
        {
            statuses.Add(harness.Tick().Status);
        }

        Assert.Contains(SnapshotBuildStatus.Keyframe, statuses);
        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.True(ledger.Backlog <= ObserverReplicationLedger.MaxUnacknowledgedSnapshots);
    }

    [Fact]
    public void NonLocalRecordsNeverExceedTheBudget()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(1500, 1500));
        for (var index = 0; index < 20; index++)
        {
            _ = ReplicationTestKit.NewNpc(harness.Zone, 10 + index, 10);
        }

        SnapshotBuildResult result = harness.Tick();

        // The local player is the only record guaranteed to fit; every other entity is subject to the
        // budget, so the local spawn plus the first neighbours fit and the rest is deferred.
        Assert.True(result.DeferredCount > 0);
        Assert.True(result.BytesUsed <= 1500);
        Assert.True(result.SpawnCount >= 1);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), ReplicationHarness.Decode(result).Spawns[0].Id);
    }

    [Fact]
    public void ADeferredUpdateIsRecoveredAfterTheSnapshotIsAcknowledged()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));
        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 3));

        Assert.Equal(0, second.UpdateCount);
        Assert.Equal(1, second.DeferredCount);

        // The client acknowledges the snapshot that omitted the vitals change. A baseline-only encoder
        // would now lose that change forever; the freshness ledger must replay it.
        harness.Ack(second.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));
        SnapshotBuildResult third = harness.Tick();

        Assert.Equal(1, third.UpdateCount);
        EntityUpdateSnapshot update = ReplicationHarness.Decode(third).Updates.Single();
        Assert.Equal(SnapshotComponentId.Mask(SnapshotComponentId.Vitals), update.ComponentMask);
        Assert.True(SnapshotComponentBodyCodec.TryReadVitals(
            update.Components.Span[4..],
            out CryBits.Simulation.Contracts.Components.Vitals vitals));
        Assert.Equal(3, vitals.Hp);
    }

    [Fact]
    public void DeferralAcrossSeveralAcknowledgedSnapshotsStillConverges()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));

        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 9));
        harness.Ack(second.SnapshotSequence);
        SnapshotBuildResult third = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 13, 10));
        harness.Ack(third.SnapshotSequence);

        Assert.Equal(0, second.UpdateCount);
        Assert.Equal(0, third.UpdateCount);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));
        SnapshotBuildResult fourth = harness.Tick();

        EntityUpdateSnapshot update = ReplicationHarness.Decode(fourth).Updates.Single();
        ulong expected =
            SnapshotComponentId.Mask(SnapshotComponentId.Vitals)
            | SnapshotComponentId.Mask(SnapshotComponentId.Position);
        Assert.Equal(expected, update.ComponentMask);
    }

    [Fact]
    public void ASlowClientStillReceivesTheKeyframe()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        harness.Interest.SetSlowClient(harness.Session, true);
        harness.Builder.FlowPolicy.Validate();

        harness.State.AcknowledgeSnapshot(999);
        harness.Sync();
        SnapshotBuildResult result = harness.Builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.SpawnCount >= 1);
    }
}
