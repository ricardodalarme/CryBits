using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Movement.Collision;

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
/// Dynamic occupancy is optional and is supplied either as an <see cref="ITileOccupancy"/> or as a
/// delegate. It is only consulted after the static checks accept the tile, so a zone never has to
/// answer for out-of-bounds or unauthored coordinates.
/// </para>
/// <para>
/// The adapter holds an immutable catalog and performs no I/O. Every query is allocation free and
/// safe to call from the tick thread; the catalog may be shared across threads.
/// </para>
/// </remarks>
public sealed class MapCatalogCollision : IMapCollision
{
    private readonly MapCatalog _maps;
    private readonly ITileOccupancy? _occupancy;

    /// <summary>Creates a collision view over a published map catalog.</summary>
    /// <param name="maps">The immutable map catalog.</param>
    /// <param name="occupancy">The dynamic occupancy view, or <see langword="null"/> for static-only collision.</param>
    /// <exception cref="ArgumentNullException"><paramref name="maps"/> is <see langword="null"/>.</exception>
    public MapCatalogCollision(MapCatalog maps, ITileOccupancy? occupancy = null)
    {
        ArgumentNullException.ThrowIfNull(maps);
        _maps = maps;
        _occupancy = occupancy;
    }

    /// <summary>Creates a collision view whose dynamic occupancy is a delegate.</summary>
    /// <param name="maps">The immutable map catalog.</param>
    /// <param name="occupancy">
    /// The occupancy predicate. It receives the map, the tile, and the entity to ignore, and returns
    /// <see langword="true"/> when another entity occupies the tile.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="maps"/> or <paramref name="occupancy"/> is <see langword="null"/>.
    /// </exception>
    /// <remarks>
    /// The delegate is captured once at construction, so the adapter itself stays allocation free on
    /// the query path. Calling a delegate does not allocate; a closure created by the caller might.
    /// </remarks>
    public MapCatalogCollision(
        MapCatalog maps,
        Func<MapId, TilePosition, EntityHandle, bool> occupancy)
        : this(maps, new DelegateOccupancy(occupancy))
    {
    }

    /// <summary>The published map catalog this view reads.</summary>
    public MapCatalog Maps => _maps;

    /// <inheritdoc />
    public bool IsInBounds(MapId map, TilePosition tile) =>
        _maps.TryGet(map, out var content) && content.Definition.Contains(tile);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile) =>
        IsBlocked(map, tile, EntityHandle.None);

    /// <inheritdoc />
    public bool IsBlocked(MapId map, TilePosition tile, EntityHandle ignore)
    {
        if (!_maps.TryGet(map, out var content))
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

        if (chunk.Attributes.Count != 0
            && chunk.TryGetAttribute(localIndex, out var attribute)
            && attribute.Blocked)
        {
            return true;
        }

        if (!chunk.Ground.IsEmpty
            && !content.Definition.IsValidAssetIndex(chunk.Ground.AssetIndex[localIndex]))
        {
            return true;
        }

        return _occupancy is not null && _occupancy.IsOccupied(map, tile, ignore);
    }

    /// <inheritdoc />
    public WarpTarget? GetWarp(MapId map, TilePosition tile)
    {
        if (!_maps.TryGet(map, out var content))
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

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(tile), out var attribute)
            ? attribute.Warp
            : null;
    }

    /// <summary>Adapts a delegate to <see cref="ITileOccupancy"/> without per-query allocation.</summary>
    private sealed class DelegateOccupancy : ITileOccupancy
    {
        private readonly Func<MapId, TilePosition, EntityHandle, bool> _occupancy;

        /// <summary>Creates the adapter.</summary>
        /// <param name="occupancy">The occupancy predicate.</param>
        /// <exception cref="ArgumentNullException"><paramref name="occupancy"/> is <see langword="null"/>.</exception>
        public DelegateOccupancy(Func<MapId, TilePosition, EntityHandle, bool> occupancy)
        {
            ArgumentNullException.ThrowIfNull(occupancy);
            _occupancy = occupancy;
        }

        /// <inheritdoc />
        public bool IsOccupied(MapId map, TilePosition tile, EntityHandle ignore) =>
            _occupancy(map, tile, ignore);
    }
}
