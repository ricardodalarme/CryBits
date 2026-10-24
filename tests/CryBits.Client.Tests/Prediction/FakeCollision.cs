using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Movement.Collision;

namespace CryBits.Client.Tests.Prediction;

/// <summary>A small deterministic collision view: a bounded open map with optional walls.</summary>
internal sealed class FakeCollision : IMapCollision
{
    private readonly HashSet<TilePosition> _blocked = [];

    public FakeCollision(int width = 64, int height = 64)
    {
        Width = width;
        Height = height;
    }

    public int Width { get; }

    public int Height { get; }

    public void Block(TilePosition tile) => _blocked.Add(tile);

    public bool IsInBounds(MapId map, TilePosition tile)
    {
        _ = map;
        return tile.X >= 0 && tile.Y >= 0 && tile.X < Width && tile.Y < Height;
    }

    public bool IsBlocked(MapId map, TilePosition tile) => IsBlocked(map, tile, EntityHandle.None);

    public bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore)
    {
        _ = map;
        _ = ignore;
        return _blocked.Contains(tile);
    }

    public WarpTarget? GetWarp(MapId map, TilePosition tile)
    {
        _ = map;
        _ = tile;
        return null;
    }
}
