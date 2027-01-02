using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Map;

/// <summary>
/// Builds and caches the static draw lists of every map chunk.
/// </summary>
/// <remarks>
/// <para>
/// A chunk is a 32x32 block of tiles and never animates as a whole, so its draw list is built once per
/// <c>(map, revision, chunk, chunk hash, layer list)</c> and reused for every frame. The builder is the only place
/// that turns authored tile data into sprites: map layers, tile source rectangles, flips,
/// and world-unit destinations.
/// </para>
/// <para>
/// The cache is safe to share between a render thread and an editor thread. A hit returns the very
/// same immutable instance, which is what makes the hit test meaningful and what lets a reader keep
/// the list while a publisher invalidates a different chunk.
/// </para>
/// <para>
/// Invalidation is explicit: <see cref="Invalidate"/> drops one chunk or one map after an edit, and
/// <see cref="Activate"/> drops everything from a previous content revision. Activating also happens
/// lazily when a caller asks for a chunk built from a different revision. Invalidation is a memory
/// optimization, not a correctness requirement: the payload hash is part of the cache key, so an edit
/// that changes the chunk bytes misses the cache even when it keeps the same revision and coordinate.
/// </para>
/// <para>
/// A tile whose palette entry is <see cref="AssetId.Empty"/>, or whose asset is absent from the
/// catalog, contributes no sprite. That is how an unauthored tile inside a complete 32x32 layer is
/// represented: the layer addresses every cell, and the empty palette slot means "nothing here".
/// </para>
/// </remarks>
public sealed class MapSceneBuilder
{
    /// <summary>The tile size of a game that does not choose one.</summary>
    /// <remarks>
    /// One tile cell of <see cref="TileSize"/> pixels covers one <see cref="WorldUnits.PerTile"/>
    /// world-unit tile edge.
    /// </remarks>
    public const int TilePixels = 32;

    /// <summary>How many world units one art pixel covers at the default zoom.</summary>
    public const int WorldUnitsPerPixel = WorldUnits.PerTile / TilePixels;

    private readonly AssetCatalog _assets;
    private readonly Dictionary<MapChunkKey, MapChunkDrawList> _cache = [];
    private readonly Lock _gate = new();

    private ContentRevision _revision = ContentRevision.Empty;
    private long _hits;
    private long _misses;

    /// <summary>Creates a builder over the assets of the active content revision.</summary>
    /// <param name="assets">The asset catalog used to reject tiles whose asset is not renderable.</param>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> is <see langword="null"/>.</exception>
    public MapSceneBuilder(AssetCatalog assets)
        : this(assets, TilePixels) { }

    /// <summary>Creates a builder for a game with its own tile size.</summary>
    /// <param name="assets">The asset catalog used to reject tiles whose asset is not renderable.</param>
    /// <param name="tileSize">The edge of one tile in art pixels, from the game rules.</param>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> is <see langword="null"/>.</exception>
    public MapSceneBuilder(AssetCatalog assets, int tileSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);
        TileSize = tileSize;
        ArgumentNullException.ThrowIfNull(assets);

        _assets = assets;
    }

    /// <summary>The edge of one tile in art pixels.</summary>
    public int TileSize { get; }

    /// <summary>How many world units a length in art pixels covers.</summary>
    public int ToWorldUnits(int pixels) => (int)((long)pixels * WorldUnits.PerTile / TileSize);

    /// <summary>The number of chunk lists served from the cache.</summary>
    public long Hits
    {
        get
        {
            lock (_gate)
            {
                return _hits;
            }
        }
    }

    /// <summary>The number of chunk lists that had to be built.</summary>
    public long Misses
    {
        get
        {
            lock (_gate)
            {
                return _misses;
            }
        }
    }

    /// <summary>The number of chunk lists currently cached.</summary>
    public int CachedChunkCount
    {
        get
        {
            lock (_gate)
            {
                return _cache.Count;
            }
        }
    }

    /// <summary>The content revision the cache currently belongs to.</summary>
    public ContentRevision Revision
    {
        get
        {
            lock (_gate)
            {
                return _revision;
            }
        }
    }

    /// <summary>Gets the draw lists of one chunk, building them on the first request.</summary>
    /// <param name="map">The published map.</param>
    /// <param name="revision">The content revision the map was published in.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <returns>The immutable chunk draw lists.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is <see langword="null"/>.</exception>
    /// <exception cref="KeyNotFoundException">The map has no payload for the coordinate.</exception>
    public MapChunkDrawList GetChunk(MapContent map, ContentRevision revision, ChunkCoord coord)
    {
        ArgumentNullException.ThrowIfNull(map);

        var chunk = map.GetChunk(coord);
        var key = new MapChunkKey(map.Definition.Id, revision, coord, chunk.Hash, map.Definition.Layers);
        lock (_gate)
        {
            if (_revision != revision)
            {
                PruneOtherRevisions(revision);
                _revision = revision;
            }

            if (_cache.TryGetValue(key, out var cached))
            {
                _hits++;
                return cached;
            }

            _misses++;
            var built = Build(map, key, chunk);
            PruneSuperseded(key);
            _cache[key] = built;
            return built;
        }
    }

    /// <summary>Drops every chunk list built from a previous content revision.</summary>
    /// <param name="revision">The revision the renderer is switching to.</param>
    public void Activate(ContentRevision revision)
    {
        lock (_gate)
        {
            if (_revision == revision)
            {
                return;
            }

            PruneOtherRevisions(revision);
            _revision = revision;
        }
    }

    /// <summary>Drops one chunk, or every chunk of a map, after an edit.</summary>
    /// <param name="map">The map that changed.</param>
    /// <param name="coord">The changed chunk, or <see langword="null"/> to drop the whole map.</param>
    /// <returns>The number of cached lists that were dropped.</returns>
    public int Invalidate(MapId map, ChunkCoord? coord = null)
    {
        lock (_gate)
        {
            var dropped = 0;
            foreach (var key in _cache.Keys.ToArray())
            {
                if (key.Map == map && (coord is null || key.Coord == coord))
                {
                    _cache.Remove(key);
                    dropped++;
                }
            }

            return dropped;
        }
    }

    /// <summary>Drops every cached chunk list.</summary>
    /// <returns>The number of cached lists that were dropped.</returns>
    public int Clear()
    {
        lock (_gate)
        {
            var dropped = _cache.Count;
            _cache.Clear();
            _revision = ContentRevision.Empty;
            return dropped;
        }
    }

    /// <summary>Builds the draw lists of one chunk outside the cache.</summary>
    /// <param name="map">The published map.</param>
    /// <param name="key">The cache identity of the chunk.</param>
    /// <param name="chunk">The chunk payload the key was computed from.</param>
    /// <returns>The immutable chunk draw lists.</returns>
    private MapChunkDrawList Build(MapContent map, MapChunkKey key, MapChunk chunk)
    {
        var layers = ImmutableArray.CreateBuilder<MapLayerDrawList>(map.Definition.Layers.Length);
        var ground = SceneLayers.Ground;
        var fringe = SceneLayers.Fringe;
        foreach (var layer in map.Definition.DrawOrder())
        {
            var renderLayer = layer.Kind == MapLayerKind.Ground ? ground++ : fringe++;
            var tiles = BuildLayer(map, key, chunk.Layer(layer.Id), renderLayer, out var still, out var animated);
            layers.Add(
                new MapLayerDrawList(layer.Id, layer.Kind, renderLayer, tiles)
                {
                    StaticTiles = animated.Count == 0 ? tiles : still,
                    AnimatedTiles = [.. animated],
                }
            );
        }

        return new MapChunkDrawList(key, layers.ToImmutable());
    }

    /// <summary>Builds one tile layer of a chunk.</summary>
    /// <param name="map">The published map that owns the palette.</param>
    /// <param name="key">The cache identity of the chunk.</param>
    /// <param name="layer">The authored tile layer.</param>
    /// <param name="renderLayer">The render layer the tiles belong to.</param>
    /// <param name="staticList">The list without animated tiles.</param>
    /// <param name="animated">The animated tile templates separated from the static list.</param>
    /// <returns>The immutable layer draw list including animated tile base frames.</returns>
    private DrawList BuildLayer(
        MapContent map,
        MapChunkKey key,
        TileLayer layer,
        int renderLayer,
        out DrawList staticList,
        out List<AnimatedTileTemplate> animated
    )
    {
        animated = [];
        if (layer.IsEmpty)
        {
            staticList = DrawList.Empty;
            return DrawList.Empty;
        }

        var palette = map.Definition.AssetPalette;
        var tiles = key.Coord.ToTileRect();
        var builder = new DrawListBuilder();
        var staticBuilder = new DrawListBuilder();

        for (var index = 0; index < TileLayer.Length; index++)
        {
            var assetIndex = layer.AssetIndex[index];
            if (assetIndex >= palette.Length)
            {
                continue;
            }

            var asset = palette[assetIndex];
            if (asset.IsEmpty || !_assets.TryGet(asset, out var descriptor))
            {
                continue;
            }

            var flags = layer.Flags[index];
            var localX = index % ChunkCoord.SizeInTiles;
            var localY = index / ChunkCoord.SizeInTiles;
            var worldX = checked((tiles.X + localX) * WorldUnits.PerTile);
            var worldY = checked((tiles.Y + localY) * WorldUnits.PerTile);
            var destination = RectF.FromWorld(worldX, worldY, WorldUnits.PerTile, WorldUnits.PerTile);

            var command = new DrawSprite(
                asset,
                destination,
                new RectF(layer.SourceX[index], layer.SourceY[index], TileSize, TileSize),
                renderLayer,
                worldY,
                Rgba.White,
                FlipOf(flags)
            );

            builder.Add(command);
            if ((flags & TileFlags.Animated) != 0 && !descriptor.Frames.IsDefaultOrEmpty)
            {
                animated.Add(new AnimatedTileTemplate(asset, destination, renderLayer, worldY, command.Flip));
            }
            else
            {
                staticBuilder.Add(command);
            }
        }

        staticList = staticBuilder.Build();
        return builder.Build();
    }

    /// <summary>Maps the authored tile flags to a sprite flip.</summary>
    /// <param name="flags">The authored tile flags.</param>
    /// <returns>The mirroring a backend applies.</returns>
    private static SpriteFlip FlipOf(TileFlags flags)
    {
        var flip = SpriteFlip.None;
        if ((flags & TileFlags.FlipX) != 0)
        {
            flip |= SpriteFlip.Horizontal;
        }

        if ((flags & TileFlags.FlipY) != 0)
        {
            flip |= SpriteFlip.Vertical;
        }

        return flip;
    }

    /// <summary>Drops older builds of the same chunk so an edited chunk keeps one cache entry.</summary>
    /// <param name="key">The key about to be inserted.</param>
    private void PruneSuperseded(MapChunkKey key)
    {
        foreach (var existing in _cache.Keys.ToArray())
        {
            if (
                existing.Map == key.Map
                && existing.Revision == key.Revision
                && existing.Coord == key.Coord
                && existing != key
            )
            {
                _cache.Remove(existing);
            }
        }
    }

    /// <summary>Prunes entries that belong to a revision other than the active one.</summary>
    /// <param name="revision">The revision to keep.</param>
    private void PruneOtherRevisions(ContentRevision revision)
    {
        foreach (var key in _cache.Keys.ToArray())
        {
            if (key.Revision != revision)
            {
                _cache.Remove(key);
            }
        }
    }
}
