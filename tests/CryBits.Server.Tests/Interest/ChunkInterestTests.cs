using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Net.Abstractions;
using CryBits.Server.Interest;

namespace CryBits.Server.Tests.Interest;

/// <summary>
/// Verifies chunk area-of-interest boundaries, determinism, recompute triggers, party visibility,
/// zone isolation, and the allocation-free per-tick query.
/// </summary>
public sealed class ChunkInterestTests
{
    private static readonly SessionId Session = InterestTestKit.NewSession();

    private static WireEntityId AliasOf(ObserverInterest observer, EntityHandle handle) =>
        observer.Aliases.TryGetAlias(handle, out var alias) ? alias : WireEntityId.None;

    /// <summary>The default policy observes a five by five chunk square around the observer.</summary>
    [Fact]
    public void Default_policy_observes_a_five_by_five_chunk_square()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(
            manager,
            zone,
            Session,
            10,
            10,
            EntityHandle.None);

        var results = new List<EntityHandle>();
        Assert.Equal(0, manager.Query(Session, results));

        Assert.Equal(2, observer.Policy.RadiusChunks);
        Assert.Equal(25, observer.Policy.VisibleChunkCount);
        Assert.Equal(25, observer.VisibleChunkCount);
        Assert.Equal(InterestRecomputeReason.Initial, observer.LastRecompute);

        var chunks = observer.VisibleChunks.ToArray();
        Assert.Equal(new ChunkCoord(-2, -2), chunks[0]);
        Assert.Equal(new ChunkCoord(2, 2), chunks[^1]);
        Assert.Equal(25, chunks.Distinct().Count());
        Assert.Equal(chunks.OrderBy(chunk => chunk.Y).ThenBy(chunk => chunk.X), chunks);
    }

    /// <summary>An entity in a visible chunk is returned; one beyond the square never is.</summary>
    [Fact]
    public void Entities_outside_the_visible_chunks_are_never_returned()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var inside = InterestTestKit.Spawn(zone, 5, 5);
        var atEdge = InterestTestKit.Spawn(zone, (2 * ChunkCoord.SizeInTiles) - 1, 5);
        var outside = InterestTestKit.Spawn(zone, 3 * ChunkCoord.SizeInTiles, 5);

        var results = InterestTestKit.Query(manager, Session);

        Assert.Equal([inside, atEdge], results);
        Assert.True(observer.Contains(inside));
        Assert.False(observer.Contains(outside));
        Assert.DoesNotContain(outside, results);
    }

    /// <summary>Chunks are shared across maps, so a query never leaks an entity of another map.</summary>
    [Fact]
    public void Entities_on_another_map_are_never_returned()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        _ = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var sameMap = InterestTestKit.Spawn(zone, 5, 5);
        var otherMap = InterestTestKit.Spawn(zone, 5, 5, InterestTestKit.OtherMap);

        Assert.Equal([sameMap], InterestTestKit.Query(manager, Session));
        Assert.DoesNotContain(otherMap, InterestTestKit.Query(manager, Session));
    }

    /// <summary>A chunk crossing respawns only the entities that really entered or left.</summary>
    [Fact]
    public void Chunk_boundary_crossing_enters_and_leaves_entities()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var stay = InterestTestKit.Spawn(zone, 5, 5);
        var leave = InterestTestKit.Spawn(zone, -59, 5);
        var enter = InterestTestKit.Spawn(zone, 101, 5);
        var far = InterestTestKit.Spawn(zone, 165, 5);

        Assert.Equal([stay, leave], InterestTestKit.Query(manager, Session));
        Assert.Equal([stay, leave], observer.Entered.ToArray());

        manager.SetPosition(Session, InterestTestKit.Place(40, 10));
        Assert.Equal([stay, enter], InterestTestKit.Query(manager, Session));

        Assert.Equal([enter], observer.Entered.ToArray());
        Assert.Equal([leave], observer.Left.ToArray());
        Assert.False(observer.Contains(leave));
        Assert.False(observer.Contains(far));
    }

    /// <summary>A departed alias is released and the lowest free alias is reused deterministically.</summary>
    [Fact]
    public void A_released_alias_is_reused_for_the_next_entering_entity()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var stay = InterestTestKit.Spawn(zone, 5, 5);
        var leave = InterestTestKit.Spawn(zone, -59, 5);
        var enter = InterestTestKit.Spawn(zone, 101, 5);

        _ = InterestTestKit.Query(manager, Session);
        var stayAlias = observer.Aliases.TryGetAlias(stay, out var assigned) ? assigned : WireEntityId.None;
        var leaveAlias = observer.Aliases.TryGetAlias(leave, out var leaving) ? leaving : WireEntityId.None;

        Assert.Equal(new WireEntityId(0), stayAlias);
        Assert.Equal(new WireEntityId(1), leaveAlias);

        manager.SetPosition(Session, InterestTestKit.Place(40, 10));
        _ = InterestTestKit.Query(manager, Session);

        Assert.False(observer.Aliases.TryGetAlias(leave, out _));
        Assert.True(observer.Aliases.TryResolve(leaveAlias, out var rebound));
        Assert.Equal(enter, rebound);
        Assert.NotEqual(leave, rebound);
        Assert.True(observer.Aliases.TryGetAlias(enter, out var enterAlias));
        Assert.Equal(leaveAlias, enterAlias);
    }

    /// <summary>Creating and indexing entities in another order changes nothing.</summary>
    [Fact]
    public void Insertion_order_does_not_change_the_result()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var firstManager = new InterestManager();
        _ = firstManager.RegisterZone(firstZone);
        var firstObserver = InterestTestKit.Observe(
            firstManager,
            firstZone,
            Session,
            10,
            10,
            EntityHandle.None);

        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var secondManager = new InterestManager();
        _ = secondManager.RegisterZone(secondZone);
        var secondObserver = InterestTestKit.Observe(
            secondManager,
            secondZone,
            Session,
            10,
            10,
            EntityHandle.None);

        var firstHandles = new List<EntityHandle>();
        var positions = new[] { (5, 5), (-59, 5), (101, 5), (37, 5) };
        foreach (var (x, y) in positions)
        {
            firstHandles.Add(InterestTestKit.Create(firstZone, x, y));
        }

        for (var i = 0; i < firstHandles.Count; i++)
        {
            InterestTestKit.Index(firstZone, firstHandles[i]);
        }

        var secondHandles = new List<EntityHandle>();
        foreach (var (x, y) in positions)
        {
            secondHandles.Add(InterestTestKit.Create(secondZone, x, y));
        }

        for (var i = secondHandles.Count - 1; i >= 0; i--)
        {
            InterestTestKit.Index(secondZone, secondHandles[i]);
        }

        var firstResults = InterestTestKit.Query(firstManager, Session);
        var secondResults = InterestTestKit.Query(secondManager, Session);

        Assert.Equal(firstResults, secondResults);
        for (var i = 0; i < firstHandles.Count; i++)
        {
            Assert.Equal(AliasOf(firstObserver, firstHandles[i]), AliasOf(secondObserver, secondHandles[i]));
        }
    }

    /// <summary>Moving the observer into its own chunk boundary is the only trigger for the same square.</summary>
    [Fact]
    public void A_move_inside_the_same_chunk_does_not_recompute_the_square()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.Initial, observer.LastRecompute);

        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.None, observer.LastRecompute);

        manager.SetPosition(Session, InterestTestKit.Place(20, 20));
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.None, observer.LastRecompute);

        manager.SetPosition(Session, InterestTestKit.Place(40, 20));
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.ChunkBoundary, observer.LastRecompute);
    }

    /// <summary>A policy change recomputes the square and shrinks it.</summary>
    [Fact]
    public void A_policy_change_recomputes_the_square()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(25, observer.VisibleChunkCount);

        manager.SetPolicy(new InterestPolicy(radiusChunks: 1));
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(9, observer.VisibleChunkCount);
        Assert.True(observer.LastRecompute.HasFlag(InterestRecomputeReason.Policy));
        Assert.Equal(new ChunkCoord(-1, -1), observer.VisibleChunks[0]);
        Assert.Equal(new ChunkCoord(1, 1), observer.VisibleChunks[^1]);
    }

    /// <summary>A content revision change recomputes once and then settles.</summary>
    [Fact]
    public void A_content_revision_change_recomputes_the_square()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        _ = InterestTestKit.Query(manager, Session);
        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.None, observer.LastRecompute);

        manager.SetContentRevision(InterestTestKit.Revision);
        _ = InterestTestKit.Query(manager, Session);

        Assert.True(observer.LastRecompute.HasFlag(InterestRecomputeReason.ContentRevision));
        Assert.Equal(InterestTestKit.Revision, observer.ContentRevision);

        _ = InterestTestKit.Query(manager, Session);
        Assert.Equal(InterestRecomputeReason.None, observer.LastRecompute);
    }

    /// <summary>A zone change releases every alias and observes only the new zone.</summary>
    [Fact]
    public void A_zone_change_resets_interest_and_aliases()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);
        var observer = InterestTestKit.Observe(
            manager,
            firstZone,
            Session,
            10,
            10,
            EntityHandle.None);

        _ = InterestTestKit.Spawn(firstZone, 5, 5);
        var secondEntity = InterestTestKit.Spawn(secondZone, 5, 5);

        Assert.Single(InterestTestKit.Query(manager, Session));
        Assert.Equal(1, observer.Aliases.Count);

        manager.SetZone(Session, secondZone.Id);

        Assert.Equal(secondZone.Id, observer.Zone);
        Assert.Equal(0, observer.Aliases.Count);
        Assert.Equal(0, observer.VisibleChunkCount);

        Assert.Equal([secondEntity], InterestTestKit.Query(manager, Session));
        Assert.True(observer.LastRecompute.HasFlag(InterestRecomputeReason.ZoneChange));
        Assert.True(observer.Aliases.TryGetAlias(secondEntity, out var alias));
        Assert.Equal(secondEntity, observer.Aliases.Resolve(alias));
    }

    /// <summary>Two zones with the same chunk coordinates never observe each other.</summary>
    [Fact]
    public void Two_zones_never_share_interest()
    {
        var firstZone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var secondZone = InterestTestKit.NewZone(InterestTestKit.ZoneBId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(firstZone);
        _ = manager.RegisterZone(secondZone);

        var first = InterestTestKit.Spawn(firstZone, 5, 5);
        var second = InterestTestKit.Spawn(secondZone, 5, 5);

        var firstSession = InterestTestKit.NewSession("00000000-0000-0000-0000-00000000000a");
        var secondSession = InterestTestKit.NewSession("00000000-0000-0000-0000-00000000000b");
        _ = InterestTestKit.Observe(manager, firstZone, firstSession, 10, 10, EntityHandle.None);
        _ = InterestTestKit.Observe(manager, secondZone, secondSession, 10, 10, EntityHandle.None);

        Assert.Equal([first], InterestTestKit.Query(manager, firstSession));
        Assert.Equal([second], InterestTestKit.Query(manager, secondSession));
        Assert.Equal(2, manager.ZoneCount);
    }

    /// <summary>A party member in the extension ring is visible; a non-party entity is not.</summary>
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

        manager.SetParty(Session, [partyMember]);

        Assert.Equal([baseEntity, partyMember], InterestTestKit.Query(manager, Session));
        Assert.Equal(24, observer.PartyChunkCount);
        Assert.Equal(new ChunkCoord(-3, -3), observer.PartyChunks[0]);
        Assert.False(observer.Contains(stranger));
        Assert.True(observer.IsPartyMember(partyMember));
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
        manager.SetParty(Session, [partyMember]);

        Assert.Equal([baseEntity, partyMember], InterestTestKit.Query(manager, Session));

        manager.SetPolicy(new InterestPolicy(party: PartyVisibilityPolicy.Disabled));

        Assert.Equal([baseEntity], InterestTestKit.Query(manager, Session));
        Assert.Equal(0, observer.PartyChunkCount);
        Assert.Empty(observer.Party);
        Assert.Equal(25, observer.VisibleChunkCount);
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
        manager.SetParty(Session, [nearMember, farMember]);

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 1)));
        Assert.Equal([nearMember], InterestTestKit.Query(manager, Session));
        Assert.Equal(24, observer.PartyChunkCount);

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 2)));
        Assert.Equal([nearMember, farMember], InterestTestKit.Query(manager, Session));

        manager.SetPolicy(new InterestPolicy(party: new PartyVisibilityPolicy(true, 0)));
        Assert.Empty(InterestTestKit.Query(manager, Session));
    }

    /// <summary>An entity that moves into a visible chunk is spawned and one that moves out despawns.</summary>
    [Fact]
    public void Entity_movement_across_a_chunk_boundary_enters_and_leaves()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var mover = InterestTestKit.Spawn(zone, 165, 5);
        Assert.Empty(InterestTestKit.Query(manager, Session));

        InterestTestKit.Move(zone, mover, 5, 5);
        Assert.Equal([mover], InterestTestKit.Query(manager, Session));
        Assert.Equal([mover], observer.Entered.ToArray());
        Assert.True(observer.Aliases.TryGetAlias(mover, out var alias));

        InterestTestKit.Move(zone, mover, 165, 5);
        Assert.Empty(InterestTestKit.Query(manager, Session));
        Assert.Equal([mover], observer.Left.ToArray());
        Assert.False(observer.Aliases.TryGetAlias(mover, out _));
        Assert.False(observer.Aliases.TryResolve(alias, out _));
    }

    /// <summary>A despawn releases the alias and reports the entity as left.</summary>
    [Fact]
    public void A_despawn_releases_the_alias_and_reports_left()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var entity = InterestTestKit.Spawn(zone, 5, 5);
        Assert.Equal([entity], InterestTestKit.Query(manager, Session));
        Assert.True(observer.Aliases.TryGetAlias(entity, out var alias));

        InterestTestKit.Despawn(zone, entity);

        Assert.Empty(InterestTestKit.Query(manager, Session));
        Assert.Equal([entity], observer.Left.ToArray());
        Assert.Equal(0, observer.Aliases.Count);
        Assert.False(observer.Aliases.TryResolve(alias, out _));
    }

    /// <summary>Alias capacity exhaustion defers the highest entity indices until capacity frees.</summary>
    [Fact]
    public void Alias_capacity_exhaustion_defers_entities()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None, 2);

        var first = InterestTestKit.Spawn(zone, 5, 5);
        var second = InterestTestKit.Spawn(zone, 6, 5);
        var third = InterestTestKit.Spawn(zone, 7, 5);

        Assert.Equal([first, second, third], InterestTestKit.Query(manager, Session));
        Assert.Equal(2, observer.Aliases.Count);
        Assert.Equal(1, observer.UnaliasedCount);
        Assert.Equal([first, second], observer.Entered.ToArray());
        Assert.False(observer.Aliases.TryGetAlias(third, out _));

        InterestTestKit.Despawn(zone, first);

        Assert.Equal([second, third], InterestTestKit.Query(manager, Session));
        Assert.Equal(0, observer.UnaliasedCount);
        Assert.True(observer.Aliases.TryGetAlias(third, out var recovered));
        Assert.Equal([third], observer.Entered.ToArray());
        Assert.Equal([first], observer.Left.ToArray());
        Assert.Equal(2, observer.KnownEntities.Count);
        Assert.Equal(new WireEntityId(0), recovered);
    }

    /// <summary>The interest set and the alias view are ascending by entity index.</summary>
    [Fact]
    public void The_interest_set_and_alias_view_are_ascending()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var handles = new List<EntityHandle>
        {
            InterestTestKit.Spawn(zone, 5, 5),
            InterestTestKit.Spawn(zone, 6, 5),
            InterestTestKit.Spawn(zone, 20, 20),
        };

        var results = InterestTestKit.Query(manager, Session);

        Assert.Equal(handles, results);
        Assert.Equal(handles.Select(handle => handle.Index), results.Select(handle => handle.Index));
        Assert.Equal(observer.KnownEntities.Select(alias => alias.Value), new[] { 0u, 1u, 2u });
    }

    /// <summary>A stable interest set is queried without allocating.</summary>
    [Fact]
    public void The_per_tick_query_does_not_allocate()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        for (var i = 0; i < 6; i++)
        {
            _ = InterestTestKit.Spawn(zone, 5 + i, 5);
        }

        var results = new List<EntityHandle>(16);
        _ = manager.Query(Session, results);
        for (var i = 0; i < 8; i++)
        {
            _ = manager.Query(Session, results);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            _ = manager.Query(Session, results);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(6, results.Count);
        Assert.Equal(InterestRecomputeReason.None, observer.LastRecompute);
        Assert.Equal(0, allocated);
    }

    /// <summary>A missing session reports an empty set instead of throwing.</summary>
    [Fact]
    public void An_unknown_session_reports_an_empty_set()
    {
        var manager = new InterestManager();
        var results = new List<EntityHandle> { new(9, 1) };

        Assert.Equal(0, manager.Query(InterestTestKit.NewSession("00000000-0000-0000-0000-00000000000f"), results));
        Assert.Empty(results);
    }
}
