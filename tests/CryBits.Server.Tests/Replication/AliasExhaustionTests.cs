using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Simulation.Zones;
using CryBits.Testing;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Pins the operational response to a spent alias budget (ADR-057).
/// </summary>
/// <remarks>
/// Aliases are never reused, so a session has a lifetime alias budget. When it is spent, every further
/// entity is skipped and metered. The one case that cannot be tolerated silently is the observer's own
/// player: without an alias the client can neither see itself nor have any command resolved, so the flow
/// hint asks the host for a reconnect instead of starving the session.
/// </remarks>
[Collection(ReplicationCollection.Name)]
public sealed class AliasExhaustionTests
{
    [Fact]
    public void AnEntityThatCannotBeAliasedIsMetered()
    {
        var harness = new ReplicationHarness(aliasCapacity: 1);
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);

        SnapshotBuildResult result = harness.Tick();

        // The local player was created first, so it holds the only alias.
        Assert.False(harness.Observer.LocalPlayer.IsNone);
        Assert.True(harness.AliasOf(harness.LocalPlayer) != WireEntityId.None);
        Assert.Equal(1, harness.Observer.UnaliasedCount);
        Assert.DoesNotContain(npc, harness.Observer.AssignedAliases.Select(alias => harness.Observer.Aliases.Resolve(alias)));

        Assert.True(result.Flow.AliasExhausted);
        Assert.Equal(1, result.Flow.UnaliasedEntities);
        Assert.False(result.Flow.SuggestedReconnect);
        Assert.True(result.SpawnCount >= 1);
    }

    [Fact]
    public void AnUnaliasedLocalPlayerAsksForAReconnect()
    {
        ZoneState zone = ReplicationTestKit.NewZone();
        EntityHandle npc = ReplicationTestKit.NewNpc(zone, 10, 10);
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 11, 10, "Observer");

        var manager = new InterestManager(new InterestPolicy(2));
        manager.RegisterZone(zone);
        var session = ReplicationTestKit.NewSession(11);
        var state = new ObserverState();
        state.EnterZone(zone.Id);
        ObserverInterest observer = manager.RegisterObserver(
            session,
            zone.Id,
            player,
            zone.World.Read<Position>(player),
            aliasCapacity: 1);

        var visible = new List<EntityHandle>();
        _ = manager.SyncFrom(session, state, zone.World.Read<Position>(player));
        _ = manager.Query(session, visible);

        // The NPC was created first, so it consumed the only alias and the player has none.
        Assert.True(npc != player);
        Assert.True(observer.LocalPlayer.IsNone);
        Assert.Equal(1, observer.UnaliasedCount);

        var builder = new SnapshotBuilder(zone, ReplicationTestKit.Projection());
        SnapshotBuildResult result = builder.Build(observer);

        Assert.True(result.Flow.AliasExhausted);
        Assert.True(result.Flow.SuggestedReconnect);

        // Only the aliased NPC can be spawned; the observer's own player is absent from its own snapshot,
        // which is exactly why the host must reconnect the session.
        Assert.Equal(1, result.SpawnCount);
        Assert.Equal(
            zone.World.Entities.Key(npc),
            ReplicationHarness.Decode(result).Spawns[0].Key);
    }

    [Fact]
    public void AnUnaliasedLocalPlayerCannotCommand()
    {
        ZoneState zone = ReplicationTestKit.NewZone();
        _ = ReplicationTestKit.NewNpc(zone, 10, 10);
        EntityHandle player = ReplicationTestKit.NewPlayer(zone, 11, 10, "Observer");

        var manager = new InterestManager(new InterestPolicy(2));
        manager.RegisterZone(zone);
        var session = ReplicationTestKit.NewSession(12);
        var state = new ObserverState();
        state.EnterZone(zone.Id);
        _ = manager.RegisterObserver(
            session,
            zone.Id,
            player,
            zone.World.Read<Position>(player),
            aliasCapacity: 1);

        var visible = new List<EntityHandle>();
        _ = manager.SyncFrom(session, state, zone.World.Read<Position>(player));
        _ = manager.Query(session, visible);

        var decoder = new GameplayCommandMessageDecoder(
            manager,
            new ModuleCommandDecoder(CryBits.Gameplay.Server.Registration.RpgServer.CreateDefaultGame()));
        var frame = new CryBits.Server.Sessions.CommandFrame(
            session,
            zone.Id,
            player,
            1,
            MessageChannel.Commands,
            MessageIds.ModuleCommand,
            EncodeLeave(0, 1));

        // The command cannot name an actor alias the session holds, so ingress turns this into an
        // Unauthorized rejection instead of silently accepting a command from a hidden player.
        var exception = Assert.Throws<CryBits.Contracts.Common.CommandValidationException>(() =>
            decoder.Decode(frame, new CryBits.Simulation.Buffers.CommandBuffer()));

        Assert.Equal(
            CryBits.Contracts.Common.CommandRejectionReason.Unauthorized,
            exception.Reason);
    }

    private static byte[] EncodeLeave(uint actor, uint sequence)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.ModuleCommand,
            ModuleFrames.Command(actor, sequence, new CryBits.Gameplay.Shared.Party.LeaveParty()),
            buffer));
        return buffer.WrittenSpan.ToArray();
    }
}
