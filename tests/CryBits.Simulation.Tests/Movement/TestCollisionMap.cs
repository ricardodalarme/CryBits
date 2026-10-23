using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Movement.Collision;

namespace CryBits.Simulation.Tests.Motion;

/// <summary>
/// An in-memory collision view used by the kernel tests: a rectangular map with an explicit blocked
/// set, an optional warp table, and an optional dynamic occupancy hook.
/// </summary>
internal sealed class TestCollisionMap : IMapCollision
{
    /// <summary>The map identity returned by every query that matches <see cref="MapId"/>.</summary>
    public MapId MapId { get; init; } = new(Guid.Parse("11111111-2222-3333-4444-555555555555"));

    /// <summary>The tile bounds of the test map.</summary>
    public TileRect Bounds { get; init; } = new(-100, -100, 200, 200);

    /// <summary>The statically blocked tiles.</summary>
    public HashSet<TilePosition> BlockedTiles { get; } = [];

    /// <summary>The authored warps keyed by source tile.</summary>
    public Dictionary<TilePosition, WarpTarget> Warps { get; } = [];

    /// <summary>The optional dynamic occupancy hook.</summary>
    public Func<MapId, TilePosition, EntityHandle, bool>? Occupancy { get; set; }

    /// <inheritdoc />
    public bool IsInBounds(MapId map, TilePosition tile) =>
        map == MapId && Bounds.Contains(tile);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile) =>
        IsBlocked(map, tile, EntityHandle.None);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore)
    {
        if (!IsInBounds(map, tile))
        {
            return true;
        }

        if (BlockedTiles.Contains(tile))
        {
            return true;
        }

        return Occupancy is not null && Occupancy(map, tile, ignore);
    }

    /// <inheritdoc />
    public WarpTarget? GetWarp(MapId map, TilePosition tile) =>
        map == MapId && Warps.TryGetValue(tile, out var warp) ? warp : null;

    /// <summary>Creates a collision view from a bounds rectangle and blocked tiles.</summary>
    /// <param name="bounds">The map bounds.</param>
    /// <param name="blocked">The statically blocked tiles.</param>
    /// <returns>The collision view.</returns>
    public static TestCollisionMap Create(TileRect bounds, params TilePosition[] blocked)
    {
        var map = new TestCollisionMap { Bounds = bounds };
        foreach (var tile in blocked)
        {
            map.BlockedTiles.Add(tile);
        }

        return map;
    }
}
