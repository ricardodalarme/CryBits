using CryBits.Gameplay.Shared.Combat;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the ADR-075 packet budget: the default policy, priority order, and starvation prevention.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class SnapshotPacketBudgetTests
{
    private static readonly SnapshotBandwidthPolicy PacketBudget = new(
        InterestPolicy.DefaultMaxSnapshotBytes,
        InterestPolicy.DefaultSlowClientBytes);

    [Fact]
    public void The_default_policy_targets_one_packet()
    {
        Assert.Equal(1100, InterestPolicy.DefaultMaxSnapshotBytes);
        Assert.True(InterestPolicy.DefaultSlowClientBytes < InterestPolicy.DefaultMaxSnapshotBytes);
        Assert.Equal(1100, InterestPolicy.Default.Budget.MaxSnapshotBytes);
        Assert.Equal(InterestPolicy.DefaultSlowClientBytes, InterestPolicy.Default.Budget.SlowClientBytes);
    }

    [Fact]
    public void Every_unreliable_delta_fits_the_packet_budget()
    {
        int mapChunks = 2;
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            content: ReplicationTestKit.NewContent(mapChunks),
            budget: PacketBudget);
        var npcs = new List<EntityHandle>(200);
        for (var index = 0; index < 200; index++)
        {
            npcs.Add(ReplicationTestKit.NewNpc(harness.Zone, 2 + (index % 20), 2 + (index / 20)));
        }

        SnapshotBuildResult keyframe = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Keyframe, keyframe.Status);
        Assert.Contains(
            ReplicationHarness.Decode(keyframe).Spawns,
            spawn => spawn.Id == harness.Observer.LocalPlayer);
        harness.Ack(keyframe.SnapshotSequence);

        for (var round = 0; round < 12; round++)
        {
            int roundValue = round;
            SnapshotBuildResult delta = harness.Tick(zone =>
            {
                foreach (EntityHandle npc in npcs)
                {
                    ReplicationTestKit.SetVitals(zone, npc, 1 + ((roundValue + (int)npc.Index) % 9));
                }
            });

            Assert.Equal(SnapshotBuildStatus.Delta, delta.Status);
            Assert.True(delta.DeferredCount > 0, "200 entities cannot fit one packet, so most must defer.");
            Assert.True(
                delta.Payload.Length <= InterestPolicy.DefaultMaxSnapshotBytes,
                $"The delta carries {delta.Payload.Length} bytes; ADR-075 allows about {InterestPolicy.DefaultMaxSnapshotBytes}.");
            Assert.True(ReplicationHarness.Decode(delta).Success);
            harness.Ack(delta.SnapshotSequence);
        }
    }

    [Fact]
    public void Priority_is_self_target_party_near_far()
    {
        ContentSnapshot content = ReplicationTestKit.NewContent(mapChunks: 4);
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            content: content,
            budget: new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024));
        EntityHandle target = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        EntityHandle near = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle far = ReplicationTestKit.NewNpc(harness.Zone, 70, 10);
        EntityHandle party = ReplicationTestKit.NewPlayer(harness.Zone, 40, 40, "Ally");
        _ = harness.Zone.World.Add(harness.LocalPlayer, new AttackState(target, 0, 1));
        harness.Sync();
        harness.Interest.SetParty(harness.Session, [harness.Zone.World.Entities.Key(party)]);
        harness.Query();

        SnapshotBuildResult first = harness.Tick();
        Assert.Equal(SnapshotBuildStatus.Keyframe, first.Status);
        Assert.Equal(5, first.SpawnCount);
        harness.Ack(first.SnapshotSequence);

        // One VitalPools update costs 14 + (4 + 16) = 34 bytes; the 61-byte snapshot prefix is accounted
        // separately, so 95 bytes leaves room for exactly one update record.
        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(95, 95)));
        SnapshotBuildResult targetOnly = harness.Tick(zone =>
        {
            ReplicationTestKit.SetVitals(zone, target, 21);
            ReplicationTestKit.SetVitals(zone, party, 22);
            ReplicationTestKit.SetVitals(zone, near, 23);
            ReplicationTestKit.SetVitals(zone, far, 24);
        });

        EntityUpdateSnapshot targetUpdate = Assert.Single(ReplicationHarness.Decode(targetOnly).Updates);
        Assert.Equal(harness.AliasOf(target), targetUpdate.Id);
        Assert.Equal(3, targetOnly.DeferredCount);
        harness.Ack(targetOnly.SnapshotSequence);

        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(113, 113)));
        SnapshotBuildResult partyAndNear = harness.Tick(zone =>
        {
            ReplicationTestKit.SetVitals(zone, party, 32);
            ReplicationTestKit.SetVitals(zone, near, 33);
            ReplicationTestKit.SetVitals(zone, far, 34);
        });

        WireEntityId[] sentAliases =
            [.. ReplicationHarness.Decode(partyAndNear).Updates.Select(update => update.Id).Order()];
        WireEntityId[] expectedAliases =
            new[] { harness.AliasOf(party), harness.AliasOf(near) }.Order().ToArray();
        Assert.Equal(expectedAliases, sentAliases);
        Assert.Equal(1, partyAndNear.DeferredCount);
        harness.Ack(partyAndNear.SnapshotSequence);

    }

    [Fact]
    public void Near_outranks_far_when_neither_entity_waited()
    {
        ContentSnapshot content = ReplicationTestKit.NewContent(mapChunks: 4);
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            content: content,
            budget: new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024));
        EntityHandle near = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle far = ReplicationTestKit.NewNpc(harness.Zone, 70, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(95, 95)));
        SnapshotBuildResult delta = harness.Tick(zone =>
        {
            ReplicationTestKit.SetVitals(zone, near, 43);
            ReplicationTestKit.SetVitals(zone, far, 44);
        });

        EntityUpdateSnapshot update = Assert.Single(ReplicationHarness.Decode(delta).Updates);
        Assert.Equal(harness.AliasOf(near), update.Id);
        Assert.Equal(1, delta.DeferredCount);
    }

    [Fact]
    public void Waiting_raises_a_deferred_entity_above_a_fresh_nearby_one()
    {
        ContentSnapshot content = ReplicationTestKit.NewContent(mapChunks: 4);
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            content: content,
            budget: new SnapshotBandwidthPolicy(24 * 1024, 8 * 1024));
        EntityHandle near = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        EntityHandle farOne = ReplicationTestKit.NewNpc(harness.Zone, 70, 10);
        EntityHandle farTwo = ReplicationTestKit.NewNpc(harness.Zone, 71, 10);

        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);
        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(95, 95)));

        // Only one VitalPools update fits. The near entity wins the first packet; both far entities wait.
        SnapshotBuildResult one = harness.Tick(zone =>
        {
            ReplicationTestKit.SetVitals(zone, near, 2);
            ReplicationTestKit.SetVitals(zone, farOne, 3);
            ReplicationTestKit.SetVitals(zone, farTwo, 4);
        });

        EntityUpdateSnapshot oneUpdate = Assert.Single(ReplicationHarness.Decode(one).Updates);
        Assert.Equal(harness.AliasOf(near), oneUpdate.Id);
        Assert.Equal(2, one.DeferredCount);
        harness.Ack(one.SnapshotSequence);

        // The deferred updates are still pending; one of the two far entities gets its second deferral.
        SnapshotBuildResult two = harness.Tick();
        EntityUpdateSnapshot twoUpdate = Assert.Single(ReplicationHarness.Decode(two).Updates);
        WireEntityId firstFar = twoUpdate.Id;
        Assert.Contains(firstFar, new[] { harness.AliasOf(farOne), harness.AliasOf(farTwo) });
        Assert.Equal(1, two.DeferredCount);
        harness.Ack(two.SnapshotSequence);

        // The far entity that waited twice now outranks a fresh nearby change.
        SnapshotBuildResult three = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, near, 5));
        EntityUpdateSnapshot threeUpdate = Assert.Single(ReplicationHarness.Decode(three).Updates);
        Assert.NotEqual(harness.AliasOf(near), threeUpdate.Id);
        Assert.NotEqual(firstFar, threeUpdate.Id);
        Assert.Equal(1, three.DeferredCount);
    }
}
