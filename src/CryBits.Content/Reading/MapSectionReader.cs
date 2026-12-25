using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's maps section, including every chunk payload, into a <see cref="MapCatalog"/>.
/// </summary>
/// <remarks>
/// <para>
/// The reader mirrors <c>ContentSectionWriters.WriteMaps</c> and the canonical chunk layout of
/// <c>MapChunkCodec</c>. Chunk payloads are decoded in place, the manifest is rebuilt from the payload
/// digests, and the resulting <see cref="MapContent"/> must pass
/// <see cref="MapContent.TryValidateManifest"/>: a bundle whose manifest and payloads disagree is
/// rejected rather than published as a partially usable map.
/// </para>
/// <para>
/// Chunk payloads are sorted by coordinate and unique. A payload that repeats a coordinate, appears out
/// of order, or belongs to a different revision than its map is malformed.
/// </para>
/// </remarks>
internal static class MapSectionReader
{
    private const uint MapsMagic = 0x50414D43; // "CMAP"
    private const uint ChunkMagic = 0x4B48434D; // "MCHK"
    private const int ChunkHeaderSize = 20;
    private const int LayerLength = TileLayer.Length;
    private static readonly byte DefinedTileFlags = SectionEnums.DefinedByteFlags<TileFlags>();

    private const ushort ChunkFlagGround = 1;
    private const ushort ChunkFlagFringe = 2;
    private const ushort ChunkFlagCollision = 4;
    private const ushort ChunkFlagAttributes = 8;
    private const ushort ChunkFlagAll = ChunkFlagGround | ChunkFlagFringe | ChunkFlagCollision | ChunkFlagAttributes;

    private const byte AttributeBlocked = 1;
    private const byte AttributeWarp = 2;
    private const byte AttributeSpawn = 4;
    private const byte AttributeLight = 8;
    private const byte AttributeTrigger = 16;
    private const byte AttributeLightStyle = 32;
    private const byte AttributeAll =
        AttributeBlocked | AttributeWarp | AttributeSpawn | AttributeLight | AttributeTrigger | AttributeLightStyle;

    /// <summary>Decodes the maps section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded map catalog.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical maps section.</exception>
    internal static MapCatalog Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(MapsMagic, "maps", 5);

        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 48);
        var builder = ImmutableArray.CreateBuilder<MapContent>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            builder.Add(ReadMap(ref reader));
        }

        reader.EnsureEnd();
        return new MapCatalog(builder.MoveToImmutable());
    }

    private static MapContent ReadMap(ref SectionPayloadReader reader)
    {
        var mapId = new MapId(RequireIdentity(reader.ReadGuid(), "map"));
        var zoneId = new ZoneId(RequireIdentity(reader.ReadGuid(), "map zone"));
        var name = new LocalizationKey(reader.ReadString());
        var bounds = new TileRect(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        var fightRule = (MapFightRule)reader.ReadByte();
        if (!Enum.IsDefined(fightRule))
        {
            throw new SectionDecodeException("The map fight rule is not defined.", reader.Offset);
        }

        var copies = (MapCopies)reader.ReadByte();
        var hasReset = reader.ReadBool();
        var resetSeconds = reader.ReadInt32();
        if (!Enum.IsDefined(copies) || resetSeconds is < 0 or > MapCopyRule.MaxResetSeconds)
        {
            throw new SectionDecodeException("The map copy rule is out of range.", reader.Offset);
        }

        var hasDeathPercent = reader.ReadBool();
        var deathPercent = reader.ReadInt32();
        WarpTarget? deathReturn = null;
        if (reader.ReadBool())
        {
            deathReturn = new WarpTarget(
                new MapId(RequireIdentity(reader.ReadGuid(), "respawn map")),
                new TilePosition(reader.ReadInt32(), reader.ReadInt32()),
                ReadDirection(ref reader, "respawn facing"));
        }

        var death = new MapDeathRule(hasDeathPercent ? deathPercent : null, deathReturn);
        var minimapEnabled = reader.ReadBool();
        var minimapPicture = ReadOptionalGuid(ref reader, "map minimap picture");
        var minimap = new MapMinimap(
            minimapEnabled,
            minimapPicture is { } minimapAsset ? new AssetId(minimapAsset) : null,
            reader.ReadBool());
        var hasMusic = reader.ReadBool();
        var musicId = reader.ReadGuid();
        var music = hasMusic ? new AssetId(musicId) : (AssetId?)null;
        var darkness = reader.ReadInt32();
        if (darkness is < 0 or > MapEnvironment.MaxDarkness)
        {
            throw new SectionDecodeException("The map darkness is out of range.", reader.Offset);
        }
        var weather = ReadOptionalGuid(ref reader, "map weather");
        var fog = ReadOptionalGuid(ref reader, "map fog");
        var weatherChance = reader.ReadInt32();
        var fogOpacity = reader.ReadInt32();
        if (weatherChance is < 0 or > 100 || fogOpacity is < 0 or > 100)
        {
            throw new SectionDecodeException("A map weather chance or fog thickness is out of range.", reader.Offset);
        }

        var indoors = reader.ReadBool();
        var ambientSound = ReadOptionalGuid(ref reader, "map ambient sound");
        var stepSound = ReadOptionalGuid(ref reader, "map step sound");
        var environment = new MapEnvironment(
            music,
            darkness,
            weather is { } sky ? new ContentId<WeatherDefinition>(sky) : null,
            fog is { } fogAsset ? new AssetId(fogAsset) : null)
        {
            WeatherChance = weatherChance,
            FogOpacity = fogOpacity,
            Indoors = indoors,
            AmbientSound = ambientSound is { } ambient ? new AssetId(ambient) : null,
            StepSound = stepSound is { } step ? new AssetId(step) : null,
        };

        var paletteCount = reader.ReadUInt32();
        if (paletteCount > MapDefinition.MaxAssetPaletteLength)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant(
                    $"The map asset palette declares {paletteCount} entries, above {MapDefinition.MaxAssetPaletteLength}."),
                reader.Offset);
        }

        reader.EnsureCount(paletteCount, 16);
        var palette = ImmutableArray.CreateBuilder<AssetId>(checked((int)paletteCount));
        for (var i = 0; i < paletteCount; i++)
        {
            palette.Add(new AssetId(reader.ReadGuid()));
        }

        var spawnCount = reader.ReadUInt32();
        reader.EnsureCount(spawnCount, 10);
        var spawns = ImmutableArray.CreateBuilder<SpawnPoint>(checked((int)spawnCount));
        for (var i = 0; i < spawnCount; i++)
        {
            var id = reader.ReadInt32();
            var position = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var facing = ReadDirection(ref reader, "spawn facing");
            var kind = (SpawnKind)reader.ReadByte();
            if (!Enum.IsDefined(kind))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The spawn kind value {(byte)kind} is not defined."),
                    reader.Offset);
            }

            spawns.Add(new SpawnPoint(id, position, facing, kind));
        }

        var npcCount = reader.ReadUInt32();
        reader.EnsureCount(npcCount, 28);
        var npcs = ImmutableArray.CreateBuilder<NpcPlacement>(checked((int)npcCount));
        for (var i = 0; i < npcCount; i++)
        {
            var npc = new ContentId<Definitions.NpcDefinition>(RequireIdentity(reader.ReadGuid(), "map npc"));
            var position = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var respawn = reader.ReadInt32();
            var hasWorld = reader.ReadBool();
            WorldPosition? world = hasWorld
                ? new WorldPosition(reader.ReadInt32(), reader.ReadInt32())
                : null;
            TilePosition? nightPosition = reader.ReadBool()
                ? new TilePosition(reader.ReadInt32(), reader.ReadInt32())
                : null;
            var radius = reader.ReadInt32();
            var count = reader.ReadInt32();
            var nightCount = reader.ReadInt32();
            var weight = reader.ReadInt32();
            var otherCount = reader.ReadUInt32();
            reader.EnsureCount(otherCount, 20);
            var others = ImmutableArray.CreateBuilder<SpawnChoice>(checked((int)otherCount));
            for (var j = 0; j < otherCount; j++)
            {
                others.Add(new SpawnChoice(
                    new ContentId<Definitions.NpcDefinition>(RequireIdentity(reader.ReadGuid(), "map npc")),
                    reader.ReadInt32()));
            }

            npcs.Add(new NpcPlacement(npc, position, respawn, world)
            {
                NightPosition = nightPosition,
                Radius = radius,
                Count = count,
                NightCount = nightCount < 0 ? null : nightCount,
                Weight = weight,
                Others = others.MoveToImmutable(),
            });
        }

        var eventCount = reader.ReadUInt32();
        reader.EnsureCount(eventCount, 42);
        var events = ImmutableArray.CreateBuilder<EventPlacement>(checked((int)eventCount));
        for (var i = 0; i < eventCount; i++)
        {
            var key = RequireIdentity(reader.ReadGuid(), "map event");
            var definitionId = new ContentId<Definitions.EventDefinition>(RequireIdentity(reader.ReadGuid(), "map event"));
            var position = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var width = reader.ReadByte();
            var height = reader.ReadByte();
            if (width is < 1 or > EventPlacement.MaxTiles || height is < 1 or > EventPlacement.MaxTiles)
            {
                throw new SectionDecodeException("A map event has an impossible size.", reader.Offset);
            }

            events.Add(new EventPlacement(key, definitionId, position, width, height));
        }

        var warpCount = reader.ReadUInt32();
        reader.EnsureCount(warpCount, 29);
        var warps = ImmutableArray.CreateBuilder<WarpEdge>(checked((int)warpCount));
        for (var i = 0; i < warpCount; i++)
        {
            var from = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var targetMap = new MapId(RequireIdentity(reader.ReadGuid(), "warp target map"));
            var targetPosition = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var facing = ReadDirection(ref reader, "warp facing");
            var warpConditions = ReadConditionList(ref reader);
            warps.Add(new WarpEdge(from, new WarpTarget(targetMap, targetPosition, facing), warpConditions));
        }

        var areaCount = reader.ReadUInt32();
        reader.EnsureCount(areaCount, 30);
        var areas = ImmutableArray.CreateBuilder<MapArea>(checked((int)areaCount));
        for (var i = 0; i < areaCount; i++)
        {
            var areaId = reader.ReadInt32();
            var areaKind = (MapAreaKind)reader.ReadByte();
            if (!Enum.IsDefined(areaKind))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The map area kind value {(byte)areaKind} is not defined."),
                    reader.Offset);
            }

            var rect = new WorldRect(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            var areaName = reader.ReadBool() ? reader.ReadString() : null;
            var trigger = reader.ReadBool() ? reader.ReadString() : null;
            WarpTarget? areaWarp = null;
            if (reader.ReadBool())
            {
                areaWarp = new WarpTarget(
                    new MapId(RequireIdentity(reader.ReadGuid(), "area warp map")),
                    new TilePosition(reader.ReadInt32(), reader.ReadInt32()),
                    ReadDirection(ref reader, "area warp facing"));
            }

            var areaConditions = ReadConditionList(ref reader);
            areas.Add(new MapArea(areaId, areaKind, rect, areaName, trigger, areaWarp, areaConditions));
        }

        var revision = reader.ReadInt32();

        var chunkCount = reader.ReadUInt32();
        reader.EnsureCount(chunkCount, 40);
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var entries = ImmutableArray.CreateBuilder<ChunkEntry>(checked((int)chunkCount));
        var previous = default(ChunkCoord?);
        for (var i = 0; i < chunkCount; i++)
        {
            var coord = new ChunkCoord(reader.ReadInt32(), reader.ReadInt32());
            if (previous is { } prior &&
                (coord.X < prior.X || (coord.X == prior.X && coord.Y <= prior.Y)))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The chunk '{coord.X},{coord.Y}' is duplicated or out of canonical order."),
                    reader.Offset);
            }

            previous = coord;

            var payload = reader.ReadBlob();
            var chunk = ReadChunk(payload, coord, revision);
            chunks.Add(coord, chunk);
            entries.Add(new ChunkEntry(coord, chunk.Hash));
        }

        var definition = new MapDefinition
        {
            Id = mapId,
            Zone = zoneId,
            Name = name,
            Bounds = bounds,
            FightRule = fightRule,
            Copy = new MapCopyRule(copies, hasReset ? resetSeconds : null),
            Death = death,
            Minimap = minimap,
            Environment = environment,
            AssetPalette = palette.MoveToImmutable(),
            Chunks = new ChunkIndex(entries.MoveToImmutable()),
            Spawns = spawns.MoveToImmutable(),
            Npcs = npcs.MoveToImmutable(),
            Events = events.MoveToImmutable(),
            Warps = warps.MoveToImmutable(),
            Areas = areas.MoveToImmutable(),
            Revision = revision,
        };

        var content = new MapContent(definition, chunks.ToImmutable());
        if (!content.TryValidateManifest(out var manifestError))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The chunk manifest is inconsistent: {manifestError}"),
                reader.Offset);
        }

        return content;
    }

    /// <summary>Decodes one canonical chunk payload.</summary>
    /// <param name="payload">The chunk payload bytes.</param>
    /// <param name="expectedCoord">The coordinate the map section declared for the chunk.</param>
    /// <param name="expectedRevision">The revision of the owning map.</param>
    /// <returns>The decoded chunk with its payload digest.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical chunk.</exception>
    private static MapChunk ReadChunk(ReadOnlySpan<byte> payload, ChunkCoord expectedCoord, int expectedRevision)
    {
        if (payload.Length < ChunkHeaderSize)
        {
            throw new SectionDecodeException("A chunk payload is shorter than its header.", 0);
        }

        var reader = new SectionPayloadReader(payload);
        if (reader.ReadUInt32() != ChunkMagic)
        {
            throw new SectionDecodeException("A chunk payload magic is not recognized.", 0);
        }

        var version = reader.ReadUInt16();
        if (version != 2)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The chunk payload version {version} is not supported."),
                4);
        }

        var flags = reader.ReadUInt16();
        if ((flags & ~ChunkFlagAll) != 0)
        {
            throw new SectionDecodeException("A chunk payload carries an unknown flag.", 6);
        }

        var coord = new ChunkCoord(reader.ReadInt32(), reader.ReadInt32());
        if (coord != expectedCoord)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant(
                    $"A chunk payload declares coordinate '{coord.X},{coord.Y}' instead of its manifest coordinate '{expectedCoord.X},{expectedCoord.Y}'."),
                8);
        }

        var revision = reader.ReadInt32();
        if (revision != expectedRevision)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"A chunk payload revision {revision} differs from its map revision {expectedRevision}."),
                16);
        }

        var ground = (flags & ChunkFlagGround) != 0 ? ReadLayer(ref reader) : TileLayer.Empty;
        var fringe = (flags & ChunkFlagFringe) != 0 ? ReadLayer(ref reader) : TileLayer.Empty;
        var collision = CollisionMask.Empty;
        if ((flags & ChunkFlagCollision) != 0)
        {
            var words = new ulong[CollisionMask.WordCount];
            for (var i = 0; i < words.Length; i++)
            {
                words[i] = reader.ReadUInt64();
            }

            collision = new CollisionMask(ImmutableArray.Create(words));
        }

        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        if ((flags & ChunkFlagAttributes) != 0)
        {
            var count = reader.ReadUInt32();
            if (count > TileGeometry.TilesPerChunk)
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"A chunk payload declares {count} attributes, above {TileGeometry.TilesPerChunk}."),
                    reader.Offset);
            }

            reader.EnsureCount(count, 3);
            var previous = -1;
            for (var i = 0; i < count; i++)
            {
                var index = reader.ReadUInt16();
                if (index >= TileGeometry.TilesPerChunk)
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The chunk attribute index {index} is outside the chunk."),
                        reader.Offset);
                }

                if (index <= previous)
                {
                    throw new SectionDecodeException(
                        "The chunk attributes are not sorted by ascending local index.",
                        reader.Offset);
                }

                previous = index;
                attributes.Add(index, ReadAttribute(ref reader));
            }
        }

        reader.EnsureEnd();

        return new MapChunk(
            coord,
            revision,
            ContentHash.From(payload),
            ground,
            fringe,
            collision,
            attributes.ToImmutable());
    }

    private static TileLayer ReadLayer(ref SectionPayloadReader reader)
    {
        var length = reader.ReadUInt16();
        if (length != LayerLength)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"A chunk layer declares {length} tiles instead of {LayerLength}."),
                reader.Offset);
        }

        var assetIndex = new ushort[LayerLength];
        for (var i = 0; i < LayerLength; i++)
        {
            assetIndex[i] = reader.ReadUInt16();
        }

        var sourceX = new ushort[LayerLength];
        for (var i = 0; i < LayerLength; i++)
        {
            sourceX[i] = reader.ReadUInt16();
        }

        var sourceY = new ushort[LayerLength];
        for (var i = 0; i < LayerLength; i++)
        {
            sourceY[i] = reader.ReadUInt16();
        }

        var flags = new TileFlags[LayerLength];
        for (var i = 0; i < LayerLength; i++)
        {
            var raw = reader.ReadByte();
            if ((raw & ~DefinedTileFlags) != 0)
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"A chunk layer tile flag value {raw} is not defined."),
                    reader.Offset);
            }

            flags[i] = (TileFlags)raw;
        }

        return new TileLayer(
            ImmutableArray.Create(assetIndex),
            ImmutableArray.Create(sourceX),
            ImmutableArray.Create(sourceY),
            ImmutableArray.Create(flags));
    }

    private static TileAttribute ReadAttribute(ref SectionPayloadReader reader)
    {
        var flags = reader.ReadByte();
        if ((flags & ~AttributeAll) != 0)
        {
            throw new SectionDecodeException("A chunk attribute carries an unknown flag.", reader.Offset);
        }

        WarpTarget? warp = null;
        if ((flags & AttributeWarp) != 0)
        {
            var map = new MapId(RequireIdentity(reader.ReadGuid(), "attribute warp map"));
            var position = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var facing = ReadDirection(ref reader, "attribute warp facing");
            warp = new WarpTarget(map, position, facing);
        }

        SpawnPoint? spawn = null;
        if ((flags & AttributeSpawn) != 0)
        {
            var id = reader.ReadInt32();
            var position = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var facing = ReadDirection(ref reader, "attribute spawn facing");
            var kind = (SpawnKind)reader.ReadByte();
            if (!Enum.IsDefined(kind))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The spawn kind value {(byte)kind} is not defined."),
                    reader.Offset);
            }

            spawn = new SpawnPoint(id, position, facing, kind);
        }

        var light = 0;
        if ((flags & AttributeLight) != 0)
        {
            light = reader.ReadInt32();
            if (light is <= 0 or > TileAttribute.MaxLightRadius)
            {
                throw new SectionDecodeException(
                    "A chunk attribute light radius is out of range.",
                    reader.Offset);
            }
        }

        LookTint? lightColor = null;
        var flickers = false;
        if ((flags & AttributeLightStyle) != 0)
        {
            var style = reader.ReadByte();
            var color = new LookTint(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            if ((style & ~3) != 0 || light == 0)
            {
                throw new SectionDecodeException("A chunk attribute carries an invalid light style.", reader.Offset);
            }

            flickers = (style & 2) != 0;
            lightColor = (style & 1) != 0 ? color : null;
        }

        string? trigger = null;
        if ((flags & AttributeTrigger) != 0)
        {
            trigger = reader.ReadString();
            if (trigger.Length == 0)
            {
                throw new SectionDecodeException(
                    "A chunk attribute trigger must not be empty when the flag is set.",
                    reader.Offset);
            }
        }

        return new TileAttribute
        {
            Blocked = (flags & AttributeBlocked) != 0,
            Warp = warp,
            Spawn = spawn,
            Light = light,
            LightColor = lightColor,
            LightFlickers = flickers,
            Trigger = trigger,
        };
    }

    private static Direction ReadDirection(ref SectionPayloadReader reader, string name)
    {
        var raw = reader.ReadByte();
        if (!Enum.IsDefined(typeof(Direction), (int)raw))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {name} value {raw} is not defined."),
                reader.Offset);
        }

        return (Direction)raw;
    }

    private static Guid? ReadOptionalGuid(ref SectionPayloadReader reader, string kind)
    {
        var present = reader.ReadBool();
        var value = reader.ReadGuid();
        return present ? RequireIdentity(value, kind) : null;
    }

    private static ImmutableArray<Definitions.Condition> ReadConditionList(ref SectionPayloadReader reader)
    {
        var json = reader.ReadString();
        if (string.IsNullOrEmpty(json))
        {
            return ImmutableArray<Definitions.Condition>.Empty;
        }

        if (!Definitions.ConditionJson.TryDeserializeList(json, out var conditions, out var error))
        {
            throw new SectionDecodeException(error ?? "Invalid condition list.", reader.Offset);
        }

        return conditions;
    }

    private static Guid RequireIdentity(Guid value, string kind)
    {
        if (value == Guid.Empty)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"A {kind} identity is empty."),
                0);
        }

        return value;
    }
}
