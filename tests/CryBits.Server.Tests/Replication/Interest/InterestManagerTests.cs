using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Sessions.Drain;

namespace CryBits.Server.Tests.Replication.Interest;

/// <summary>
/// Verifies the one-way session handoff, zone-change keyframes, per-zone policy, one-shot diffs,
/// registration rules, and the remaining alias edge cases.
/// </summary>
public sealed class InterestManagerTests
{
    private static readonly SessionId Session = InterestTestKit.NewSession();

    /// <summary>A player an event hid an NPC from is not told of it; another player still is.</summary>
    [Fact]
    public void A_hidden_npc_is_left_out_for_the_player_who_hid_it()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        zone.World.Components.Register<NpcState>(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<NpcState>()
        );
        zone.World.Components.Register<HiddenNpcs>(
            Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<HiddenNpcs>()
        );
        var manager = new InterestManager(game: ReplicationTestKit.BuiltIn);
        _ = manager.RegisterZone(zone);
        var kind = new ContentId<NpcDefinition>(Guid.Parse("55555555-5555-5555-5555-555555555555"));
        var npc = InterestTestKit.Spawn(zone, 11, 10);
        _ = zone.World.Add(npc, new NpcState(kind, EntityHandle.None, 0, 0));
        var hider = InterestTestKit.Spawn(zone, 10, 10);
        var hidden = default(HiddenNpcs);
        Assert.True(hidden.TryHide(kind));
        _ = zone.World.Add(hider, hidden);
        var other = InterestTestKit.Spawn(zone, 10, 11);
        var second = InterestTestKit.NewSession("00000000-0000-0000-0000-000000000002");
        _ = InterestTestKit.Observe(manager, zone, Session, 10, 10, hider);
        _ = InterestTestKit.Observe(manager, zone, second, 10, 11, other);

        Assert.DoesNotContain(npc, InterestTestKit.Query(manager, Session));
        Assert.Contains(npc, InterestTestKit.Query(manager, second));
    }

    /// <summary>The handoff copies the actor's zone and acknowledgement watermarks.</summary>
    [Fact]
    public void The_handoff_mirrors_zone_and_acknowledgements()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var state = new ObserverState();
        state.EnterZone(zone.Id);
        Assert.True(state.AcknowledgeSnapshot(7));
        Assert.True(state.AcknowledgeInput(3));

        Assert.False(manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10)));
        Assert.Equal(7u, observer.LastAckedSnapshot);
        Assert.Equal(3u, observer.LastAckedInput);
        Assert.True(observer.HasAckedSnapshot);
    }

    /// <summary>The actor owns the facts; the tick mirror only changes at the handoff.</summary>
    [Fact]
    public void Acknowledgements_only_reach_the_tick_at_the_handoff()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var state = new ObserverState();
        state.EnterZone(zone.Id);
        state.AcknowledgeSnapshot(9);
        state.AcknowledgeInput(4);
        _ = manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10));

        state.AcknowledgeSnapshot(11);
        Assert.Equal(9u, observer.LastAckedSnapshot);

        _ = manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10));
        Assert.Equal(11u, observer.LastAckedSnapshot);
        Assert.Equal(4u, observer.LastAckedInput);
    }

    /// <summary>A zone change clears both baselines and requires a keyframe.</summary>
    [Fact]
    public void A_zone_change_requires_a_keyframe_and_clears_the_baseline()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);

        _ = InterestTestKit.Spawn(firstZone, 5, 5);
        var secondEntity = InterestTestKit.Spawn(secondZone, 5, 5);
        var observer = InterestTestKit.Observe(manager, firstZone, Session, 10, 10, EntityHandle.None);

        var state = new ObserverState();
        state.EnterZone(firstZone.Id);
        state.AcknowledgeSnapshot(5);
        state.AcknowledgeInput(2);
        _ = manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10));
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(1, observer.Aliases.Count);

        state.EnterZone(secondZone.Id);
        Assert.Equal(0u, state.LastAckedSnapshot);
        Assert.Equal(0u, state.LastAckedInput);

        Assert.True(manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10)));

        Assert.Equal(secondZone.Id, observer.Zone);
        Assert.True(observer.RequiresKeyframe);
        Assert.Equal(0u, observer.LastAckedSnapshot);
        Assert.Equal(0u, observer.LastAckedInput);
        Assert.Equal(0, observer.Aliases.Count);
        Assert.Equal(0, observer.BaseChunkCount);

        Assert.Equal([secondEntity], InterestTestKit.Query(manager, Session));
        Assert.True(observer.LastRecompute.HasFlag(InterestRecomputeReason.ZoneChange));
        Assert.True(observer.RequiresKeyframe);

        observer.ClearKeyframeRequirement();
        Assert.False(observer.RequiresKeyframe);
    }

    /// <summary>SetZone takes the new placement so the first query cannot use a stale position.</summary>
    [Fact]
    public void A_zone_change_takes_the_new_placement()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);

        var entity = InterestTestKit.Spawn(secondZone, 101, 5);
        var observer = InterestTestKit.Observe(manager, firstZone, Session, 10, 10, EntityHandle.None);

        var placement = InterestTestKit.Place(40, 10);
        manager.SetZone(Session, secondZone.Id, placement);

        Assert.Equal(placement, observer.Position);
        Assert.Equal(ChunkCoord.FromTile(placement.Tile), observer.CenterChunk);

        Assert.Equal([entity], InterestTestKit.Query(manager, Session));
        Assert.Equal(ChunkCoord.FromTile(placement.Tile), observer.CenterChunk);
    }

    /// <summary>Two observers in one zone can run different visibility policies.</summary>
    [Fact]
    public void Two_observers_in_one_zone_can_run_different_policies()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        var entity = InterestTestKit.Spawn(zone, 37, 5);
        var narrowSession = InterestTestKit.NewSession("00000000-0000-0000-0000-000000000010");
        var wideSession = InterestTestKit.NewSession("00000000-0000-0000-0000-000000000011");
        var narrow = InterestTestKit.Observe(manager, zone, narrowSession, 10, 10, EntityHandle.None);
        var wide = InterestTestKit.Observe(manager, zone, wideSession, 10, 10, EntityHandle.None);

        manager.SetPolicy(narrowSession, new InterestPolicy(radiusChunks: 0));
        manager.SetPolicy(wideSession, new InterestPolicy(radiusChunks: 2));

        Assert.Empty(InterestTestKit.Query(manager, narrowSession));
        Assert.Equal([entity], InterestTestKit.Query(manager, wideSession));
        Assert.Equal(1, narrow.BaseChunkCount);
        Assert.Equal(25, wide.BaseChunkCount);
    }

    /// <summary>Two zones can run different radii from the same manager.</summary>
    [Fact]
    public void Two_zones_can_run_different_radii()
    {
        var smallZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var largeZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(smallZone);
        _ = manager.RegisterZone(largeZone);

        manager.SetZonePolicy(smallZone.Id, new InterestPolicy(radiusChunks: 0));
        manager.SetZonePolicy(largeZone.Id, new InterestPolicy(radiusChunks: 2));

        var smallEntity = InterestTestKit.Spawn(smallZone, 37, 5);
        var largeEntity = InterestTestKit.Spawn(largeZone, 37, 5);

        var smallSession = InterestTestKit.NewSession("00000000-0000-0000-0000-000000000012");
        var largeSession = InterestTestKit.NewSession("00000000-0000-0000-0000-000000000013");
        var small = InterestTestKit.Observe(manager, smallZone, smallSession, 10, 10, EntityHandle.None);
        var large = InterestTestKit.Observe(manager, largeZone, largeSession, 10, 10, EntityHandle.None);

        Assert.Empty(InterestTestKit.Query(manager, smallSession));
        Assert.Equal([largeEntity], InterestTestKit.Query(manager, largeSession));
        Assert.False(small.IsVisible(smallEntity));
        Assert.NotEqual(small.Policy.RadiusChunks, large.Policy.RadiusChunks);
        Assert.Equal(1, small.BaseChunkCount);
        Assert.Equal(25, large.BaseChunkCount);
    }

    /// <summary>A later global policy overrides a per-zone policy.</summary>
    [Fact]
    public void A_global_policy_overrides_a_zone_policy()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        manager.SetZonePolicy(zone.Id, new InterestPolicy(radiusChunks: 0));
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        manager.SetPolicy(new InterestPolicy(radiusChunks: 1));
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(1, observer.Policy.RadiusChunks);
        Assert.Equal(9, observer.BaseChunkCount);
        Assert.Equal(1, manager.TryGetZone(zone.Id, out var interest) ? interest.Policy.RadiusChunks : -1);
    }

    /// <summary>A zone identity cannot be silently rebound to another world.</summary>
    [Fact]
    public void Registering_a_different_world_for_the_same_zone_is_rejected()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var other = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        var first = manager.RegisterZone(zone);
        Assert.Same(first, manager.RegisterZone(zone));

        _ = Assert.Throws<ArgumentException>(() => manager.RegisterZone(other));
        Assert.Equal(1, manager.ZoneCount);
        Assert.True(manager.TryGetZone(zone.Id, out var registered));
        Assert.Equal(zone.Id, registered.Zone);
    }

    /// <summary>Unregistering a zone cascades to every observer still in it.</summary>
    [Fact]
    public void Unregistering_a_zone_cascades_to_its_observers()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);

        var first = InterestTestKit.Observe(
            manager,
            firstZone,
            InterestTestKit.NewSession("00000000-0000-0000-0000-000000000014"),
            10,
            10,
            EntityHandle.None
        );
        _ = InterestTestKit.Observe(
            manager,
            secondZone,
            InterestTestKit.NewSession("00000000-0000-0000-0000-000000000015"),
            10,
            10,
            EntityHandle.None
        );
        _ = InterestTestKit.Spawn(firstZone, 5, 5);
        _ = InterestTestKit.Query(manager, first.Session);
        Assert.Equal(1, first.Aliases.Count);

        Assert.True(manager.UnregisterZone(firstZone.Id));

        Assert.Equal(0, first.Aliases.Count);
        Assert.Equal(ZoneId.Empty, first.Zone);
        Assert.True(first.RequiresKeyframe);
        Assert.Equal(1, manager.ZoneCount);
        Assert.Equal(1, manager.ObserverCount);
        Assert.False(manager.UnregisterZone(firstZone.Id));
    }

    /// <summary>A local player change is reflected on the next query.</summary>
    [Fact]
    public void Changing_the_local_player_reports_the_new_alias()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var first = InterestTestKit.Spawn(zone, 5, 5);
        var second = InterestTestKit.Spawn(zone, 6, 5);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, first);

        _ = InterestTestKit.Query(manager, Session);
        var firstAlias = observer.LocalPlayer;
        Assert.True(observer.Aliases.TryGetAlias(first, out var expectedFirst));
        Assert.Equal(expectedFirst, firstAlias);

        manager.SetLocalPlayer(Session, second);

        Assert.Equal(second, observer.LocalPlayerHandle);
        Assert.True(observer.Aliases.TryGetAlias(second, out var expectedSecond));
        Assert.Equal(expectedSecond, observer.LocalPlayer);
        Assert.NotEqual(firstAlias, observer.LocalPlayer);
    }

    /// <summary>A dead or positionless alias reports an unknown distance.</summary>
    [Fact]
    public void Distance_is_unknown_for_a_dead_or_positionless_alias()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var dead = InterestTestKit.Spawn(zone, 5, 5);
        var positionless = InterestTestKit.Spawn(zone, 6, 5);
        _ = InterestTestKit.Query(manager, Session);

        Assert.True(observer.Aliases.TryGetAlias(dead, out var deadAlias));
        Assert.True(observer.Aliases.TryGetAlias(positionless, out var positionlessAlias));
        Assert.Equal(0, observer.DistanceChunks(deadAlias));

        InterestTestKit.Despawn(zone, dead);
        _ = zone.World.Remove<Position>(positionless);

        Assert.Equal(int.MaxValue, observer.DistanceChunks(deadAlias));
        Assert.Equal(int.MaxValue, observer.DistanceChunks(positionlessAlias));
    }

    /// <summary>Entered and left are one-shot; a deferred spawn stays pending without repeating.</summary>
    [Fact]
    public void Entered_and_left_are_one_shot_and_pending_spawns_persist()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var entity = InterestTestKit.Spawn(zone, 5, 5);
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal([entity], observer.Entered.ToArray());
        Assert.Equal([entity], observer.PendingSpawns.ToArray());

        // A deferred spawn is still pending but is no longer reported as entered.
        _ = InterestTestKit.Query(manager, Session);
        Assert.Empty(observer.Entered.ToArray());
        Assert.Equal([entity], observer.PendingSpawns.ToArray());

        Assert.True(observer.MarkSpawned(entity));
        Assert.False(observer.MarkSpawned(entity));
        Assert.Empty(observer.PendingSpawns.ToArray());

        InterestTestKit.Despawn(zone, entity);
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal([entity], observer.Left.ToArray());
        Assert.Empty(observer.PendingSpawns.ToArray());

        observer.ClearDiff();
        Assert.Empty(observer.Entered.ToArray());
        Assert.Empty(observer.Left.ToArray());
    }

    /// <summary>An unregistered observer is detached and reports nothing.</summary>
    [Fact]
    public void An_unregistered_observer_is_detached()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);
        _ = InterestTestKit.Spawn(zone, 5, 5);
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(1, observer.Aliases.Count);

        Assert.True(manager.UnregisterObserver(Session));

        Assert.Equal(ZoneId.Empty, observer.Zone);
        Assert.Equal(0, observer.Aliases.Count);
        Assert.True(observer.RequiresKeyframe);
        Assert.False(manager.UnregisterObserver(Session));
    }

    /// <summary>A zone policy cannot be set for an unknown zone.</summary>
    [Fact]
    public void Setting_a_zone_policy_for_an_unknown_zone_is_rejected()
    {
        var manager = new InterestManager();

        _ = Assert.Throws<ArgumentException>(() =>
            manager.SetZonePolicy(new ZoneId(Guid.Parse("77777777-7777-7777-7777-777777777777")), new InterestPolicy())
        );
    }

    /// <summary>A handoff for a session with no observer is rejected.</summary>
    [Fact]
    public void A_handoff_for_an_unknown_session_is_rejected()
    {
        var manager = new InterestManager();
        var state = new ObserverState();
        state.EnterZone(new ZoneId(InterestTestKit.ZoneAId));

        _ = Assert.Throws<ArgumentException>(() => manager.SyncFrom(Session, state, InterestTestKit.Place(10, 10)));
    }
}
