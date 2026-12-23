using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using DefVitals = CryBits.Content.Definitions.Vitals;

namespace CryBits.Benchmarks;

/// <summary>Builds the deterministic content and character records every benchmark scenario shares.</summary>
internal static class BenchmarkContent
{
    /// <summary>The class every benchmark character follows.</summary>
    internal static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("b0000000-0000-4000-8000-000000000001"));

    /// <summary>The item used by the benchmark worlds.</summary>
    internal static readonly ContentId<ItemDefinition> ItemId = new(Guid.Parse("b0000000-0000-4000-8000-000000000002"));

    /// <summary>The NPC definition used by the benchmark worlds.</summary>
    internal static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("b0000000-0000-4000-8000-000000000003"));

    /// <summary>The zone the benchmark worlds simulate.</summary>
    internal static readonly ZoneId ZoneId = new(Guid.Parse("b0000000-0000-4000-8000-000000000010"));

    /// <summary>The map the benchmark worlds simulate.</summary>
    internal static readonly MapId MapId = new(Guid.Parse("b0000000-0000-4000-8000-000000000011"));

    /// <summary>The content revision pinned by the benchmark snapshots.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("b0000000-0000-4000-8000-000000000012"));

    /// <summary>The sprite asset reference used by the class and NPC definitions.</summary>
    internal static readonly AssetId SpriteId = new(Guid.Parse("b0000000-0000-4000-8000-000000000020"));

    /// <summary>The icon asset reference used by the item definition.</summary>
    internal static readonly AssetId IconId = new(Guid.Parse("b0000000-0000-4000-8000-000000000021"));

    /// <summary>The fixed timestamp used for every durable record.</summary>
    internal static readonly DateTimeOffset Timestamp = DateTimeOffset.UnixEpoch.AddDays(1);

    /// <summary>Creates an open-map content snapshot with a square chunk grid.</summary>
    /// <param name="chunksPerSide">The number of chunks along each side of the map.</param>
    /// <returns>The immutable snapshot.</returns>
    internal static ContentSnapshot Create(int chunksPerSide)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chunksPerSide, 1);

        var classes = new DefinitionCatalog<ClassDefinition>(
        [
            new ClassDefinition
            {
                Id = ClassId,
                Name = new LocalizationKey("class.bench.name"),
                Sprite = SpriteId,
                AllowedGenders = Gender.Unisex,
                BaseStats = new StatBlock(5, 4, 3, 2, 1),
                BaseVitals = new DefVitals(100, 50, 100, 50),
                StartMap = MapId,
                StartPosition = new TilePosition(10, 10),
                StartDirection = Direction.Down,
            },
        ]);

        var items = new DefinitionCatalog<ItemDefinition>(
        [
            new ItemDefinition
            {
                Id = ItemId,
                Name = new LocalizationKey("item.bench.name"),
                Icon = IconId,
                Kind = ItemKind.Consumable,
                Stackable = true,
                MaxStack = 99,
                Price = 10,
            },
        ]);

        var npcs = new DefinitionCatalog<NpcDefinition>(
        [
            new NpcDefinition
            {
                Id = NpcId,
                Name = new LocalizationKey("npc.bench.name"),
                Sprite = SpriteId,
                Behavior = NpcBehavior.Aggressive,
                Stats = new StatBlock(2, 2, 1, 1, 1),
                Vitals = new DefVitals(30, 0, 30, 0),
                AggroRangeTiles = 4,
                MovementSpeed = 32,
                RespawnSeconds = 10,
            },
        ]);

        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        for (var y = 0; y < chunksPerSide; y++)
        {
            for (var x = 0; x < chunksPerSide; x++)
            {
                var coord = new ChunkCoord(x, y);
                chunks.Add(
                    coord,
                    new MapChunk(
                        coord,
                        1,
                        ContentHash.FromUtf8(string.Create(CultureInfo.InvariantCulture, $"bench.chunk.{x}.{y}")),
                        TileLayer.Empty,
                        TileLayer.Empty,
                        CollisionMask.Empty));
            }
        }

        var definition = new MapDefinition
        {
            Id = MapId,
            Zone = ZoneId,
            Name = new LocalizationKey("map.bench.name"),
            Bounds = new TileRect(0, 0, chunksPerSide * TileGeometry.ChunkSizeInTiles, chunksPerSide * TileGeometry.ChunkSizeInTiles),
            Environment = MapEnvironment.Default,
            Revision = 1,
        };

        return new ContentSnapshot(
            Revision,
            ContentSchemaVersion.Current,
            new DefinitionSet(
                classes,
                items,
                npcs,
                DefinitionCatalog<ShopDefinition>.Empty,
                DefinitionCatalog<TilesetDefinition>.Empty),
            new MapCatalog([new MapContent(definition, chunks.ToImmutable())]),
            AssetCatalog.Empty,
            GameRules.Default,
            LocalizationSet.Empty);
    }

    /// <summary>Creates the deterministic durable record of one benchmark character.</summary>
    /// <param name="index">The zero-based player index.</param>
    /// <param name="tile">The starting tile.</param>
    /// <returns>The durable character record.</returns>
    internal static CharacterRecord CreateRecord(int index, TilePosition tile)
    {
        var characterId = DeterministicGuid(1, index);
        var accountId = DeterministicGuid(2, index);
        var name = string.Create(CultureInfo.InvariantCulture, $"Player{index:D4}");

        var state = new CharacterState(
            CharacterState.CurrentSchemaVersion,
            ZoneId,
            MapId,
            tile,
            tile.ToWorldCenter(),
            Direction.Down,
            ClassId,
            name,
            1,
            0,
            0,
            StatBlock.Zero,
            new DefVitals(100, 50, 100, 50),
            ImmutableArray<InventorySlotState>.Empty,
            ImmutableArray<EquipmentSlotState>.Empty,
            ImmutableArray<HotbarSlotState>.Empty,
            ImmutableArray<QuestSlotState>.Empty,
            null,
            0,
            Timestamp);

        return new CharacterRecord(
            characterId,
            accountId,
            name.ToUpperInvariant(),
            name,
            ClassId,
            state,
            CharacterState.CurrentSchemaVersion,
            Revision,
            0,
            Timestamp,
            Timestamp,
            Timestamp);
    }

    /// <summary>Creates a non-empty deterministic GUID for a benchmark identity.</summary>
    /// <param name="kind">The identity kind discriminator.</param>
    /// <param name="index">The zero-based index within the kind.</param>
    /// <returns>A non-empty deterministic GUID.</returns>
    internal static Guid DeterministicGuid(int kind, int index)
    {
        Span<byte> bytes = stackalloc byte[16];
        BitConverter.TryWriteBytes(bytes, kind);
        BitConverter.TryWriteBytes(bytes[4..], index);
        bytes[8] = 0x42;
        bytes[9] = 0x00;
        bytes[15] = 0x01;
        return new Guid(bytes);
    }
}
