using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Net.Abstractions;
using CryBits.Protocol.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Contracts.Components;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the area-of-interest contract of the builder: only visible chunks, party visibility, and no
/// alias leak between observers.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class SnapshotAoiTests
{
    [Fact]
    public void NoEntityOutsideTheVisibleChunksIsEncoded()
    {
        var harness = new ReplicationHarness(radiusChunks: 2);
        EntityHandle near = ReplicationTestKit.NewNpc(harness.Zone, 40, 10);
        EntityHandle far = ReplicationTestKit.NewNpc(harness.Zone, 300, 300);

        SnapshotBuildResult result = harness.Tick();

        SnapshotReadResult decoded = ReplicationHarness.Decode(result);
        EntityKey[] keys = [.. decoded.Spawns.Select(spawn => spawn.Key)];

        Assert.Contains(harness.Zone.World.Entities.Key(near), keys);
        Assert.DoesNotContain(harness.Zone.World.Entities.Key(far), keys);
        Assert.True(harness.Observer.IsVisible(near));
        Assert.False(harness.Observer.IsVisible(far));

        foreach (EntitySpawnSnapshot spawn in decoded.Spawns)
        {
            Assert.True(harness.Observer.IsVisible(HandleOf(harness.Zone, spawn.Key)));
        }
    }

    [Fact]
    public void APartyMemberBeyondTheBaseSquareIsIncluded()
    {
        var harness = new ReplicationHarness(radiusChunks: 1);
        EntityHandle member = ReplicationTestKit.NewPlayer(harness.Zone, 70, 10, "Ally");
        EntityHandle stranger = ReplicationTestKit.NewNpc(harness.Zone, 70, 40);
        harness.Sync();

        harness.Interest.SetParty(harness.Session, [harness.Zone.World.Entities.Key(member)]);
        harness.Query();

        SnapshotBuildResult result = harness.Tick();
        EntityKey[] keys = [.. ReplicationHarness.Decode(result).Spawns.Select(spawn => spawn.Key)];

        Assert.Contains(harness.Zone.World.Entities.Key(member), keys);
        Assert.DoesNotContain(harness.Zone.World.Entities.Key(stranger), keys);
        Assert.True(harness.Observer.IsPartyMember(member));
    }

    [Fact]
    public void AnAliasNeverLeaksBetweenObservers()
    {
        var harness = new ReplicationHarness(radiusChunks: 1);
        EntityHandle nearbyNpc = ReplicationTestKit.NewNpc(harness.Zone, 20, 10);

        SessionId otherSession = ReplicationTestKit.NewSession(9);
        var otherState = new ObserverState();
        otherState.EnterZone(harness.Zone.Id);
        EntityHandle otherPlayer = ReplicationTestKit.NewPlayer(harness.Zone, 300, 300, "Far");
        EntityHandle otherNpc = ReplicationTestKit.NewNpc(harness.Zone, 310, 300);

        ObserverInterest other = harness.Interest.RegisterObserver(
            otherSession,
            harness.Zone.Id,
            otherPlayer,
            harness.Zone.World.Read<Position>(otherPlayer));

        SnapshotBuildResult mine = harness.Tick();
        _ = harness.Interest.SyncFrom(
            otherSession,
            otherState,
            harness.Zone.World.Read<Position>(otherPlayer));
        var otherVisible = new List<EntityHandle>();
        _ = harness.Interest.Query(otherSession, otherVisible);
        SnapshotBuildResult theirs = harness.Builder.Build(other);

        EntityKey[] myKeys = [.. ReplicationHarness.Decode(mine).Spawns.Select(spawn => spawn.Key)];
        EntityKey[] theirKeys = [.. ReplicationHarness.Decode(theirs).Spawns.Select(spawn => spawn.Key)];

        Assert.Contains(harness.Zone.World.Entities.Key(nearbyNpc), myKeys);
        Assert.DoesNotContain(harness.Zone.World.Entities.Key(otherNpc), myKeys);
        Assert.Contains(harness.Zone.World.Entities.Key(otherNpc), theirKeys);
        Assert.DoesNotContain(harness.Zone.World.Entities.Key(nearbyNpc), theirKeys);

        // Both observers alias their own local player as the same numeric value; the identity behind the
        // alias is resolved per session, so the value can never cross the boundary.
        Assert.Equal(0u, mine.SpawnCount > 0 ? ReplicationHarness.Decode(mine).Spawns[0].Id.Value : 0u);
        Assert.Equal(0u, theirs.SpawnCount > 0 ? ReplicationHarness.Decode(theirs).Spawns[0].Id.Value : 0u);

        WireEntityId myNpcAlias = harness.Observer.Aliases.TryGetAlias(nearbyNpc, out WireEntityId value)
            ? value
            : WireEntityId.None;
        Assert.True(myNpcAlias != WireEntityId.None);
        Assert.False(other.Aliases.TryResolve(myNpcAlias, out EntityHandle leaked) && leaked == nearbyNpc);
    }

    private static EntityHandle HandleOf(CryBits.Simulation.Zones.ZoneState zone, EntityKey key)
    {
        foreach (EntityHandle handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle) == key)
            {
                return handle;
            }
        }

        throw new Xunit.Sdk.XunitException($"Entity {key} is not alive.");
    }

    [Fact]
    public void LeavingTheVisibleChunksProducesExactlyOneDespawn()
    {
        var harness = new ReplicationHarness(radiusChunks: 1);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 20, 10);
        SnapshotBuildResult first = harness.Tick();
        harness.Ack(first.SnapshotSequence);

        SnapshotBuildResult second = harness.Tick(zone => ReplicationTestKit.Move(zone, npc, 300, 300));

        Assert.Equal(1, second.DespawnCount);
        Assert.Equal(0, second.SpawnCount);

        // The alias is retired, so a later snapshot cannot resurrect it as a spawn.
        harness.Ack(second.SnapshotSequence);
        SnapshotBuildResult third = harness.Tick();
        Assert.Equal(0, third.SpawnCount);
        Assert.Equal(0, third.DespawnCount);
        Assert.DoesNotContain(
            npc,
            harness.Observer.AssignedAliases.Select(alias => harness.Observer.Aliases.Resolve(alias)));
    }
}
