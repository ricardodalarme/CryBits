using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests.Replication.Snapshots;

/// <summary>
/// Covers the bandwidth policy: priority ordering, deferral, the slow-client budget, and the guarantee
/// that the builder never waits for a client.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class SnapshotBandwidthTests
{
    [Fact]
    public void TheLocalPlayerIsAlwaysSentEvenOverBudget()
    {
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(1, 1));
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        var result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.Equal(1, result.SpawnCount);
        Assert.Equal(1, result.DeferredCount);

        var decoded = ReplicationHarness.Decode(result);
        Assert.Single(decoded.Spawns);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), decoded.Spawns[0].Id);
    }

    [Fact]
    public void ADeferredEntityIsRetriedUntilItFits()
    {
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(1, 1));
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        var first = harness.Tick();
        Assert.Equal(1, first.DeferredCount);
        Assert.DoesNotContain(
            harness.Zone.World.Entities.Key(npc),
            ReplicationHarness.Decode(first).Spawns.Select(spawn => spawn.Key)
        );

        harness.Ack(first.SnapshotSequence);
        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024))
        );

        var second = harness.Tick();

        Assert.Equal(0, second.DeferredCount);
        Assert.Equal(1, second.SpawnCount);
        Assert.Contains(
            harness.Zone.World.Entities.Key(npc),
            ReplicationHarness.Decode(second).Spawns.Select(spawn => spawn.Key)
        );
    }

    [Fact]
    public void ADeferredSpawnThatLeavesBeforeItIsAcknowledgedProducesNoDespawn()
    {
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(1, 1));
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        var first = harness.Tick();
        Assert.Equal(1, first.DeferredCount);
        harness.Ack(first.SnapshotSequence);

        var second = harness.Tick(zone => ReplicationTestKit.Despawn(zone, npc));

        Assert.Equal(0, second.DespawnCount);
        Assert.Equal(0, second.SpawnCount);
    }

    [Fact]
    public void DespawnsAreNeverBudgeted()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));
        var second = harness.Tick(zone => ReplicationTestKit.Despawn(zone, npc));

        Assert.Equal(1, second.DespawnCount);
        Assert.Single(ReplicationHarness.Decode(second).Despawns);
    }

    [Fact]
    public void ASlowClientGetsTheReducedBudgetAndAReducedRadiusHint()
    {
        var harness = new ReplicationHarness(radiusChunks: 3);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 14, 10);

        var healthy = harness.Tick();
        Assert.False(healthy.Flow.ReducedBudget);
        Assert.Equal(3, healthy.Flow.SuggestedRadiusChunks);

        harness.Interest.SetSlowClient(harness.Session, true);
        var slow = harness.Tick();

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
        var first = harness.Tick();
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
            var result = harness.Tick();
            Assert.True(
                result.Status
                    is SnapshotBuildStatus.Delta
                        or SnapshotBuildStatus.Keyframe
                        or SnapshotBuildStatus.Skipped
            );
        }

        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.True(ledger.Backlog <= ObserverReplicationLedger.MaxUnacknowledgedSnapshots);
    }

    [Fact]
    public void ALosingClientFallsBackToAKeyframeInsteadOfGrowingTheRing()
    {
        var harness = new ReplicationHarness();
        var first = harness.Tick();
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
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(800, 800));
        for (var index = 0; index < 20; index++)
        {
            _ = ReplicationTestKit.NewNpc(harness.Zone, 10 + index, 10);
        }

        var result = harness.Tick();

        // The local player is the only record guaranteed to fit; every other entity is subject to the
        // budget, so the local spawn plus the first neighbours fit and the rest is deferred.
        Assert.True(result.DeferredCount > 0);
        Assert.True(result.BytesUsed <= 800);
        Assert.True(result.SpawnCount >= 1);
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), ReplicationHarness.Decode(result).Spawns[0].Id);
    }

    [Fact]
    public void ADeferredUpdateIsRecoveredAfterTheSnapshotIsAcknowledged()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));
        var second = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 3));

        Assert.Equal(0, second.UpdateCount);
        Assert.Equal(1, second.DeferredCount);

        // The client acknowledges the snapshot that omitted the vitals change. A baseline-only encoder
        // would now lose that change forever; the freshness ledger must replay it.
        harness.Ack(second.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));
        var third = harness.Tick();

        Assert.Equal(1, third.UpdateCount);
        var update = ReplicationHarness.Decode(third).Updates.Single();
        Assert.Equal(
            [Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>()],
            ReplicationTestKit.EntryIds(update.Components.Span)
        );
        Assert.True(
            Contracts.Modules.ComponentBytes.TryRead(
                update.Components.Span[4..],
                out Gameplay.Shared.Vitals.VitalPools vitals
            )
        );
        Assert.Equal(3, vitals.Hp);
    }

    [Fact]
    public void DeferralAcrossSeveralAcknowledgedSnapshotsStillConverges()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));

        var second = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 9));
        harness.Ack(second.SnapshotSequence);
        var third = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 13, 10));
        harness.Ack(third.SnapshotSequence);

        Assert.Equal(0, second.UpdateCount);
        Assert.Equal(0, third.UpdateCount);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));
        var fourth = harness.Tick();

        var update = ReplicationHarness.Decode(fourth).Updates.Single();
        Assert.Equal(
            new[]
            {
                Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                ComponentId.Position,
            }.Order(),
            ReplicationTestKit.EntryIds(update.Components.Span)
        );
    }

    [Fact]
    public void ABackloggedClientUsesTheReducedBudgetEvenWithoutTheSlowFlag()
    {
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(24 * 1024, 200));
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 14, 10);

        harness.Interest.SetSlowClient(harness.Session, false);

        var latest = harness.Tick();
        for (var tick = 0; tick < 40 && !latest.Flow.SuggestedSlowClient; tick++)
        {
            latest = harness.Tick();
        }

        // The observer was never flagged slow; the backlog alone puts it on the reduced budget, and the
        // hint must say so.
        Assert.False(harness.Observer.IsSlowClient);
        Assert.True(latest.Flow.SuggestedSlowClient);
        Assert.True(latest.Flow.ReducedBudget);

        // The reduced 200-byte budget cannot fit the NPCs next to the always-sent local player, so they
        // are deferred even though a healthy budget would carry them.
        Assert.True(latest.DeferredCount >= 1);
    }

    [Fact]
    public void ASkippedTickReportsTheReducedBudgetAndCoalesces()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetSlowClient(harness.Session, true);

        var statuses = new List<SnapshotBuildStatus>();
        var hints = new List<SnapshotFlowHint>();
        for (var tick = 0; tick < 6; tick++)
        {
            var result = harness.Tick();
            statuses.Add(result.Status);
            hints.Add(result.Flow);
        }

        SnapshotBuildStatus[] skipped = [.. statuses.Where(status => status == SnapshotBuildStatus.Skipped)];
        Assert.NotEmpty(skipped);
        Assert.All(hints, hint => Assert.True(hint.ReducedBudget));
        Assert.All(hints, hint => Assert.True(hint.SuggestedSlowClient));
    }

    [Fact]
    public void AKeyframeIsNeverSkippedOnASlowClientTick()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        // Land on a tick the slow-client interval would skip.
        while (harness.NextTick % harness.Builder.FlowPolicy.SlowClientIntervalTicks == 0)
        {
            harness.Advance();
        }

        harness.Interest.SetSlowClient(harness.Session, true);
        var result = harness.Tick();

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.SpawnCount >= 1);
    }

    [Fact]
    public void APartyMemberOutranksACloserNonPartyEntity()
    {
        var harness = new ReplicationHarness(radiusChunks: 2, budget: new SnapshotBandwidthPolicy(540, 540));
        var partyMember = ReplicationTestKit.NewPlayer(harness.Zone, 40, 40, "Ally");
        var closerStringer = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        harness.Interest.SetParty(harness.Session, [harness.Zone.World.Entities.Key(partyMember)]);
        harness.Query();

        var result = harness.Tick();

        Assert.True(result.DeferredCount >= 1);
        EntityKey[] keys = [.. ReplicationHarness.Decode(result).Spawns.Select(spawn => spawn.Key)];
        Assert.Contains(harness.Zone.World.Entities.Key(partyMember), keys);
        Assert.DoesNotContain(harness.Zone.World.Entities.Key(closerStringer), keys);
    }

    [Fact]
    public void ALocalPlayerUpdateIsNeverDeferred()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(24 * 1024, 24 * 1024)
        );
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));
        var second = harness.Tick(zone =>
        {
            ReplicationTestKit.SetVitals(zone, harness.LocalPlayer, 11);
            ReplicationTestKit.SetVitals(zone, npc, 1);
        });

        Assert.Equal(1, second.UpdateCount);
        Assert.Equal(1, second.DeferredCount);
        var update = ReplicationHarness.Decode(second).Updates.Single();
        Assert.Equal(harness.AliasOf(harness.LocalPlayer), update.Id);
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
        var result = harness.Builder.Build(harness.Observer);

        Assert.Equal(SnapshotBuildStatus.Keyframe, result.Status);
        Assert.True(result.SpawnCount >= 1);
    }
}
