using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Contracts.Movement.Collision;

/// <summary>
/// Adapts published <see cref="MapCatalog"/> content to <see cref="IMapCollision"/>.
/// </summary>
/// <remarks>
/// <para>
/// Static walkability is the union of four checks: the tile must be inside the map bounds, its chunk
/// must be published, its collision bit must be clear, and its authored attribute must not be
/// <see cref="TileAttribute.Blocked"/>. An authored ground tile must also address the map asset
/// palette, so stale or corrupt content cannot become a walkable hole. A missing map, chunk, or tile
/// is blocked rather than assumed walkable.
/// </para>
/// <para>
/// The adapter holds an immutable catalog and performs no I/O. Every query is allocation free and
/// safe to call from the tick thread; the catalog may be shared across threads.
/// </para>
/// </remarks>
public sealed class MapCatalogCollision : IMapCollision
{
    private readonly bool _groundOnly;

    /// <summary>Creates a collision view over a published map catalog.</summary>
    /// <param name="maps">The immutable map catalog.</param>
    /// <param name="groundOnly">Whether stairs block too, for those who never leave the ground.</param>
    public MapCatalogCollision(MapCatalog maps, bool groundOnly = false)
    {
        _groundOnly = groundOnly;
        ArgumentNullException.ThrowIfNull(maps);
        Maps = maps;
    }

    /// <summary>The published map catalog this view reads.</summary>
    public MapCatalog Maps { get; }

    /// <inheritdoc />
    public bool IsInBounds(MapId map, TilePosition tile) =>
        Maps.TryGet(map, out var content) && content.Definition.Contains(tile);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile) => IsBlocked(map, tile, EntityHandle.None);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore)
    {
        if (!Maps.TryGet(map, out var content))
        {
            return true;
        }

        if (!content.Definition.Contains(tile))
        {
            return true;
        }

        var coord = ChunkCoord.FromTile(tile);
        if (!content.TryGetChunk(coord, out var chunk))
        {
            return true;
        }

        var localX = TileGeometry.LocalX(tile);
        var localY = TileGeometry.LocalY(tile);

        if (chunk.Collision.IsBlocked(localX, localY))
        {
            return true;
        }

        var localIndex = TileGeometry.LocalIndex(localX, localY);

        if (
            chunk.Attributes.Count != 0
            && chunk.TryGetAttribute(localIndex, out var attribute)
            && (attribute.Blocked || (_groundOnly && attribute.Stairs))
        )
        {
            return true;
        }

        foreach (var (_, layer) in chunk.Tiles)
        {
            if (!content.Definition.IsValidAssetIndex(layer.AssetIndex[localIndex]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a tile carries a bridge or stairs.</summary>
    public FloorTiles FloorsAt(MapId map, TilePosition tile) => Floors.At(Maps, map, tile);

    /// <inheritdoc />
    public WarpTarget? GetWarp(MapId map, TilePosition tile)
    {
        if (!Maps.TryGet(map, out var content))
        {
            return null;
        }

        if (!content.Definition.Contains(tile))
        {
            return null;
        }

        if (!content.TryGetChunk(ChunkCoord.FromTile(tile), out var chunk))
        {
            return null;
        }

        if (chunk.Attributes.Count == 0)
        {
            return null;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(tile), out var attribute) ? attribute.Warp : null;
    }
}
