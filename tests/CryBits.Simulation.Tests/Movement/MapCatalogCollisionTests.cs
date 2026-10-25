using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Movement.Collision;
using CryBits.Simulation.Movement.Steps;
using MovementComponent = CryBits.Simulation.Contracts.Components.Movement;

namespace CryBits.Simulation.Tests.Motion;

/// <summary>Verifies the published-content collision adapter.</summary>
public sealed class MapCatalogCollisionTests
{
    /// <summary>Bounds come from the map definition, and unknown maps are out of bounds.</summary>
    [Fact]
    public void Bounds_come_from_the_map_definition()
    {
        var collision = new MapCatalogCollision(TestMapCatalog.Create(new TileRect(-2, -2, 4, 4)));

        Assert.True(collision.IsInBounds(TestMapCatalog.MapId, new TilePosition(-2, -2)));
        Assert.True(collision.IsInBounds(TestMapCatalog.MapId, new TilePosition(1, 1)));
        Assert.False(collision.IsInBounds(TestMapCatalog.MapId, new TilePosition(2, 1)));
        Assert.False(collision.IsInBounds(TestMapCatalog.MapId, new TilePosition(-3, -2)));
        Assert.False(collision.IsInBounds(TestMapCatalog.OtherMapId, new TilePosition(0, 0)));

        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(0, 0)));
        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(2, 1)));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(0, 0), EntityHandle.None));
        Assert.True(collision.IsBlocked(TestMapCatalog.OtherMapId, new TilePosition(0, 0)));
    }

    /// <summary>Collision mask bits block movement.</summary>
    [Fact]
    public void Collision_mask_bits_block_movement()
    {
        var blocked = new TilePosition(1, 2);
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(new TileRect(0, 0, 4, 4), tile => tile == blocked));

        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, blocked));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(2, 2)));
    }

    /// <summary>An authored blocked attribute blocks movement even without a mask bit.</summary>
    [Fact]
    public void Authored_blocked_attributes_block_movement()
    {
        var blocked = new TilePosition(3, 0);
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(
                new TileRect(0, 0, 4, 4),
                attributes: tile => tile == blocked ? new TileAttribute { Blocked = true } : null));

        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, blocked));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(3, 1)));
    }

    /// <summary>A tile in bounds whose chunk is not published is blocked.</summary>
    [Fact]
    public void Missing_chunks_are_blocked()
    {
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(
                new TileRect(0, 0, 64, 64),
                publishChunk: coord => coord == new ChunkCoord(0, 0)));

        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(1, 1)));
        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(40, 40)));
        Assert.True(collision.IsInBounds(TestMapCatalog.MapId, new TilePosition(40, 40)));
    }

    /// <summary>An authored ground tile outside the palette is blocked; a valid index is walkable.</summary>
    [Fact]
    public void Palette_bounds_guard_authored_ground_tiles()
    {
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(
                new TileRect(0, 0, 4, 4),
                groundAsset: tile => tile == new TilePosition(1, 1) ? (ushort)0 : (ushort)7,
                paletteLength: 1));

        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(1, 1)));
        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(2, 1)));
    }

    /// <summary>Dynamic occupancy blocks only entities other than the ignored one.</summary>
    [Fact]
    public void Dynamic_occupancy_respects_the_ignored_entity()
    {
        var occupant = new TilePosition(2, 2);
        var actor = new EntityHandle(7, 1);
        var other = new EntityHandle(8, 1);

        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(new TileRect(0, 0, 4, 4)),
            (map, tile, ignore) => tile == occupant && ignore != actor && map == TestMapCatalog.MapId);

        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, occupant));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, occupant, actor));
        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, occupant, other));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, new TilePosition(2, 1), other));
    }

    /// <summary>The interface form of dynamic occupancy behaves like the delegate form.</summary>
    [Fact]
    public void Interface_occupancy_is_honoured()
    {
        var occupant = new TilePosition(0, 3);
        var actor = new EntityHandle(2, 0);
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(new TileRect(0, 0, 4, 4)),
            new FixedOccupancy(occupant, actor));

        Assert.True(collision.IsBlocked(TestMapCatalog.MapId, occupant));
        Assert.False(collision.IsBlocked(TestMapCatalog.MapId, occupant, actor));
    }

    /// <summary>Warps are read from the authored per-tile mirror only inside published bounds.</summary>
    [Fact]
    public void Warps_come_from_the_authored_tile_attribute()
    {
        var warpTile = new TilePosition(2, 0);
        var warp = new WarpTarget(TestMapCatalog.OtherMapId, new TilePosition(9, 9), Direction.Left);
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(
                new TileRect(0, 0, 4, 4),
                attributes: tile => tile == warpTile ? new TileAttribute { Warp = warp } : null));

        Assert.Equal(warp, collision.GetWarp(TestMapCatalog.MapId, warpTile));
        Assert.Null(collision.GetWarp(TestMapCatalog.MapId, new TilePosition(1, 0)));
        Assert.Null(collision.GetWarp(TestMapCatalog.MapId, new TilePosition(9, 9)));
        Assert.Null(collision.GetWarp(TestMapCatalog.OtherMapId, warpTile));
    }

    /// <summary>The kernel honours a blocked destination reported by the adapter.</summary>
    [Fact]
    public void The_kernel_rejects_a_destination_blocked_by_content()
    {
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(new TileRect(0, 0, 4, 4), tile => tile == new TilePosition(2, 1)));
        var rules = new MovementRules(64, 128, 3, 2);
        var position = new Position(
            TestMapCatalog.MapId,
            new TilePosition(1, 1),
            new TilePosition(1, 1).ToWorldCenter(),
            Direction.Up);

        var result = MovementKernel.Start(
            position,
            default(MovementComponent),
            Direction.Right,
            MovementMode.Walk,
            collision,
            rules);

        Assert.False(result.Started);
        Assert.Equal(MovementStartFailure.Blocked, result.Reason);
    }

    /// <summary>Queries do not allocate once the JIT has warmed up.</summary>
    [Fact]
    public void IsBlocked_does_not_allocate()
    {
        var collision = new MapCatalogCollision(
            TestMapCatalog.Create(new TileRect(0, 0, 64, 64), tile => tile.X % 5 == 0));
        var tile = new TilePosition(1, 1);

        // Warm through tiered compilation and lazy statics before measuring.
        for (var i = 0; i < 1_000; i++)
        {
            _ = collision.IsBlocked(TestMapCatalog.MapId, tile, EntityHandle.None);
        }

        // Tiered JIT can allocate on the measuring thread at promotion boundaries. Two windows with
        // the minimum keeps the per-call churn assertion while excluding that one-time cost.
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 10_000; i++)
            {
                _ = collision.IsBlocked(TestMapCatalog.MapId, tile, EntityHandle.None);
            }

            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(allocated < 1024, $"IsBlocked allocated {allocated} bytes.");
    }

    /// <summary>A fixed occupancy view for one tile and one ignored entity.</summary>
    private sealed class FixedOccupancy(TilePosition occupant, EntityHandle ignored) : ITileOccupancy
    {
        /// <inheritdoc />
        public bool IsOccupied(MapId map, TilePosition tile, EntityHandle ignore) =>
            map == TestMapCatalog.MapId && tile == occupant && ignore != ignored;
    }
}
