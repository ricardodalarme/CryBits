using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Simulation.Tests.Movement;

/// <summary>Builds published map content for the movement and pathfinding tests.</summary>
internal static class TestMapCatalog
{
    /// <summary>The primary map identity.</summary>
    public static readonly MapId MapId = new(Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));

    /// <summary>A second map identity used as a warp destination.</summary>
    public static readonly MapId OtherMapId = new(Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff"));

    /// <summary>The zone identity.</summary>
    public static readonly ZoneId ZoneId = new(Guid.Parse("cccccccc-dddd-eeee-ffff-000000000000"));

    /// <summary>The palette asset identity.</summary>
    public static readonly AssetId AssetId = new(Guid.Parse("dddddddd-eeee-ffff-0000-111111111111"));

    /// <summary>Creates a single-map catalog with optional blocking, attributes, and ground tiles.</summary>
    /// <param name="bounds">The tile bounds of the map.</param>
    /// <param name="blocked">The predicate that marks collision-mask bits, or <see langword="null"/>.</param>
    /// <param name="attributes">The predicate that authors a tile attribute, or <see langword="null"/>.</param>
    /// <param name="groundAsset">
    /// The predicate that authors a ground palette index for every tile of a chunk, or
    /// <see langword="null"/> to leave the ground layer empty.
    /// </param>
    /// <param name="paletteLength">The number of entries in the map asset palette.</param>
    /// <param name="publishChunk">
    /// The predicate that selects published chunks, or <see langword="null"/> to publish every chunk
    /// that intersects <paramref name="bounds"/>.
    /// </param>
    /// <returns>A catalog holding one map.</returns>
    public static MapCatalog Create(
        TileRect bounds,
        Func<TilePosition, bool>? blocked = null,
        Func<TilePosition, TileAttribute?>? attributes = null,
        Func<TilePosition, ushort>? groundAsset = null,
        int paletteLength = 1,
        Func<ChunkCoord, bool>? publishChunk = null
    )
    {
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var manifest = new List<ChunkEntry>();
        var min = ChunkCoord.FromTile(new TilePosition(bounds.X, bounds.Y));
        var max = ChunkCoord.FromTile(new TilePosition(bounds.Right - 1, bounds.Bottom - 1));

        for (var chunkY = min.Y; chunkY <= max.Y; chunkY++)
        {
            for (var chunkX = min.X; chunkX <= max.X; chunkX++)
            {
                var coord = new ChunkCoord(chunkX, chunkY);
                if (publishChunk is not null && !publishChunk(coord))
                {
                    continue;
                }

                var chunk = CreateChunk(coord, blocked, attributes, groundAsset);
                chunks.Add(coord, chunk);
                manifest.Add(new ChunkEntry(coord, chunk.Hash));
            }
        }

        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = MapId,
            Zone = ZoneId,
            Name = new LocalizationKey("map.test.name"),
            Bounds = bounds,
            Environment = MapEnvironment.Default,
            AssetPalette = [.. Enumerable.Repeat(AssetId, paletteLength)],
            Chunks = new ChunkIndex(manifest),
            Revision = 1,
        };

        return new MapCatalog([new MapContent(definition, chunks.ToImmutable())]);
    }

    /// <summary>Creates one fully specified chunk.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="blocked">The collision-mask predicate, or <see langword="null"/>.</param>
    /// <param name="attributes">The attribute predicate, or <see langword="null"/>.</param>
    /// <param name="groundAsset">The ground palette predicate, or <see langword="null"/>.</param>
    /// <returns>The chunk payload.</returns>
    private static MapChunk CreateChunk(
        ChunkCoord coord,
        Func<TilePosition, bool>? blocked,
        Func<TilePosition, TileAttribute?>? attributes,
        Func<TilePosition, ushort>? groundAsset
    )
    {
        var collision = CollisionMask.Empty;
        var authored = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        var ground = groundAsset is null ? null : new ushort[TileLayer.Length];
        var sourceX = groundAsset is null ? null : new ushort[TileLayer.Length];
        var sourceY = groundAsset is null ? null : new ushort[TileLayer.Length];
        var flags = groundAsset is null ? null : new TileFlags[TileLayer.Length];

        for (var localY = 0; localY < TileGeometry.ChunkSizeInTiles; localY++)
        {
            for (var localX = 0; localX < TileGeometry.ChunkSizeInTiles; localX++)
            {
                var tile = TileGeometry.GlobalTile(coord, localX, localY);
                var localIndex = TileGeometry.LocalIndex(localX, localY);

                if (blocked is not null && blocked(tile))
                {
                    collision = collision.WithBlocked(localX, localY, true);
                }

                var attribute = attributes?.Invoke(tile);
                if (attribute is not null)
                {
                    authored.Add(localIndex, attribute);
                }

                if (groundAsset is not null)
                {
                    ground![localIndex] = groundAsset(tile);
                }
            }
        }

        var groundLayer = groundAsset is null
            ? TileLayer.Empty
            : new TileLayer(
                ImmutableArray.Create(ground!),
                ImmutableArray.Create(sourceX!),
                ImmutableArray.Create(sourceY!),
                ImmutableArray.Create(flags!)
            );

        return new MapChunk(
            coord,
            revision: 1,
            ContentHash.FromUtf8(FormattableString.Invariant($"chunk-{coord.X}-{coord.Y}")),
            Tiles(groundLayer),
            collision,
            authored.ToImmutable()
        );
    }

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles(TileLayer ground, TileLayer? fringe = null) =>
        ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(MapLayer.Defaults[0].Id, ground)
            .Add(MapLayer.Defaults[1].Id, fringe ?? TileLayer.Empty);
}
