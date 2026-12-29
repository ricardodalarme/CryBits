using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Scenes;

/// <summary>Shared fixture content: one small map, four assets, and typed replica spawns.</summary>
internal static class SceneFixture
{
    /// <summary>The tile edge in world units.</summary>
    public const int Tile = WorldUnits.PerTile;

    public static readonly AssetId Tileset = new(new Guid("00000000-0000-0000-0000-0000000000a1"));
    public static readonly AssetId Fringe = new(new Guid("00000000-0000-0000-0000-0000000000a2"));
    public static readonly AssetId Character = new(new Guid("00000000-0000-0000-0000-0000000000a3"));
    public static readonly AssetId Item = new(new Guid("00000000-0000-0000-0000-0000000000a4"));

    public static readonly MapId MapId = new(new Guid("00000000-0000-0000-0000-0000000000b1"));
    public static readonly ZoneId Zone = new(new Guid("00000000-0000-0000-0000-0000000000b2"));

    public static readonly ContentRevision RevisionA = new(new Guid("00000000-0000-0000-0000-0000000000c1"));
    public static readonly ContentRevision RevisionB = new(new Guid("00000000-0000-0000-0000-0000000000c2"));

    public static readonly EntityKey KeyA = new(new Guid("00000000-0000-0000-0000-000000000001"));
    public static readonly EntityKey KeyB = new(new Guid("00000000-0000-0000-0000-000000000002"));

    public static readonly ContentHash ChunkHash = ContentHash.FromUtf8("crybits.rendering.fixture.chunk");

    /// <summary>The catalog used by every scene test.</summary>
    public static readonly AssetCatalog Assets = new([
        Descriptor(Tileset, 64, 32),
        Descriptor(Fringe, 64, 32),
        Descriptor(Character, 32, 32),
        Descriptor(Item, 16, 16),
    ]);

    /// <summary>Creates a descriptor with a deterministic hash.</summary>
    public static AssetDescriptor Descriptor(AssetId id, int width, int height, int pivotX = 0, int pivotY = 0) =>
        new(id, AssetKind.Texture, ContentHash.FromUtf8(id.Value.ToString("N")), width, height, pivotX, pivotY, 0);

    /// <summary>Creates a map containing one fixture chunk per coordinate.</summary>
    public static MapContent Map(MapId id, params ChunkCoord[] coords)
    {
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var entries = new List<ChunkEntry>(coords.Length);
        foreach (var coord in coords)
        {
            var chunk = Chunk(coord);
            chunks.Add(coord, chunk);
            entries.Add(new ChunkEntry(coord, chunk.Hash));
        }

        var definition = new MapDefinition
        {
            Id = id,
            Zone = Zone,
            Name = new LocalizationKey("map.fixture"),
            Bounds = new TileRect(0, 0, 256, 32),
            Environment = MapEnvironment.Default,
            // Index 0 is the empty palette slot, so unauthored tiles carry no asset.
            AssetPalette = [AssetId.Empty, Tileset, Fringe],
            Chunks = new ChunkIndex(entries),
            Revision = 1,
        };

        return new MapContent(definition, chunks.ToImmutable());
    }

    /// <summary>Creates a chunk with one ground and one fringe tile.</summary>
    public static MapChunk Chunk(ChunkCoord coord) =>
        new(
            coord,
            revision: 1,
            ChunkHash,
            Layer((0, 1, 0, 0, TileFlags.FlipX)),
            Layer((33, 2, 32, 0, TileFlags.None)),
            CollisionMask.Empty
        );

    /// <summary>Creates a chunk with explicit layers.</summary>
    public static MapChunk Chunk(ChunkCoord coord, TileLayer ground, TileLayer fringe) =>
        Chunk(coord, ChunkHash, ground, fringe);

    /// <summary>Creates a chunk whose payload hash is edited but whose layers are the fixture default.</summary>
    public static MapChunk Chunk(ChunkCoord coord, ContentHash hash) =>
        new(
            coord,
            revision: 1,
            hash,
            Layer((0, 1, 0, 0, TileFlags.FlipX)),
            Layer((33, 2, 32, 0, TileFlags.None)),
            CollisionMask.Empty
        );

    /// <summary>Creates a chunk with an explicit payload hash and layers.</summary>
    public static MapChunk Chunk(ChunkCoord coord, ContentHash hash, TileLayer ground, TileLayer fringe) =>
        new(coord, revision: 1, hash, ground, fringe, CollisionMask.Empty);

    /// <summary>Builds a full 32x32 tile layer with the given authored tiles.</summary>
    public static TileLayer Layer(params (int Index, ushort Asset, byte SourceX, byte SourceY, TileFlags Flags)[] tiles)
    {
        var asset = new ushort[TileLayer.Length];
        var sourceX = new ushort[TileLayer.Length];
        var sourceY = new ushort[TileLayer.Length];
        var flags = new TileFlags[TileLayer.Length];

        foreach (var tile in tiles)
        {
            asset[tile.Index] = tile.Asset;
            sourceX[tile.Index] = tile.SourceX;
            sourceY[tile.Index] = tile.SourceY;
            flags[tile.Index] = tile.Flags;
        }

        return new TileLayer(
            ImmutableArray.Create(asset),
            ImmutableArray.Create(sourceX),
            ImmutableArray.Create(sourceY),
            ImmutableArray.Create(flags)
        );
    }

    /// <summary>Builds a replica from a keyframe of spawn records.</summary>
    public static ReplicaWorld Replica(params ReplicaSpawn[] spawns)
    {
        var world = new ReplicaWorld();
        var result = world.Apply(
            new ReplicaSnapshot(
                serverTick: 1,
                snapshotSequence: 1,
                baselineSequence: 0,
                ackInputSequence: 0,
                keyframe: true,
                spawns,
                updates: [],
                despawns: []
            )
        );

        if (!result.Applied)
        {
            throw new InvalidOperationException("The fixture replica rejected its keyframe.");
        }

        return world;
    }

    /// <summary>Creates a spawn at a tile position.</summary>
    public static ReplicaSpawn Spawn(
        uint wireId,
        EntityKey key,
        EntityKind kind,
        int tileX,
        int tileY,
        AssetId sprite
    ) =>
        new(
            new WireEntityId(wireId),
            key,
            kind,
            ReplicaSets.Of(
                new PositionView(
                    new TilePosition(tileX, tileY),
                    new WorldPosition(tileX * Tile, tileY * Tile),
                    Direction.None
                ),
                new AppearanceView(sprite, 0, 0, 0, 0),
                inventory: null
            )
        );
}
