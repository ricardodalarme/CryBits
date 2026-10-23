using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;

namespace CryBits.Simulation.Tests.Ecs.Spatial;

/// <summary>
/// Verifies chunk bucketing, tile occupancy, deterministic ordering, and the world invariant of the
/// zone spatial index.
/// </summary>
public sealed class ZoneSpatialIndexTests
{
    private static readonly MapId Map = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly MapId OtherMap = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    /// <summary>A world with the authoritative Position component registered.</summary>
    private static World NewWorld()
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        return world;
    }

    /// <summary>Creates an entity placed on a tile of the default map.</summary>
    private static EntityHandle Spawn(World world, int x, int y, MapId? map = null)
    {
        var handle = world.Create(EntityKey.New());
        var tile = new TilePosition(x, y);
        _ = world.Add(handle, new Position(map ?? Map, tile, WorldPosition.FromTile(tile), Direction.None));
        return handle;
    }

    /// <summary>Builds the authoritative position used by Add and Move.</summary>
    private static Position Place(int x, int y, MapId? map = null)
    {
        var tile = new TilePosition(x, y);
        return new Position(map ?? Map, tile, WorldPosition.FromTile(tile), Direction.None);
    }

    /// <summary>Add places the handle in the bucket of the chunk that contains its tile.</summary>
    [Fact]
    public void Add_places_the_handle_in_the_chunk_of_its_tile()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(3, 1);

        index.Add(handle, Place(5, 6), collidable: false);

        Assert.Equal(1, index.Count);
        Assert.Equal([handle], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
        Assert.Empty(index.QueryChunk(new ChunkCoord(1, 0)).ToArray());
    }

    /// <summary>Negative tiles are mapped with floor division, not truncation.</summary>
    [Fact]
    public void Negative_tiles_use_floor_division_for_chunks()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);

        index.Add(handle, Place(-1, -1), collidable: false);

        Assert.Equal([handle], index.QueryChunk(new ChunkCoord(-1, -1)).ToArray());
        Assert.Empty(index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>Bucket iteration is ascending by handle regardless of insertion order.</summary>
    [Fact]
    public void Chunk_buckets_iterate_in_ascending_handle_order()
    {
        var index = new ZoneSpatialIndex();
        var first = new EntityHandle(1, 1);
        var second = new EntityHandle(2, 1);
        var third = new EntityHandle(5, 3);

        index.Add(third, Place(1, 1), collidable: false);
        index.Add(first, Place(2, 2), collidable: false);
        index.Add(second, Place(3, 3), collidable: false);

        Assert.Equal([first, second, third], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>Remove drops the handle and the entity count.</summary>
    [Fact]
    public void Remove_drops_the_handle_from_its_chunk()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(4, 1);
        index.Add(handle, Place(1, 1), collidable: false);

        index.Remove(handle);

        Assert.Equal(0, index.Count);
        Assert.Empty(index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>Removing a handle that was never indexed is a caller error.</summary>
    [Fact]
    public void Remove_rejects_an_unknown_handle()
    {
        var index = new ZoneSpatialIndex();

        Assert.Throws<InvalidOperationException>(() => index.Remove(new EntityHandle(9, 1)));
    }

    /// <summary>Adding the same handle twice is rejected.</summary>
    [Fact]
    public void Add_rejects_a_duplicate_handle()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(2, 1);
        index.Add(handle, Place(1, 1), collidable: false);

        Assert.Throws<InvalidOperationException>(() => index.Add(handle, Place(2, 2), collidable: false));
    }

    /// <summary>Add rejects the explicit "no entity" handle.</summary>
    [Fact]
    public void Add_rejects_the_none_handle()
    {
        var index = new ZoneSpatialIndex();

        Assert.Throws<ArgumentException>(() => index.Add(EntityHandle.None, Place(1, 1), collidable: false));
    }

    /// <summary>Moving across chunks removes the old bucket entry and adds the new one.</summary>
    [Fact]
    public void Move_between_chunks_updates_both_buckets()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);
        var oldPosition = Place(31, 31);
        index.Add(handle, oldPosition, collidable: false);

        index.Move(handle, oldPosition, Place(32, 0), collidable: false);

        Assert.Empty(index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
        Assert.Equal([handle], index.QueryChunk(new ChunkCoord(1, 0)).ToArray());
        Assert.Equal(1, index.Count);
    }

    /// <summary>Moving within a chunk keeps the bucket sorted.</summary>
    [Fact]
    public void Move_within_a_chunk_keeps_the_bucket_sorted()
    {
        var index = new ZoneSpatialIndex();
        var first = new EntityHandle(1, 1);
        var second = new EntityHandle(2, 1);
        index.Add(first, Place(1, 1), collidable: false);
        index.Add(second, Place(2, 2), collidable: false);

        index.Move(second, Place(2, 2), Place(3, 3), collidable: false);

        Assert.Equal([first, second], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>Move rejects an old position that the index does not hold.</summary>
    [Fact]
    public void Move_rejects_a_stale_old_position()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);
        index.Add(handle, Place(1, 1), collidable: false);

        Assert.Throws<InvalidOperationException>(
            () => index.Move(handle, Place(2, 2), Place(3, 3), collidable: false));
        Assert.Equal([handle], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>An AABB includes the boundary tiles and excludes the tile just outside them.</summary>
    [Fact]
    public void QueryAabb_includes_boundary_tiles_and_excludes_outside()
    {
        var index = new ZoneSpatialIndex();
        var corner = new EntityHandle(1, 1);
        var inside = new EntityHandle(2, 1);
        var outside = new EntityHandle(3, 1);
        index.Add(corner, Place(0, 0), collidable: false);
        index.Add(inside, Place(3, 3), collidable: false);
        index.Add(outside, Place(4, 4), collidable: false);

        var results = new List<EntityHandle>();
        index.QueryAabb(new TileRect(0, 0, 4, 4), results);

        Assert.Equal([corner, inside], results.ToArray());
    }

    /// <summary>An AABB across chunk borders finds handles from both chunks, sorted, replacing the list.</summary>
    [Fact]
    public void QueryAabb_spans_chunks_and_replaces_the_results()
    {
        var index = new ZoneSpatialIndex();
        var low = new EntityHandle(1, 1);
        var high = new EntityHandle(7, 2);
        var far = new EntityHandle(4, 1);
        index.Add(high, Place(33, 33), collidable: false);
        index.Add(far, Place(100, 100), collidable: false);
        index.Add(low, Place(30, 30), collidable: false);

        var results = new List<EntityHandle> { new(99, 9) };
        index.QueryAabb(new TileRect(30, 30, 4, 4), results);

        Assert.Equal([low, high], results.ToArray());
    }

    /// <summary>An empty rectangle returns no handle at all.</summary>
    [Fact]
    public void QueryAabb_returns_nothing_for_an_empty_rectangle()
    {
        var index = new ZoneSpatialIndex();
        index.Add(new EntityHandle(1, 1), Place(1, 1), collidable: false);
        var results = new List<EntityHandle>();

        index.QueryAabb(new TileRect(1, 1, 0, 5), results);

        Assert.Empty(results);
    }

    /// <summary>A radius includes the tiles on its square boundary.</summary>
    [Fact]
    public void QueryRadius_includes_the_square_boundary()
    {
        var index = new ZoneSpatialIndex();
        var center = new EntityHandle(1, 1);
        var corner = new EntityHandle(2, 1);
        var edge = new EntityHandle(3, 1);
        var outsideEdge = new EntityHandle(4, 1);
        var outsideDiagonal = new EntityHandle(5, 1);
        index.Add(center, Place(10, 10), collidable: false);
        index.Add(corner, Place(12, 12), collidable: false);
        index.Add(edge, Place(8, 10), collidable: false);
        index.Add(outsideEdge, Place(13, 10), collidable: false);
        index.Add(outsideDiagonal, Place(7, 7), collidable: false);

        var results = new List<EntityHandle>();
        index.QueryRadius(new TilePosition(10, 10), 2, results);

        Assert.Equal([center, corner, edge], results.ToArray());
    }

    /// <summary>A zero radius returns only the centre tile.</summary>
    [Fact]
    public void QueryRadius_of_zero_returns_the_centre_tile()
    {
        var index = new ZoneSpatialIndex();
        var center = new EntityHandle(2, 1);
        index.Add(center, Place(5, 5), collidable: false);
        index.Add(new EntityHandle(3, 1), Place(6, 5), collidable: false);

        var results = new List<EntityHandle>();
        index.QueryRadius(new TilePosition(5, 5), 0, results);

        Assert.Equal([center], results.ToArray());
    }

    /// <summary>A negative radius is rejected instead of silently returning nothing.</summary>
    [Fact]
    public void QueryRadius_rejects_a_negative_radius()
    {
        var index = new ZoneSpatialIndex();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => index.QueryRadius(TilePosition.Zero, -1, new List<EntityHandle>()));
    }

    /// <summary>Only collidable entities block their tile.</summary>
    [Fact]
    public void Collidable_entities_block_their_tile()
    {
        var index = new ZoneSpatialIndex();
        var blocker = new EntityHandle(1, 1);
        var ghost = new EntityHandle(2, 1);
        index.Add(blocker, Place(4, 4), collidable: true);
        index.Add(ghost, Place(5, 5), collidable: false);

        Assert.Equal(blocker, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(5, 5)));
        Assert.Null(index.FindBlockingEntity(OtherMap, new TilePosition(4, 4)));
    }

    /// <summary>Moving a collidable entity releases the old tile and blocks the new one.</summary>
    [Fact]
    public void Move_moves_tile_occupancy()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);
        index.Add(handle, Place(4, 4), collidable: true);

        index.Move(handle, Place(4, 4), Place(4, 5), collidable: true);

        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        Assert.Equal(handle, index.FindBlockingEntity(Map, new TilePosition(4, 5)));
    }

    /// <summary>Collidability can be gained and lost through an explicit move.</summary>
    [Fact]
    public void Move_can_change_collidability()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);
        index.Add(handle, Place(4, 4), collidable: false);

        index.Move(handle, Place(4, 4), Place(4, 5), collidable: true);
        Assert.Equal(handle, index.FindBlockingEntity(Map, new TilePosition(4, 5)));

        index.Move(handle, Place(4, 5), Place(4, 6), collidable: false);
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 5)));
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 6)));
    }

    /// <summary>Removing a collidable entity frees its tile.</summary>
    [Fact]
    public void Remove_clears_occupancy()
    {
        var index = new ZoneSpatialIndex();
        var handle = new EntityHandle(1, 1);
        index.Add(handle, Place(4, 4), collidable: true);

        index.Remove(handle);

        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 4)));
    }

    /// <summary>Two collidable entities cannot block the same tile: the existing occupant keeps it.</summary>
    [Fact]
    public void Add_rejects_duplicate_occupancy()
    {
        var index = new ZoneSpatialIndex();
        var first = new EntityHandle(1, 1);
        var second = new EntityHandle(2, 1);
        index.Add(first, Place(4, 4), collidable: true);

#if DEBUG
        Assert.Throws<InvalidOperationException>(
            () => index.Add(second, Place(4, 4), collidable: true));
        Assert.Equal(1, index.Count);
#else
        // Release builds resolve the invariant failure in favour of the entity that already blocks the
        // tile: the newcomer is still indexed, but it does not block.
        index.Add(second, Place(4, 4), collidable: true);
        Assert.Equal(2, index.Count);
#endif

        Assert.Equal(first, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
    }

    /// <summary>Moving onto a tile that another collidable entity blocks leaves the occupant in place.</summary>
    [Fact]
    public void Move_rejects_duplicate_occupancy()
    {
        var index = new ZoneSpatialIndex();
        var mover = new EntityHandle(1, 1);
        var blocker = new EntityHandle(2, 1);
        index.Add(mover, Place(1, 1), collidable: true);
        index.Add(blocker, Place(9, 9), collidable: true);

#if DEBUG
        Assert.Throws<InvalidOperationException>(
            () => index.Move(mover, Place(1, 1), Place(9, 9), collidable: true));
        Assert.Equal(mover, index.FindBlockingEntity(Map, new TilePosition(1, 1)));
#else
        // Release builds keep the occupant and index the mover as non-blocking: it leaves the tile it
        // came from, and the destination still belongs to the entity that was already there.
        index.Move(mover, Place(1, 1), Place(9, 9), collidable: true);
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(1, 1)));
#endif

        Assert.Equal(blocker, index.FindBlockingEntity(Map, new TilePosition(9, 9)));
    }

    /// <summary>A non-collidable entity cannot become collidable on a tile that is already blocked.</summary>
    [Fact]
    public void Move_rejects_becoming_collidable_on_an_occupied_tile()
    {
        var index = new ZoneSpatialIndex();
        var ghost = new EntityHandle(1, 1);
        var blocker = new EntityHandle(2, 1);
        index.Add(ghost, Place(4, 4), collidable: false);
        index.Add(blocker, Place(4, 4), collidable: true);

#if DEBUG
        Assert.Throws<InvalidOperationException>(
            () => index.Move(ghost, Place(4, 4), Place(4, 4), collidable: true));
#else
        // Release builds keep the occupant, so the promotion of the ghost does not take the tile.
        index.Move(ghost, Place(4, 4), Place(4, 4), collidable: true);
#endif

        Assert.Equal(blocker, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        Assert.Equal(2, index.Count);
    }

    /// <summary>Demoting on the same tile frees the tile instead of leaving a stale blocker.</summary>
    [Fact]
    public void Move_demoting_on_the_same_tile_frees_occupancy()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 4, 4);
        var position = world.Read<Position>(handle);
        index.Add(handle, position, collidable: true);

        index.Move(handle, position, position, collidable: false);

        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        Assert.Equal([handle], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
        index.Validate(world);
    }

    /// <summary>Promoting on the same tile claims the tile exactly once.</summary>
    [Fact]
    public void Move_promoting_on_the_same_tile_claims_occupancy()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 4, 4);
        var position = world.Read<Position>(handle);
        index.Add(handle, position, collidable: false);

        index.Move(handle, position, position, collidable: true);

        Assert.Equal(handle, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        index.Validate(world);

        index.Move(handle, position, position, collidable: true);
        Assert.Equal(handle, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        index.Validate(world);
    }

    /// <summary>A handle removed after a same-tile demote leaves no dead occupancy behind.</summary>
    [Fact]
    public void Remove_after_a_same_tile_demote_leaves_no_occupancy()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 4, 4);
        var position = world.Read<Position>(handle);
        index.Add(handle, position, collidable: true);
        index.Move(handle, position, position, collidable: false);
        Assert.True(world.Destroy(handle));

        index.Remove(handle);

        Assert.Equal(0, index.Count);
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 4)));
        index.Validate(world);
    }

    /// <summary>A tile freed by a demote can be claimed by another collidable entity.</summary>
    [Fact]
    public void A_tile_freed_by_a_demote_can_be_claimed_again()
    {
        var index = new ZoneSpatialIndex();
        var demoted = new EntityHandle(1, 1);
        var newcomer = new EntityHandle(2, 1);
        index.Add(demoted, Place(4, 4), collidable: true);

        index.Move(demoted, Place(4, 4), Place(4, 4), collidable: false);
        index.Add(newcomer, Place(4, 4), collidable: true);

        Assert.Equal(newcomer, index.FindBlockingEntity(Map, new TilePosition(4, 4)));

        index.Remove(demoted);
        Assert.Equal(newcomer, index.FindBlockingEntity(Map, new TilePosition(4, 4)));
    }

    /// <summary>Clear removes buckets, index entries, and occupancy.</summary>
    [Fact]
    public void Clear_removes_all_state()
    {
        var index = new ZoneSpatialIndex();
        index.Add(new EntityHandle(1, 1), Place(4, 4), collidable: true);

        index.Clear();

        Assert.Equal(0, index.Count);
        Assert.Empty(index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(4, 4)));
    }

    /// <summary>A consistent index passes the world invariant.</summary>
    [Fact]
    public void Validate_accepts_a_consistent_index()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var walker = Spawn(world, 3, 4);
        var blocker = Spawn(world, 8, 9);
        index.Add(walker, world.Read<Position>(walker), collidable: false);
        index.Add(blocker, world.Read<Position>(blocker), collidable: true);

        index.Validate(world);
    }

    /// <summary>A positioned entity that was never added is caught.</summary>
    [Fact]
    public void Validate_catches_a_positioned_entity_that_was_never_indexed()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        _ = Spawn(world, 1, 1);

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));
    }

    /// <summary>A position written without a spatial move leaves a stale entry.</summary>
    [Fact]
    public void Validate_catches_a_position_written_without_a_move()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 1, 1);
        index.Add(handle, world.Read<Position>(handle), collidable: false);

        using (var scope = world.Write<Position>(handle))
        {
            scope.Value = Place(40, 40);
        }

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));
    }

    /// <summary>An indexed entity that was destroyed without a spatial removal is caught.</summary>
    [Fact]
    public void Validate_catches_an_indexed_entity_that_was_destroyed()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 1, 1);
        index.Add(handle, world.Read<Position>(handle), collidable: true);
        Assert.True(world.Destroy(handle));

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));
    }

    /// <summary>A collidable move that also updates the world position stays valid.</summary>
    [Fact]
    public void Validate_accepts_an_indexed_collidable_move()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 1, 1);
        var oldPosition = world.Read<Position>(handle);
        index.Add(handle, oldPosition, collidable: true);

        var newPosition = Place(2, 2);
        using (var scope = world.Write<Position>(handle))
        {
            scope.Value = newPosition;
        }

        index.Move(handle, oldPosition, newPosition, collidable: true);

        index.Validate(world);
        Assert.Equal(handle, index.FindBlockingEntity(Map, new TilePosition(2, 2)));
        Assert.Null(index.FindBlockingEntity(Map, new TilePosition(1, 1)));
    }

    /// <summary>A map-scoped chunk query excludes an adjacent map that shares the same tile.</summary>
    [Fact]
    public void QueryChunk_by_map_excludes_an_adjacent_map()
    {
        var index = new ZoneSpatialIndex();
        var here = new EntityHandle(1, 1);
        var elsewhere = new EntityHandle(2, 1);
        index.Add(here, Place(3, 3), collidable: false);
        index.Add(elsewhere, Place(3, 3, OtherMap), collidable: false);

        Assert.Equal([here], index.QueryChunk(Map, new ChunkCoord(0, 0)).ToArray());
        Assert.Equal([elsewhere], index.QueryChunk(OtherMap, new ChunkCoord(0, 0)).ToArray());
        Assert.Equal([here, elsewhere], index.QueryChunk(new ChunkCoord(0, 0)).ToArray());
    }

    /// <summary>A map-scoped AABB excludes an adjacent map that shares the same tile bounds.</summary>
    [Fact]
    public void QueryAabb_by_map_excludes_an_adjacent_map()
    {
        var index = new ZoneSpatialIndex();
        var here = new EntityHandle(1, 1);
        var elsewhere = new EntityHandle(2, 1);
        index.Add(here, Place(5, 5), collidable: false);
        index.Add(elsewhere, Place(5, 5, OtherMap), collidable: false);

        var results = new List<EntityHandle>();
        index.QueryAabb(Map, new TileRect(0, 0, 10, 10), results);
        Assert.Equal([here], results.ToArray());

        index.QueryAabb(OtherMap, new TileRect(0, 0, 10, 10), results);
        Assert.Equal([elsewhere], results.ToArray());

        index.QueryAabb(new TileRect(0, 0, 10, 10), results);
        Assert.Equal([here, elsewhere], results.ToArray());
    }

    /// <summary>A map-scoped radius query excludes an adjacent map that shares the centre tile.</summary>
    [Fact]
    public void QueryRadius_by_map_excludes_an_adjacent_map()
    {
        var index = new ZoneSpatialIndex();
        var here = new EntityHandle(1, 1);
        var elsewhere = new EntityHandle(2, 1);
        index.Add(here, Place(5, 5), collidable: false);
        index.Add(elsewhere, Place(6, 5, OtherMap), collidable: false);

        var results = new List<EntityHandle>();
        index.QueryRadius(Map, new TilePosition(5, 5), 2, results);
        Assert.Equal([here], results.ToArray());

        index.QueryRadius(OtherMap, new TilePosition(5, 5), 2, results);
        Assert.Equal([elsewhere], results.ToArray());

        index.QueryRadius(new TilePosition(5, 5), 2, results);
        Assert.Equal([here, elsewhere], results.ToArray());
    }

    /// <summary>A map-scoped query for an empty map returns nothing and replaces the result list.</summary>
    [Fact]
    public void Map_scoped_queries_return_nothing_for_a_map_without_entities()
    {
        var index = new ZoneSpatialIndex();
        index.Add(new EntityHandle(1, 1), Place(5, 5), collidable: false);
        var results = new List<EntityHandle> { new(99, 9) };

        Assert.Empty(index.QueryChunk(OtherMap, new ChunkCoord(0, 0)).ToArray());

        index.QueryAabb(OtherMap, new TileRect(0, 0, 10, 10), results);
        Assert.Empty(results);

        results.Add(new EntityHandle(99, 9));
        index.QueryRadius(OtherMap, new TilePosition(5, 5), 3, results);
        Assert.Empty(results);

        index.QueryAabb(Map, TileRect.Zero, results);
        Assert.Empty(results);
    }

    /// <summary>A leaked occupancy that points at no indexed entity is caught by Validate.</summary>
    [Fact]
    public void Validate_catches_orphaned_occupancy()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();

        // No public call can produce an orphan once release and claim are symmetric, so the state is
        // injected through the private map. The sweep exists precisely to catch the class of bug that
        // used to leak it, and it has to be shown to fire on one.
        InsertOccupancy(index, Map, new TilePosition(1, 1), new EntityHandle(9, 1));

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));
    }

    /// <summary>An occupancy key that disagrees with the indexed tile of its handle is caught by Validate.</summary>
    [Fact]
    public void Validate_catches_occupancy_at_the_wrong_tile()
    {
        var world = NewWorld();
        var index = new ZoneSpatialIndex();
        var handle = Spawn(world, 4, 4);
        index.Add(handle, world.Read<Position>(handle), collidable: true);

        InsertOccupancy(index, Map, new TilePosition(7, 7), handle);

        Assert.Throws<InvalidOperationException>(() => index.Validate(world));
    }

    /// <summary>Injects an occupancy entry that no public call can create.</summary>
    /// <param name="index">The index to corrupt.</param>
    /// <param name="map">The map of the injected key.</param>
    /// <param name="tile">The tile of the injected key.</param>
    /// <param name="handle">The handle the injected key resolves to.</param>
    private static void InsertOccupancy(ZoneSpatialIndex index, MapId map, TilePosition tile, EntityHandle handle)
    {
        var field = typeof(ZoneSpatialIndex).GetField(
            "_occupancy",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);

        var occupancy = (System.Collections.IDictionary)field.GetValue(index)!;
        var keyType = field.FieldType.GetGenericArguments()[0];
        var constructor = keyType
            .GetConstructors(System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic)
            .Single();
        var key = constructor.Invoke([map, tile]);

        occupancy.Add(key, handle);
    }

    /// <summary>Two indexes built in different insertion orders answer queries identically.</summary>
    [Fact]
    public void Queries_are_deterministic_across_insertion_orders()
    {
        var handles = new EntityHandle[12];
        for (var i = 0; i < handles.Length; i++)
        {
            handles[i] = new EntityHandle((uint)(i + 1), 1);
        }

        var forward = new ZoneSpatialIndex();
        var backward = new ZoneSpatialIndex();
        for (var i = 0; i < handles.Length; i++)
        {
            var tile = new TilePosition((i * 7) - 20, (i * 3) - 10);
            forward.Add(handles[i], new Position(Map, tile, WorldPosition.FromTile(tile), Direction.None), i % 2 == 0);
            var last = handles.Length - 1 - i;
            var lastTile = new TilePosition((last * 7) - 20, (last * 3) - 10);
            backward.Add(
                handles[last],
                new Position(Map, lastTile, WorldPosition.FromTile(lastTile), Direction.None),
                last % 2 == 0);
        }

        var forwardResults = new List<EntityHandle>();
        var backwardResults = new List<EntityHandle>();
        forward.QueryAabb(new TileRect(-25, -15, 50, 40), forwardResults);
        backward.QueryAabb(new TileRect(-25, -15, 50, 40), backwardResults);

        Assert.Equal(forwardResults.ToArray(), backwardResults.ToArray());

        forward.QueryRadius(new TilePosition(-4, -4), 6, forwardResults);
        backward.QueryRadius(new TilePosition(-4, -4), 6, backwardResults);

        Assert.Equal(forwardResults.ToArray(), backwardResults.ToArray());
        Assert.Equal(
            forward.QueryChunk(new ChunkCoord(-1, -1)).ToArray(),
            backward.QueryChunk(new ChunkCoord(-1, -1)).ToArray());
    }
}
