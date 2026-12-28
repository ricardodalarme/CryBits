using System.Buffers;
using System.Text;
using CryBits.Client.Replication;
using CryBits.Contracts.Movement;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// End-to-end delta convergence: a real server builder feeds a real client replica through loss, delay,
/// reordering, duplication, bandwidth deferral, interest churn, respawn, and zone transfer.
/// </summary>
/// <remarks>
/// The replica is compared against the server's authoritative components, not against a mirror of the
/// snapshot bytes, so a missed update or a stale deferral shows up as wrong state rather than a diff.
/// </remarks>
[Collection(ReplicationCollection.Name)]
public sealed class DeltaConvergenceTests
{
    [Fact]
    public void LossAndABandwidthBudget_EndWithTheReplicaEqualToTheServer()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        var client = new ReplicaClient(harness.Zone.Id);
        var first = harness.Tick();
        Assert.True(client.Apply(first).Applied);
        harness.Ack(first.SnapshotSequence);

        // One change is carried by an update that is lost; the next snapshot is built under a starved
        // budget and defers the same change. Acknowledging the later snapshot must not apply the lost
        // snapshot's deferral decision and mark the change delivered.
        var lost = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 7));
        Assert.Equal(1, lost.UpdateCount);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(1, 1)));

        var deferred = harness.Tick();
        Assert.Equal(0, deferred.UpdateCount);
        Assert.Equal(1, deferred.DeferredCount);
        Assert.True(client.Apply(deferred).Applied);
        harness.Ack(deferred.SnapshotSequence);

        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));
        var recovered = harness.Tick();
        Assert.True(client.Apply(recovered).Applied);
        harness.Ack(recovered.SnapshotSequence);

        Assert.Equal(0, client.KeyframeRequests);
        AssertReplicaMatchesServer(harness, client);
    }

    [Fact]
    public void SeededLossDelayReorderAndDuplicates_ConvergeDeterministically()
    {
        var first = RunLossyScenario(seed: 0x5EED_2026UL, ticks: 140);
        var second = RunLossyScenario(seed: 0x5EED_2026UL, ticks: 140);

        Assert.Equal(first.Trace, second.Trace);
        Assert.True(first.LostSnapshots > 0, "the scenario must drop snapshots");
        Assert.True(first.DeferredSnapshots > 0, "the scenario must defer records under the budget");
        Assert.True(first.SupersededApplications > 0, "the scenario must deliver old or duplicate snapshots");
        Assert.Equal(0, first.KeyframeRequests);
        Assert.True(first.Converged, first.Detail);
    }

    [Fact]
    public void InterestChurnWithinARoundTrip_DoesNotForceAKeyframe()
    {
        var harness = new ReplicationHarness(radiusChunks: 0);

        var client = new ReplicaClient(harness.Zone.Id);
        var first = harness.Tick();
        Assert.True(client.Apply(first).Applied);
        harness.Ack(first.SnapshotSequence);

        // The spawn arrives and the client applies it, but its acknowledgement is still in flight.
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var spawned = harness.Tick();
        Assert.Equal(1, spawned.SpawnCount);
        Assert.True(client.Apply(spawned).Applied);
        var oldAlias = harness.AliasOf(npc);
        var key = harness.Zone.World.Entities.Key(npc);
        Assert.True(client.World.TryGet(oldAlias, out _));

        // The observer moves to the next chunk, so the NPC leaves interest and its alias is retired.
        // That snapshot is lost.
        harness.Tick(zone => ReplicationTestKit.Move(zone, harness.LocalPlayer, 40, 10));
        Assert.Equal(WireEntityId.None, harness.AliasOf(npc));

        // The observer returns; the same entity re-enters under a fresh alias while the old spawn is
        // still unacknowledged on the server.
        var reentered = harness.Tick(zone => ReplicationTestKit.Move(zone, harness.LocalPlayer, 10, 10));
        var newAlias = harness.AliasOf(npc);
        Assert.NotEqual(oldAlias, newAlias);

        var applied = client.Apply(reentered);
        Assert.True(applied.Applied, "the respawn snapshot must not require a keyframe");
        Assert.Null(applied.KeyframeRequest);
        Assert.Equal(0, client.KeyframeRequests);
        Assert.False(client.World.IsKnownAlias(oldAlias));
        Assert.True(client.World.IsKnownAlias(newAlias));
        Assert.Equal(harness.Observer.Aliases.Count, client.Synchronizer.AliasCount);
        Assert.True(client.World.TryGet(key, out var entity));
        Assert.Equal(newAlias, entity!.WireId);

        harness.Ack(reentered.SnapshotSequence);
        var next = harness.Tick();
        Assert.True(client.Apply(next).Applied);
        Assert.True(harness.Builder.TryGetLedger(harness.Session, out var ledger));
        Assert.False(ledger.Known.ContainsKey(oldAlias));
        Assert.True(ledger.Known.ContainsKey(newAlias));
        Assert.Equal(0, client.KeyframeRequests);
        AssertReplicaMatchesServer(harness, client);
    }

    [Fact]
    public void RespawnWithTheSameKeyWithinARoundTrip_DoesNotForceAKeyframe()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var client = new ReplicaClient(harness.Zone.Id);
        var first = harness.Tick();
        Assert.True(client.Apply(first).Applied);
        harness.Ack(first.SnapshotSequence);

        EntityKey key = new(Guid.Parse("51515151-5151-4515-8515-515151515151"));
        var original = ReplicationTestKit.NewNpc(harness.Zone, 12, 10, key: key);
        var spawned = harness.Tick();
        Assert.True(client.Apply(spawned).Applied);
        var oldAlias = harness.AliasOf(original);
        Assert.True(client.World.TryGet(oldAlias, out _));

        // The entity is replaced by a new handle carrying the same durable key while the spawn's
        // acknowledgement is still in flight.
        var respawn = harness.Tick(zone =>
        {
            ReplicationTestKit.Despawn(zone, original);
            _ = ReplicationTestKit.NewNpc(zone, 13, 10, key: key);
        });
        var replacement = FindHandle(harness.Zone, key);
        var newAlias = harness.AliasOf(replacement);
        Assert.True(replacement != EntityHandle.None);
        Assert.NotEqual(oldAlias, newAlias);
        var applied = client.Apply(respawn);
        Assert.True(applied.Applied);
        Assert.Null(applied.KeyframeRequest);
        Assert.Equal(0, client.KeyframeRequests);
        Assert.False(client.World.IsKnownAlias(oldAlias));
        Assert.True(client.World.TryGet(key, out var entity));
        Assert.Equal(newAlias, entity!.WireId);
        Assert.Equal(new TilePosition(13, 10), entity.Position.Tile);
        Assert.Equal(harness.Observer.Aliases.Count, client.Synchronizer.AliasCount);

        harness.Ack(respawn.SnapshotSequence);
        var next = harness.Tick();
        Assert.True(client.Apply(next).Applied);
        AssertReplicaMatchesServer(harness, client);
    }

    [Fact]
    public void ReorderedDuplicateAndOldSnapshots_AreSafelyIgnored()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);

        var client = new ReplicaClient(harness.Zone.Id);
        var keyframe = harness.Tick();
        Assert.True(client.Apply(keyframe).Applied);
        harness.Ack(keyframe.SnapshotSequence);

        var older = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 3));
        var newer = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 6));
        harness.Ack(keyframe.SnapshotSequence);

        Assert.True(client.Apply(newer).Applied);
        var old = client.Apply(older);
        Assert.True(old.Superseded);
        var duplicate = client.Apply(newer);
        Assert.True(duplicate.Superseded);
        Assert.Null(old.KeyframeRequest);
        Assert.Null(duplicate.KeyframeRequest);
        Assert.Equal(0, client.KeyframeRequests);
        Assert.Equal(
            6,
            client.World.TryGet(harness.Zone.World.Entities.Key(npc), out var entity) ? entity!.Vitals.Hp : -1
        );

        harness.Ack(newer.SnapshotSequence);
        var next = harness.Tick(zone => ReplicationTestKit.SetVitals(zone, npc, 8));
        Assert.True(client.Apply(next).Applied);
        harness.Ack(next.SnapshotSequence);
        Assert.Equal(0, client.KeyframeRequests);
        AssertReplicaMatchesServer(harness, client);
    }

    [Fact]
    public void ZoneTransferKeyframe_MovesTheReplicaToTheNewZoneAndMap()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var oldNpc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        var client = new ReplicaClient(harness.Zone.Id);
        var initial = harness.Tick();
        Assert.True(client.Apply(initial).Applied);
        harness.Ack(initial.SnapshotSequence);
        var oldKey = harness.Zone.World.Entities.Key(oldNpc);

        var nextZoneId = new ZoneId(Guid.Parse("22222222-2222-4222-8222-222222222222"));
        var nextZone = ReplicationTestKit.NewZone(zoneId: nextZoneId, content: harness.Content);
        _ = harness.Interest.RegisterZone(nextZone);
        var nextLocal = ReplicationTestKit.NewPlayer(nextZone, 10, 10, "Observer");
        var nextNpc = ReplicationTestKit.NewNpc(nextZone, 12, 10);
        var nextPosition = nextZone.World.Read<Position>(nextLocal);

        harness.State.EnterZone(nextZoneId);
        harness.Interest.SetZone(harness.Session, nextZoneId, nextPosition);
        harness.Interest.SetLocalPlayer(harness.Session, nextLocal);
        _ = harness.Interest.Query(harness.Session, harness.Visible);
        var nextBuilder = new SnapshotBuilder(
            nextZone,
            ReplicationTestKit.Projection(),
            flowPolicy: harness.Builder.FlowPolicy
        );
        var warp = nextBuilder.Build(harness.Observer);
        Assert.Equal(SnapshotBuildStatus.Keyframe, warp.Status);

        var applied = client.Apply(warp);
        Assert.True(applied.Applied);
        Assert.Equal(nextZoneId, client.Synchronizer.Zone);
        Assert.False(client.World.TryGet(oldKey, out _));
        Assert.True(client.World.TryGet(nextZone.World.Entities.Key(nextNpc), out _));
        Assert.Equal(nextZoneId, client.ReportedZone);
        Assert.Equal(ReplicationHarness.Decode(warp).Header.Map, client.World.CurrentMap);
        Assert.Equal(0, client.KeyframeRequests);
    }

    [Fact]
    public void ManyLostSnapshotsWithThePacketBudget_Converge()
    {
        var harness = new ReplicationHarness(
            radiusChunks: 2,
            budget: new SnapshotBandwidthPolicy(
                InterestPolicy.DefaultMaxSnapshotBytes,
                InterestPolicy.DefaultSlowClientBytes
            )
        );
        const int NpcCount = 40;
        var npcs = new EntityHandle[NpcCount];
        for (var index = 0; index < NpcCount; index++)
        {
            npcs[index] = ReplicationTestKit.NewNpc(harness.Zone, 2 + (index % 10), 2 + (index / 10));
        }

        var client = new ReplicaClient(harness.Zone.Id);
        var first = harness.Tick();
        Assert.True(client.Apply(first).Applied);
        harness.Ack(first.SnapshotSequence);

        const int LossPercent = 50;
        var random = DeterministicRandom.Create(0xE05_0800UL);
        var deliveries = new List<(long Due, byte[] Payload)>();
        var acks = new List<(long Due, uint Sequence)>();
        var lost = 0;
        var deferred = 0;

        for (var tick = 1; tick <= 400; tick++)
        {
            for (var index = deliveries.Count - 1; index >= 0; index--)
            {
                if (deliveries[index].Due > tick)
                {
                    continue;
                }

                var deliveredPayload = deliveries[index].Payload;
                deliveries.RemoveAt(index);
                var applied = client.ApplyPayload(deliveredPayload);
                if (applied.Applied)
                {
                    acks.Add((tick + 1, applied.SnapshotSequence));
                }
            }

            ProcessAckList(acks, tick, harness);

            var mutationTick = tick;
            var built = harness.Tick(zone =>
            {
                for (var index = 0; index < npcs.Length; index++)
                {
                    ReplicationTestKit.SetVitals(zone, npcs[index], 1 + ((mutationTick + index) % 9));
                }
            });

            if (built.DeferredCount > 0)
            {
                deferred++;
            }

            if (!built.HasPayload)
            {
                continue;
            }

            if (random.NextInt32(100) < LossPercent)
            {
                lost++;
                continue;
            }

            var payload = built.Payload.ToArray();
            long due = tick + 1 + random.NextInt32(3);
            deliveries.Add((due, payload));
            if (random.NextInt32(100) < 25)
            {
                deliveries.Add((due + 1 + random.NextInt32(3), payload));
            }
        }

        // Deliver whatever is still in flight, then drain cleanly with the same packet budget.
        deliveries.Sort((left, right) => left.Due.CompareTo(right.Due));
        foreach ((var _, var payload) in deliveries)
        {
            var applied = client.ApplyPayload(payload);
            if (applied.Applied)
            {
                acks.Add((long.MaxValue / 4, applied.SnapshotSequence));
            }
        }

        ProcessAckList(acks, long.MaxValue / 4, harness);

        for (var tick = 401; tick <= 600; tick++)
        {
            var built = harness.Tick();
            if (!built.HasPayload)
            {
                continue;
            }

            var applied = client.ApplyPayload(built.Payload);
            if (applied.Applied)
            {
                harness.Ack(applied.SnapshotSequence);
            }
        }

        Assert.True(lost > 0, "The scenario must lose snapshots.");
        Assert.True(deferred > 0, "The scenario must defer records under the packet budget.");
        Assert.Equal(0, client.KeyframeRequests);
        AssertReplicaMatchesServer(harness, client);
    }

    private static void ProcessAckList(List<(long Due, uint Sequence)> acks, long tick, ReplicationHarness harness)
    {
        for (var index = acks.Count - 1; index >= 0; index--)
        {
            if (acks[index].Due <= tick)
            {
                harness.State.AcknowledgeSnapshot(acks[index].Sequence);
                acks.RemoveAt(index);
            }
        }

        harness.Sync();
    }

    private static EntityHandle FindHandle(ZoneState zone, EntityKey key)
    {
        foreach (var handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle) == key)
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    [Theory]
    [InlineData(0x1UL)]
    [InlineData(0x2UL)]
    [InlineData(0x3UL)]
    public void ChangesWrittenOnce_ReachAClientThatLosesSnapshotsAndSurviveAbortedTicks(ulong seed)
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npcs = new EntityHandle[8];
        for (var index = 0; index < npcs.Length; index++)
        {
            npcs[index] = ReplicationTestKit.NewNpc(harness.Zone, 8 + index, 11);
        }

        // Written only by aborted ticks, so nothing later repairs what the client was not told.
        var quiet = ReplicationTestKit.NewNpc(harness.Zone, 16, 11);

        var client = new ReplicaClient(harness.Zone.Id);
        var deliveries = new List<(long Due, byte[] Payload)>();
        var acks = new List<(long Due, uint Sequence)>();
        var random = DeterministicRandom.Create(seed);
        var first = harness.Tick();
        Assert.True(client.Apply(first).Applied);
        harness.Ack(first.SnapshotSequence);
        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(300, 300))
        );

        // Nothing is written twice on purpose: a change that is lost and never resent stays missing.
        for (var tick = 1; tick <= 200; tick++)
        {
            Deliver(deliveries, acks, tick, client, new StringBuilder());
            ProcessAcks(acks, tick, harness);

            var npc = npcs[random.NextInt32(npcs.Length)];
            var hp = 1 + random.NextInt32(9);
            var move = random.NextInt32(2) == 0;
            var x = 8 + random.NextInt32(8);

            void Write(ZoneState zone)
            {
                if (move)
                {
                    ReplicationTestKit.Move(zone, npc, x, 12);
                }
                else
                {
                    ReplicationTestKit.SetVitals(zone, npc, hp);
                }
            }

            if (tick % 17 == 0)
            {
                harness.Zone.BeginTick(harness.Zone.Tick.Next, harness.Content);
                ReplicationTestKit.SetVitals(harness.Zone, quiet, 1 + (tick % 9));
                harness.Zone.AbortTick();
                continue;
            }

            var built = harness.Tick(Write);
            if (built.HasPayload && random.NextInt32(100) >= 40)
            {
                deliveries.Add((tick + 1 + random.NextInt32(3), built.Payload.ToArray()));
            }
        }

        // The budget stays as it is: a new interest policy would resend everything and hide a lost change.
        for (var tick = 201; tick <= 260; tick++)
        {
            Deliver(deliveries, acks, tick, client, new StringBuilder());
            ProcessAcks(acks, tick, harness);

            var built = harness.Tick();
            if (built.HasPayload)
            {
                deliveries.Add((tick + 1, built.Payload.ToArray()));
            }
        }

        AssertReplicaMatchesServer(harness, client);
    }

    private static ScenarioOutcome RunLossyScenario(ulong seed, int ticks)
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        var npcs = new EntityHandle[8];
        for (var index = 0; index < npcs.Length; index++)
        {
            npcs[index] = ReplicationTestKit.NewNpc(harness.Zone, 8 + index, 11 + (index % 2));
        }

        var client = new ReplicaClient(harness.Zone.Id);
        var keyframe = harness.Tick();
        Assert.True(client.Apply(keyframe).Applied);
        harness.Ack(keyframe.SnapshotSequence);
        harness.Interest.SetPolicy(
            harness.Session,
            new InterestPolicy(2, budget: new SnapshotBandwidthPolicy(150, 90))
        );

        var random = DeterministicRandom.Create(seed);
        var deliveries = new List<(long Due, byte[] Payload)>();
        var acks = new List<(long Due, uint Sequence)>();
        var trace = new StringBuilder();
        var lostSnapshots = 0;
        var deferredSnapshots = 0;

        for (var tick = 1; tick <= ticks; tick++)
        {
            Deliver(deliveries, acks, tick, client, trace);
            ProcessAcks(acks, tick, harness);

            var mutationTick = tick;
            var built = harness.Tick(zone =>
            {
                for (var index = 0; index < npcs.Length; index++)
                {
                    var x = 8 + index + ((mutationTick & 1) == 0 ? 0 : 1);
                    ReplicationTestKit.Move(zone, npcs[index], x, 11 + (index % 2));
                    ReplicationTestKit.SetVitals(zone, npcs[index], 1 + ((mutationTick + index) % 9));
                }
            });

            if (built.DeferredCount > 0)
            {
                deferredSnapshots++;
            }

            if (!built.HasPayload)
            {
                continue;
            }

            if (random.NextInt32(100) < 30)
            {
                lostSnapshots++;
                continue;
            }

            var payload = built.Payload.ToArray();
            long due = tick + 1 + random.NextInt32(3);
            deliveries.Add((due, payload));
            if (random.NextInt32(100) < 15)
            {
                deliveries.Add((due + 1 + random.NextInt32(2), payload));
            }
        }

        // Drain anything still in flight, then run clean ticks without loss or deferral so every
        // outstanding update is delivered.
        List<(long Due, byte[] Payload)> ordered = [.. deliveries.OrderBy(item => item.Due)];
        foreach ((var due, var payload) in ordered)
        {
            _ = due;
            var result = client.ApplyPayload(payload);
            if (result.Applied)
            {
                acks.Add((long.MaxValue / 2, result.SnapshotSequence));
            }
        }

        ProcessAcks(acks, long.MaxValue / 2, harness);
        harness.Interest.SetPolicy(harness.Session, new InterestPolicy(2));

        for (var tick = ticks + 1; tick <= ticks + 60; tick++)
        {
            var built = harness.Tick();
            if (built.HasPayload)
            {
                var result = client.ApplyPayload(built.Payload);
                if (result.Applied)
                {
                    harness.Ack(result.SnapshotSequence);
                }
            }
        }

        var converged = ReplicaEqualsServer(harness, client, out var detail);
        return new ScenarioOutcome(
            trace.ToString(),
            client.KeyframeRequests,
            lostSnapshots,
            deferredSnapshots,
            client.SupersededApplications,
            converged,
            detail
        );
    }

    private static void Deliver(
        List<(long Due, byte[] Payload)> deliveries,
        List<(long Due, uint Sequence)> acks,
        long tick,
        ReplicaClient client,
        StringBuilder trace
    )
    {
        var due = new List<byte[]>();
        for (var index = deliveries.Count - 1; index >= 0; index--)
        {
            if (deliveries[index].Due <= tick)
            {
                due.Add(deliveries[index].Payload);
                deliveries.RemoveAt(index);
            }
        }

        // Keep same-tick deliveries in a deterministic (sequence of build) order.
        due.Reverse();
        foreach (var payload in due)
        {
            var result = client.ApplyPayload(payload);
            _ = trace.Append(result.SnapshotSequence).Append(':').Append(result.Status).Append(';');
            if (result.Applied)
            {
                acks.Add((tick + 1, result.SnapshotSequence));
            }
        }
    }

    private static void ProcessAcks(List<(long Due, uint Sequence)> acks, long tick, ReplicationHarness harness)
    {
        for (var index = acks.Count - 1; index >= 0; index--)
        {
            if (acks[index].Due <= tick)
            {
                harness.State.AcknowledgeSnapshot(acks[index].Sequence);
                acks.RemoveAt(index);
            }
        }

        harness.Sync();
    }

    private static bool ReplicaEqualsServer(ReplicationHarness harness, ReplicaClient client, out string detail)
    {
        try
        {
            AssertReplicaMatchesServer(harness, client);
            detail = string.Empty;
            return true;
        }
        catch (Xunit.Sdk.XunitException exception)
        {
            detail = exception.Message;
            return false;
        }
    }

    private static void AssertReplicaMatchesServer(ReplicationHarness harness, ReplicaClient client)
    {
        var serverVisible = 0;
        foreach (var alias in harness.Observer.AssignedAliases)
        {
            if (!harness.Observer.Aliases.TryResolve(alias, out var handle, out var key))
            {
                continue;
            }

            if (!harness.Zone.World.Entities.IsAlive(handle))
            {
                continue;
            }

            serverVisible++;
            Assert.True(
                client.World.TryGet(key, out var entity),
                $"The replica is missing entity {key} (server alias {alias})."
            );
            Assert.Equal(alias, entity.WireId);

            var position = harness.Zone.World.Read<Position>(handle);
            Assert.Equal(position.Tile, entity.Position.Tile);

            if (harness.Zone.World.Has<VitalPools>(handle))
            {
                var vitals = harness.Zone.World.Read<VitalPools>(handle);
                Assert.Equal(new VitalPools(vitals.Hp, vitals.Mp, vitals.MaxHp, vitals.MaxMp), entity.Vitals);
            }
        }

        Assert.Equal(serverVisible, client.World.Count);
    }

    private sealed record ScenarioOutcome(
        string Trace,
        int KeyframeRequests,
        int LostSnapshots,
        int DeferredSnapshots,
        int SupersededApplications,
        bool Converged,
        string Detail
    );

    /// <summary>Drives the real client synchronizer and replica from decoded server snapshots.</summary>
    private sealed class ReplicaClient
    {
        private readonly List<uint> _applied = [];

        public ReplicaClient(ZoneId zone)
        {
            World = new ReplicaWorld();
            Synchronizer = new ReplicaSynchronizer(World, zone);
        }

        public ReplicaWorld World { get; }

        public ReplicaSynchronizer Synchronizer { get; }

        public int KeyframeRequests { get; private set; }

        public int SupersededApplications { get; private set; }

        public IReadOnlyList<uint> Applied => _applied;

        public ZoneId ReportedZone => Synchronizer.Zone;

        public SnapshotSyncResult Apply(SnapshotBuildResult result) => ApplyPayload(result.Payload);

        public SnapshotSyncResult ApplyPayload(ReadOnlyMemory<byte> payload)
        {
            var decoded = SnapshotCodec.Read(new ReadOnlySequence<byte>(payload));
            Assert.True(decoded.Success, decoded.Error?.ToString());

            var result = Synchronizer.Apply(decoded);
            if (result.RequiresKeyframe)
            {
                KeyframeRequests++;
            }

            if (result.Applied)
            {
                _applied.Add(result.SnapshotSequence);
            }
            else if (result.Superseded)
            {
                SupersededApplications++;
            }

            return result;
        }
    }
}
