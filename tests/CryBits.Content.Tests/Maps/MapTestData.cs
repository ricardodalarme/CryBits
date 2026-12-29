using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Deterministic map factories shared by the map tests.</summary>
internal static class MapTestData
{
    /// <summary>The primary map identity used by tests.</summary>
    public static readonly MapId MapId = new(Guid.Parse("88888888-8888-8888-8888-888888888888"));

    /// <summary>A second map identity used by tests.</summary>
    public static readonly MapId OtherMapId = new(Guid.Parse("88888888-8888-8888-8888-888888888889"));

    /// <summary>A third map identity used by tests.</summary>
    public static readonly MapId ThirdMapId = new(Guid.Parse("88888888-8888-8888-8888-888888888887"));

    /// <summary>The zone identity used by tests.</summary>
    public static readonly ZoneId ZoneId = new(Guid.Parse("99999999-9999-9999-9999-999999999999"));

    /// <summary>The first palette asset identity used by tests.</summary>
    public static readonly AssetId AssetId = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));

    /// <summary>The second palette asset identity used by tests.</summary>
    public static readonly AssetId OtherAssetId = new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaab"));

    /// <summary>The tile bounds used by tests. Covers chunks -1,-1 through 2,2.</summary>
    public static readonly TileRect Bounds = new(-32, -32, 128, 128);

    /// <summary>Creates a map definition with every field populated.</summary>
    /// <param name="id">The map identity to use, or <see langword="null"/> for the default.</param>
    /// <returns>A fully populated map definition.</returns>
    public static MapDefinition CreateDefinition(MapId? id = null) =>
        new()
        {
            Id = id ?? MapId,
            Zone = ZoneId,
            Name = new LocalizationKey("map.test.name"),
            Bounds = Bounds,
            Environment = new MapEnvironment(
                AssetId,
                3,
                new ContentId<Content.Definitions.WeatherDefinition>(
                    Guid.Parse("5eaa0000-0000-4000-8000-000000000001")
                ),
                null
            ),
            AssetPalette = [AssetId, OtherAssetId],
            Chunks = ChunkIndex.Empty,
            Spawns = [new SpawnPoint(1, new TilePosition(-10, -10), Direction.Down, SpawnKind.Player)],
            Npcs = [new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(0, 0))],
            Warps =
            [
                new WarpEdge(
                    new TilePosition(-1, -1),
                    new WarpTarget(OtherMapId, new TilePosition(1, -2), Direction.Up)
                ),
            ],
            Revision = 4,
        };

    /// <summary>Creates a chunk with empty layers, an empty mask, and optional attributes.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="attributes">The sparse attributes, or <see langword="null"/> for none.</param>
    /// <param name="hash">The content hash, or <see langword="null"/> for the coordinate-derived hash.</param>
    /// <returns>A chunk payload.</returns>
    public static MapChunk CreateChunk(
        ChunkCoord coord,
        ImmutableDictionary<int, TileAttribute>? attributes = null,
        ContentHash? hash = null
    ) =>
        new(
            coord,
            revision: 1,
            hash ?? DefaultChunkHash(coord),
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty,
            attributes
        );

    /// <summary>Creates the coordinate-derived content hash used by <see cref="CreateChunk"/>.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <returns>A deterministic content hash.</returns>
    public static ContentHash DefaultChunkHash(ChunkCoord coord) =>
        ContentHash.FromUtf8(FormattableString.Invariant($"chunk-{coord.X}-{coord.Y}"));

    /// <summary>Creates published map content from chunk payloads.</summary>
    /// <param name="id">The map identity to use, or <see langword="null"/> for the default.</param>
    /// <param name="chunks">The chunk payloads to include.</param>
    /// <returns>Published map content whose manifest is derived from the payloads.</returns>
    public static MapContent CreateContent(MapId? id = null, params MapChunk[] chunks)
    {
        var builder = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var entries = new List<ChunkEntry>(chunks.Length);
        foreach (var chunk in chunks)
        {
            builder.Add(chunk.Coord, chunk);
            entries.Add(new ChunkEntry(chunk.Coord, chunk.Hash));
        }

        var definition = CreateDefinition(id) with { Chunks = new ChunkIndex(entries) };
        return new MapContent(definition, builder.ToImmutable());
    }
}
