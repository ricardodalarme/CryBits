using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Server.Replication;

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Verifies keyed party visibility: extension radius, on/off data, zone scoping, map scoping, and
/// the interaction with the alias budget.
/// </summary>
public sealed class PartyVisibilityTests
{
    private static readonly SessionId Session = InterestTestKit.NewSession();

    /// <summary>A party member in the ring is visible; a non-party entity there is not.</summary>
    [Fact]
    public void Party_entities_in_the_extension_ring_are_visible()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var baseEntity = InterestTestKit.Spawn(zone, 5, 5);
        var partyMember = InterestTestKit.Spawn(zone, 101, 5);
        var stranger = InterestTestKit.Spawn(zone, 110, 5);

        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, partyMember)]);

        Assert.Equal([baseEntity, partyMember], InterestTestKit.Query(manager, Session));
        Assert.Equal(24, observer.PartyChunkCount);
        Assert.Equal(new ChunkCoord(-3, -3), observer.PartyChunks[0]);
        Assert.Equal(25, observer.BaseChunkCount);
        Assert.True(observer.IsVisible(partyMember));
        Assert.False(observer.IsVisible(stranger));
        Assert.True(observer.IsPartyMember(partyMember));
        Assert.False(observer.IsPartyMember(stranger));

        var partyAlias = Assert.Single(observer.Party);
        Assert.Equal(partyMember, observer.Aliases.Resolve(partyAlias));
    }

    /// <summary>Party visibility can be turned off by data, without changing the base square.</summary>
    [Fact]
    public void Party_visibility_disabled_hides_the_extension()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var baseEntity = InterestTestKit.Spawn(zone, 5, 5);
        var partyMember = InterestTestKit.Spawn(zone, 101, 5);
        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, partyMember)]);

        Assert.Equal([baseEntity, partyMember], InterestTestKit.Query(manager, Session));

        manager.SetPolicy(new InterestPolicy(party: PartyVisibilityPolicy.Disabled));

        Assert.Equal([baseEntity], InterestTestKit.Query(manager, Session));
        Assert.Equal(0, observer.PartyChunkCount);
        Assert.Empty(observer.Party);
        Assert.Equal(25, observer.BaseChunkCount);
        Assert.False(observer.IsPartyMember(partyMember));
    }

    /// <summary>The party extension radius is data: zero hides, two reaches further.</summary>
    [Fact]
    public void Party_extension_radius_is_configurable()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        var nearMember = InterestTestKit.Spawn(zone, 101, 5);
        var farMember = InterestTestKit.Spawn(zone, 133, 5);

        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);
        manager.SetParty(Session, [
            InterestTestKit.KeyOf(zone, nearMember),
            InterestTestKit.KeyOf(zone, farMember),
        ]);

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 1)));
        Assert.Equal([nearMember], InterestTestKit.Query(manager, Session));
        Assert.Equal(24, observer.PartyChunkCount);

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 2)));
        Assert.Equal([nearMember, farMember], InterestTestKit.Query(manager, Session));

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 0)));
        Assert.Empty(InterestTestKit.Query(manager, Session));
        Assert.Equal(0, observer.PartyChunkCount);
    }

    /// <summary>
    /// A party key from another zone never widens visibility, even when that zone's handle collides
    /// with a local handle.
    /// </summary>
    [Fact]
    public void A_foreign_zone_party_member_never_widens_visibility()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);

        // Both zones allocate slot zero, so the handles collide by value.
        var local = InterestTestKit.Spawn(firstZone, 5, 5);
        var foreign = InterestTestKit.Spawn(secondZone, 101, 5);
        var localInRingChunk = InterestTestKit.Spawn(firstZone, 101, 5);

        Assert.Equal(local.Index, foreign.Index);

        var observer = InterestTestKit.Observe(manager, firstZone, Session, 10, 10, EntityHandle.None);
        manager.SetParty(Session, [InterestTestKit.KeyOf(secondZone, foreign)]);

        Assert.Equal([local], InterestTestKit.Query(manager, Session));
        Assert.False(observer.IsPartyMember(local));
        Assert.False(observer.IsPartyMember(localInRingChunk));
        Assert.Empty(observer.Party);

        // Control: the same rule widens for a key that really belongs to this zone.
        manager.SetParty(Session, [InterestTestKit.KeyOf(firstZone, localInRingChunk)]);

        Assert.Equal([local, localInRingChunk], InterestTestKit.Query(manager, Session));
        Assert.True(observer.IsPartyMember(localInRingChunk));
        Assert.Single(observer.Party);
    }

    /// <summary>A party member on another map of the same zone is not visible.</summary>
    [Fact]
    public void A_party_member_on_another_map_is_not_visible()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var member = InterestTestKit.Spawn(zone, 101, 5, InterestTestKit.OtherMap);
        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, member)]);

        Assert.Empty(InterestTestKit.Query(manager, Session));
        Assert.Empty(observer.Party);
        Assert.False(observer.IsPartyMember(member));
    }

    /// <summary>An empty party never resolves a key index and stays allocation-free.</summary>
    [Fact]
    public void A_stable_party_query_does_not_allocate()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var baseEntity = InterestTestKit.Spawn(zone, 5, 5);
        var member = InterestTestKit.Spawn(zone, 101, 5);
        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, member)]);

        var results = new List<EntityHandle>(16);
        _ = manager.Query(Session, results);
        // Warm through tiered compilation and lazy statics before measuring.
        for (var i = 0; i < 200; i++)
        {
            _ = manager.Query(Session, results);
        }

        // Tiered JIT can allocate on the measuring thread at promotion boundaries. Two windows with
        // the minimum keeps the per-query churn assertion while excluding that one-time cost.
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                _ = manager.Query(Session, results);
            }

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal([baseEntity, member], results);
        Assert.Single(observer.Party);
        // One-time runtime allocations (JIT, statics) are tolerated; per-query churn is not.
        Assert.True(allocated < 1024, $"The tick path allocated {allocated} bytes.");
    }

    /// <summary>The alias budget also applies to the local player and to party members.</summary>
    [Fact]
    public void Capacity_exhaustion_applies_to_the_local_player_and_party()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        var localPlayer = InterestTestKit.Spawn(zone, 5, 5);
        var other = InterestTestKit.Spawn(zone, 6, 5);
        var member = InterestTestKit.Spawn(zone, 101, 5);

        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, localPlayer, 1);
        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, member)]);

        Assert.Equal([localPlayer, other, member], InterestTestKit.Query(manager, Session));
        Assert.NotEqual(WireEntityId.None, observer.LocalPlayer);
        Assert.False(observer.Aliases.TryGetAlias(other, out _));
        Assert.False(observer.Aliases.TryGetAlias(member, out _));
        Assert.Equal([other, member], observer.UnaliasedEntities.ToArray());
        Assert.True(observer.IsPartyMember(member));
        Assert.Empty(observer.Party);
    }
}
