using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Editors.Tests;

/// <summary>Deterministic map fixtures for the canvas and tool tests.</summary>
internal static class MapTestData
{
    /// <summary>The chunk coordinate of the fixture's authored chunk.</summary>
    public static readonly ChunkCoord FirstChunk = new(0, 0);

    /// <summary>The chunk coordinate of the fixture's second authored chunk.</summary>
    public static readonly ChunkCoord SecondChunk = new(1, 0);

    /// <summary>The identity of the fixture's second map.</summary>
    public static readonly MapId SecondMapId =
        new(Guid.Parse("77777777-0000-0000-0000-00000000000b"));

    /// <summary>A second tileset texture identity.</summary>
    public static readonly AssetId SecondTextureId =
        new(Guid.Parse("66666666-0000-0000-0000-000000000009"));

    /// <summary>The content hash stored on the first fixture chunk.</summary>
    public static readonly ContentHash FirstChunkHash = ContentHash.FromUtf8("chunk-0-0");

    /// <summary>The content hash stored on the second fixture chunk.</summary>
    public static readonly ContentHash SecondChunkHash = ContentHash.FromUtf8("chunk-1-0");

    /// <summary>A revision-bearing snapshot over one paintable map with authored ground tiles.</summary>
    /// <remarks>
    /// Every authored cell starts with a non-default source offset, so painting the first palette slot
    /// is a real change rather than the default-tile no-op the content model defines.
    /// </remarks>
    public static ContentSnapshot PaintableBase()
    {
        MapChunk chunk = FilledChunk(FirstChunk, assetIndex: 0, source: 7);
        var definition = new MapDefinition
        {
            Id = EditorTestData.MapId,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            AssetPalette = [EditorTestData.TextureId, SecondTextureId],
            Chunks = new ChunkIndex([new ChunkEntry(FirstChunk, chunk.Hash)]),
            Revision = 1,
        };

        return Snapshot(
            new MapContent(
                definition,
                ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(FirstChunk, chunk)));
    }

    /// <summary>A snapshot over a map whose palette reserves an empty slot for erasing.</summary>
    public static ContentSnapshot EraseBase()
    {
        MapChunk chunk = FilledChunk(FirstChunk, assetIndex: 1, source: 7);
        MapDefinition definition = Definition(
            [AssetId.Empty, EditorTestData.TextureId, SecondTextureId]) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(FirstChunk, chunk.Hash)]),
        };

        return Snapshot(
            new MapContent(
                definition,
                ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(FirstChunk, chunk)));
    }

    /// <summary>A snapshot whose palette reserves the empty slot at index one.</summary>
    public static ContentSnapshot EraseBaseWithEmptyAtOne()
    {
        MapChunk chunk = FilledChunk(FirstChunk, assetIndex: 2, source: 7);
        MapDefinition definition = Definition(
            [EditorTestData.TextureId, AssetId.Empty, SecondTextureId]) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(FirstChunk, chunk.Hash)]),
        };

        return Snapshot(
            new MapContent(
                definition,
                ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(FirstChunk, chunk)));
    }

    /// <summary>A snapshot over two maps; the second has a duplicate palette entry.</summary>
    public static ContentSnapshot TwoMapBase() => Snapshot(new MapCatalog([MapWithChunks(), SecondMap()]));

    /// <summary>The second map of the fixture, with a duplicate palette entry.</summary>
    public static MapContent SecondMap()
    {
        MapChunk chunk = FilledChunk(FirstChunk, assetIndex: 1, source: 7);
        MapDefinition definition = Definition(
            SecondMapId,
            [EditorTestData.TextureId, SecondTextureId, SecondTextureId]) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(FirstChunk, chunk.Hash)]),
        };

        return new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(FirstChunk, chunk));
    }

    /// <summary>A snapshot over a map with two authored chunks on the top row.</summary>
    public static ContentSnapshot ChunkedBase() => Snapshot(MapWithChunks());

    /// <summary>An asset catalog that contains the fixture tileset texture.</summary>
    public static AssetCatalog Assets() =>
        new(
        [
            new AssetDescriptor(
                EditorTestData.TextureId,
                AssetKind.Texture,
                ContentHash.FromUtf8("tileset"),
                256,
                256,
                0,
                0,
                0),
            new AssetDescriptor(
                SecondTextureId,
                AssetKind.Texture,
                ContentHash.FromUtf8("tileset-2"),
                256,
                256,
                0,
                0,
                0),
        ]);

    /// <summary>A map with two complete ground chunks.</summary>
    public static MapContent MapWithChunks()
    {
        var definition = new MapDefinition
        {
            Id = EditorTestData.MapId,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            AssetPalette = [EditorTestData.TextureId],
            Chunks = new ChunkIndex(
            [
                new ChunkEntry(FirstChunk, FirstChunkHash),
                new ChunkEntry(SecondChunk, SecondChunkHash),
            ]),
            Revision = 1,
        };

        var chunks = ImmutableDictionary<ChunkCoord, MapChunk>.Empty
            .Add(FirstChunk, Chunk(FirstChunk, FirstChunkHash))
            .Add(SecondChunk, Chunk(SecondChunk, SecondChunkHash));

        return new MapContent(definition, chunks);
    }

    /// <summary>Wraps a map in a revision-bearing snapshot with its asset catalog.</summary>
    /// <param name="map">The map to include.</param>
    /// <returns>The immutable snapshot.</returns>
    public static ContentSnapshot Snapshot(MapContent map) => Snapshot(new MapCatalog([map]));

    /// <summary>Wraps a map catalog in a revision-bearing snapshot with its asset catalog.</summary>
    /// <param name="maps">The maps to include.</param>
    /// <returns>The immutable snapshot.</returns>
    public static ContentSnapshot Snapshot(MapCatalog maps) =>
        new(
            EditorTestData.BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            maps,
            Assets(),
            GameRules.Default,
            new LocalizationSet(
                ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                    "en",
                    new LocalizationCatalog(
                        "en",
                        ImmutableDictionary<LocalizationKey, string>.Empty.Add(
                            EditorTestData.MapNameKey,
                            "Test Map"))),
                "en"));

    /// <summary>Creates a complete ground chunk whose tiles all address the fixture palette.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="hash">The chunk content hash.</param>
    /// <returns>The chunk payload.</returns>
    public static MapChunk Chunk(ChunkCoord coord, ContentHash hash)
    {
        var assetIndex = new ushort[TileLayer.Length];
        var sourceX = new ushort[TileLayer.Length];
        var sourceY = new ushort[TileLayer.Length];
        var flags = new TileFlags[TileLayer.Length];

        return new MapChunk(
            coord,
            1,
            hash,
            new TileLayer(
                ImmutableArray.Create(assetIndex),
                ImmutableArray.Create(sourceX),
                ImmutableArray.Create(sourceY),
                ImmutableArray.Create(flags)),
            TileLayer.Empty,
            CollisionMask.Empty);
    }

    /// <summary>Creates a collision-mask chunk used by the inspector tests.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="assetIndex">The palette index every tile addresses.</param>
    /// <param name="source">The tile source offset.</param>
    /// <returns>The chunk payload.</returns>
    public static MapChunk FilledChunk(ChunkCoord coord, ushort assetIndex, byte source)
    {
        var assets = new ushort[TileLayer.Length];
        var sourceX = new ushort[TileLayer.Length];
        var sourceY = new ushort[TileLayer.Length];
        var flags = new TileFlags[TileLayer.Length];
        Array.Fill(assets, assetIndex);
        Array.Fill(sourceX, source);

        return new MapChunk(
            coord,
            1,
            ContentHash.FromUtf8(FormattableString.Invariant($"chunk-{coord.X}-{coord.Y}-{assetIndex}-{source}")),
            new TileLayer(
                ImmutableArray.Create(assets),
                ImmutableArray.Create(sourceX),
                ImmutableArray.Create(sourceY),
                ImmutableArray.Create(flags)),
            TileLayer.Empty,
            CollisionMask.Empty);
    }

    /// <summary>Creates a map definition with the fixture identity and the given palette.</summary>
    /// <param name="palette">The map palette.</param>
    /// <returns>The map definition.</returns>
    public static MapDefinition Definition(ImmutableArray<AssetId> palette) =>
        Definition(EditorTestData.MapId, palette);

    /// <summary>Creates a map definition with the given identity and palette.</summary>
    /// <param name="id">The map identity.</param>
    /// <param name="palette">The map palette.</param>
    /// <returns>The map definition.</returns>
    public static MapDefinition Definition(MapId id, ImmutableArray<AssetId> palette) =>
        new()
        {
            Id = id,
            Zone = EditorTestData.ZoneId,
            Name = EditorTestData.MapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            AssetPalette = palette,
            Revision = 1,
        };

    /// <summary>A snapshot whose map has a duplicate palette entry and an out-of-bounds tile source.</summary>
    public static ContentSnapshot ValidationBase()
    {
        var palette = ImmutableArray.Create(
            EditorTestData.TextureId,
            SecondTextureId,
            SecondTextureId);
        MapChunk chunk = ChunkWithTiles(new TileValue(1, 250));
        MapDefinition definition = Definition(palette) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(FirstChunk, chunk.Hash)]),
        };

        return Snapshot(
            new MapContent(
                definition,
                ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(FirstChunk, chunk)));
    }

    /// <summary>Creates a chunk whose first cells carry the supplied authored values.</summary>
    /// <param name="values">The authored values, starting at local index zero.</param>
    /// <returns>The chunk payload with a derived content hash.</returns>
    public static MapChunk ChunkWithTiles(params TileValue[] values)
    {
        var assets = new ushort[TileLayer.Length];
        var sourceX = new ushort[TileLayer.Length];
        var sourceY = new ushort[TileLayer.Length];
        var flags = new TileFlags[TileLayer.Length];

        for (var index = 0; index < values.Length; index++)
        {
            assets[index] = values[index].AssetIndex;
            sourceX[index] = values[index].Source;
        }

        return new MapChunk(
            FirstChunk,
            1,
            ContentHash.FromUtf8("map-editor-validation-chunk"),
            new TileLayer(
                ImmutableArray.Create(assets),
                ImmutableArray.Create(sourceX),
                ImmutableArray.Create(sourceY),
                ImmutableArray.Create(flags)),
            TileLayer.Empty,
            CollisionMask.Empty);
    }

    /// <summary>One authored cell of a validation fixture chunk.</summary>
    /// <param name="AssetIndex">The palette index the cell addresses.</param>
    /// <param name="Source">The tile source offset.</param>
    public readonly record struct TileValue(ushort AssetIndex, byte Source);

    /// <summary>Creates an NPC identity that the tool tests use without a definition.</summary>
    /// <returns>A non-empty NPC reference.</returns>
    public static ContentId<NpcDefinition> Npc() =>
        new(Guid.Parse("55555555-0000-0000-0000-000000000005"));
}
