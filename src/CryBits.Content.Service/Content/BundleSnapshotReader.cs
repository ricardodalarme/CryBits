using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Compiler.Assets;
using CryBits.Content.Compiler.Maps;
using CryBits.Content.Definitions;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Workspace.Documents;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Service.Content;

/// <summary>
/// A decoded bundle: the runtime snapshot plus the workspace UI documents the bundle carries.
/// </summary>
/// <param name="Snapshot">The decoded content snapshot.</param>
/// <param name="UiDocuments">The UI documents in identity order.</param>
/// <param name="Assets">The compiler's compiled asset section, used to resolve audio payloads on republish.</param>
public sealed record DecodedContentBundle(
    ContentSnapshot Snapshot,
    ImmutableArray<UiDocument> UiDocuments,
    AssetSection Assets);

/// <summary>
/// Rebuilds a <see cref="ContentSnapshot"/> from a stored bundle.
/// </summary>
/// <remarks>
/// <para>
/// The bundle is the single durable artifact of a revision, so the service opens a workspace by
/// reading the base bundle and decoding it rather than by keeping a second snapshot copy that could
/// drift. The bundle reader already verified section hashes and the Merkle root before this decoder
/// sees a payload.
/// </para>
/// <para>
/// Section payload layouts are compiler-owned and versioned. This decoder accepts version 1 of each
/// section it understands and fails with <see cref="InvalidDataException"/> for anything else; a
/// format change therefore forces an explicit service update instead of silently misreading content.
/// </para>
/// </remarks>
public static class BundleSnapshotReader
{
    private const uint DefinitionsMagic = 0x46454443; // CDEF
    private const uint RulesMagic = 0x4C555243; // CRUL
    private const uint LocalizationMagic = 0x434F4C43; // CLOC
    private const uint UiMagic = 0x44495543; // CUID
    private const uint MapsMagic = 0x50414D43; // CMAP

    /// <summary>Decodes a bundle that has already passed format and hash validation.</summary>
    /// <param name="bundle">The validated bundle.</param>
    /// <returns>The snapshot and UI documents.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">A section payload is not a supported version 1 payload.</exception>
    public static DecodedContentBundle Read(ContentBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var definitions = DefinitionSet.Empty;
        var maps = MapCatalog.Empty;
        var assets = AssetCatalog.Empty;
        var rules = GameRules.Default;
        var localization = LocalizationSet.Empty;
        var uiDocuments = ImmutableArray<UiDocument>.Empty;
        var compiledAssets = AssetSection.Empty;

        foreach (var section in bundle.Sections)
        {
            switch (section.Id)
            {
                case ContentSectionId.Definitions:
                    definitions = ReadDefinitions(section.Payload.Span);
                    break;
                case ContentSectionId.Maps:
                    maps = ReadMaps(section.Payload.Span);
                    break;
                case ContentSectionId.Rules:
                    rules = ReadRules(section.Payload.Span);
                    break;
                case ContentSectionId.Localization:
                    localization = ReadLocalization(section.Payload.Span);
                    break;
                case ContentSectionId.UiDocuments:
                    uiDocuments = ReadUiDocuments(section.Payload.Span);
                    break;
                case ContentSectionId.Assets:
                    compiledAssets = AssetSectionCodec.Read(section.Payload.Span);
                    assets = new AssetCatalog(compiledAssets.Assets.Select(static asset => asset.Descriptor).ToImmutableArray());
                    break;
            }
        }

        var snapshot = new ContentSnapshot(
            bundle.Revision,
            ContentSchemaVersion.Current,
            definitions,
            maps,
            assets,
            rules,
            localization);

        return new DecodedContentBundle(snapshot, uiDocuments, compiledAssets);
    }

    /// <summary>Decodes a bundle from raw bytes and verifies schema and revision.</summary>
    /// <param name="bytes">The bundle bytes.</param>
    /// <param name="revision">The revision the caller expects.</param>
    /// <returns>The decoded content.</returns>
    /// <exception cref="InvalidDataException">The bytes are not a valid bundle for the revision.</exception>
    public static DecodedContentBundle Read(ReadOnlySpan<byte> bytes, ContentRevision revision)
    {
        var result = ContentBundleReader.Read(
            bytes,
            ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
        if (result.IsFailure)
        {
            throw new InvalidDataException(
                FormattableString.Invariant($"The bundle is invalid: {result.Error!.Value.Message}"));
        }

        if (result.Bundle!.Revision != revision)
        {
            throw new InvalidDataException(
                FormattableString.Invariant(
                    $"The bundle declares revision '{result.Bundle.Revision.Value:D}', not '{revision.Value:D}'."));
        }

        return Read(result.Bundle);
    }

    private static DefinitionSet ReadDefinitions(ReadOnlySpan<byte> payload)
    {
        var reader = new Reader(payload);
        reader.ExpectMagic(DefinitionsMagic, "definitions");

        var classes = new List<ClassDefinition>(checked((int)reader.ReadUInt32()));
        for (var i = 0; i < classes.Capacity; i++)
        {
            var id = reader.ReadGuid();
            var name = reader.ReadString();
            var description = reader.ReadOptionalString();
            var sprite = reader.ReadGuid();
            var female = reader.ReadOptionalGuid();
            var gender = reader.ReadUInt16();
            var stats = reader.ReadStats();
            var vitals = reader.ReadVitals();
            var starting = reader.ReadStartingItems();
            var startMap = reader.ReadGuid();
            var posX = reader.ReadInt32();
            var posY = reader.ReadInt32();
            var dir = reader.ReadByte();
            classes.Add(new ClassDefinition
            {
                Id = new ContentId<ClassDefinition>(id),
                Name = new LocalizationKey(name),
                Description = OptionalKey(description),
                Sprite = new AssetId(sprite),
                FemaleSprite = female is { } femaleValue ? new AssetId(femaleValue) : null,
                AllowedGenders = (Gender)gender,
                BaseStats = stats,
                BaseVitals = vitals,
                StartingItems = starting,
                StartMap = new MapId(startMap),
                StartPosition = new TilePosition(posX, posY),
                StartDirection = (Direction)dir,
            });
        }

        var items = new List<ItemDefinition>(checked((int)reader.ReadUInt32()));
        for (var i = 0; i < items.Capacity; i++)
        {
            var id = reader.ReadGuid();
            var name = reader.ReadString();
            var description = reader.ReadOptionalString();
            items.Add(new ItemDefinition
            {
                Id = new ContentId<ItemDefinition>(id),
                Name = new LocalizationKey(name),
                Description = OptionalKey(description),
                Icon = new AssetId(reader.ReadGuid()),
                Kind = (ItemKind)reader.ReadUInt16(),
                Stackable = reader.ReadBool(),
                MaxStack = reader.ReadInt32(),
                EquipSlot = reader.ReadEquipSlot(),
                RequiredClass = reader.ReadOptionalGuid() is { } required ? new ContentId<ClassDefinition>(required) : null,
                Price = reader.ReadInt32(),
                PotionExperience = checked((long)reader.ReadUInt64()),
                Modifiers = reader.ReadModifiers(),
                PotionEffects = reader.ReadPotionEffects(),
            });
        }

        var npcs = new List<NpcDefinition>(checked((int)reader.ReadUInt32()));
        for (var i = 0; i < npcs.Capacity; i++)
        {
            var id = reader.ReadGuid();
            var name = reader.ReadString();
            var description = reader.ReadOptionalString();
            npcs.Add(new NpcDefinition
            {
                Id = new ContentId<NpcDefinition>(id),
                Name = new LocalizationKey(name),
                Description = OptionalKey(description),
                Sprite = new AssetId(reader.ReadGuid()),
                Behavior = (NpcBehavior)reader.ReadUInt16(),
                Stats = reader.ReadStats(),
                Vitals = reader.ReadVitals(),
                AggroRangeTiles = reader.ReadInt32(),
                MovementSpeed = reader.ReadInt32(),
                ExperienceReward = checked((long)reader.ReadUInt64()),
                Drops = reader.ReadDrops(),
                Dialogue = OptionalKey(reader.ReadOptionalString()),
                Shop = reader.ReadOptionalGuid() is { } shop ? new ContentId<ShopDefinition>(shop) : null,
                RespawnSeconds = reader.ReadInt32(),
            });
        }

        var shops = new List<ShopDefinition>(checked((int)reader.ReadUInt32()));
        for (var i = 0; i < shops.Capacity; i++)
        {
            var id = reader.ReadGuid();
            var name = reader.ReadString();
            var description = reader.ReadOptionalString();
            shops.Add(new ShopDefinition
            {
                Id = new ContentId<ShopDefinition>(id),
                Name = new LocalizationKey(name),
                Description = OptionalKey(description),
                Items = reader.ReadShopItems(),
            });
        }

        var tilesets = new List<TilesetDefinition>(checked((int)reader.ReadUInt32()));
        for (var i = 0; i < tilesets.Capacity; i++)
        {
            var id = reader.ReadGuid();
            var name = reader.ReadString();
            var description = reader.ReadOptionalString();
            tilesets.Add(new TilesetDefinition
            {
                Id = new ContentId<TilesetDefinition>(id),
                Name = new LocalizationKey(name),
                Description = OptionalKey(description),
                Texture = new AssetId(reader.ReadGuid()),
                TileWidth = reader.ReadInt32(),
                TileHeight = reader.ReadInt32(),
                Tiles = reader.ReadTilesetTiles(),
            });
        }

        reader.EnsureComplete();
        return new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>(classes),
            new DefinitionCatalog<ItemDefinition>(items),
            new DefinitionCatalog<NpcDefinition>(npcs),
            new DefinitionCatalog<ShopDefinition>(shops),
            new DefinitionCatalog<TilesetDefinition>(tilesets));
    }

    private static MapCatalog ReadMaps(ReadOnlySpan<byte> payload)
    {
        var reader = new Reader(payload);
        reader.ExpectMagic(MapsMagic, "maps");
        var count = checked((int)reader.ReadUInt32());
        var maps = new List<MapContent>(count);

        for (var i = 0; i < count; i++)
        {
            var id = new MapId(reader.ReadGuid());
            var zone = new ZoneId(reader.ReadGuid());
            var name = reader.ReadString();
            var bounds = new TileRect(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
            var music = reader.ReadOptionalGuid();
            var ambient = reader.ReadInt32();
            var weather = (WeatherKind)reader.ReadUInt16();
            var fog = reader.ReadOptionalGuid();

            var palette = new AssetId[checked((int)reader.ReadUInt32())];
            for (var p = 0; p < palette.Length; p++)
            {
                palette[p] = new AssetId(reader.ReadGuid());
            }

            var spawns = new SpawnPoint[checked((int)reader.ReadUInt32())];
            for (var s = 0; s < spawns.Length; s++)
            {
                spawns[s] = new SpawnPoint(
                    reader.ReadInt32(),
                    new TilePosition(reader.ReadInt32(), reader.ReadInt32()),
                    (Direction)reader.ReadByte(),
                    (SpawnKind)reader.ReadByte());
            }

            var placements = new NpcPlacement[checked((int)reader.ReadUInt32())];
            for (var n = 0; n < placements.Length; n++)
            {
                placements[n] = new NpcPlacement(
                    new ContentId<NpcDefinition>(reader.ReadGuid()),
                    new TilePosition(reader.ReadInt32(), reader.ReadInt32()),
                    reader.ReadInt32());
            }

            var warps = new WarpEdge[checked((int)reader.ReadUInt32())];
            for (var w = 0; w < warps.Length; w++)
            {
                var from = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
                var target = new WarpTarget(
                    new MapId(reader.ReadGuid()),
                    new TilePosition(reader.ReadInt32(), reader.ReadInt32()),
                    (Direction)reader.ReadByte());
                warps[w] = new WarpEdge(from, target);
            }

            var revision = reader.ReadInt32();
            var chunkCount = checked((int)reader.ReadUInt32());
            var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
            var entries = new List<ChunkEntry>(chunkCount);
            for (var c = 0; c < chunkCount; c++)
            {
                var x = reader.ReadInt32();
                var y = reader.ReadInt32();
                var chunkBytes = reader.ReadBlob();
                var chunk = MapChunkCodec.Decode(chunkBytes);
                var coord = new ChunkCoord(x, y);
                if (chunk.Coord != coord)
                {
                    throw new InvalidDataException(
                        FormattableString.Invariant(
                            $"The chunk payload coordinate '{chunk.Coord.X},{chunk.Coord.Y}' does not match the map entry '{x},{y}'."));
                }

                chunks.Add(coord, chunk);
                entries.Add(new ChunkEntry(coord, chunk.Hash));
            }

            var definition = new MapDefinition
            {
                Id = id,
                Zone = zone,
                Name = new LocalizationKey(name),
                Bounds = bounds,
                Environment = new MapEnvironment(
                    music is { } musicValue ? new AssetId(musicValue) : null,
                    ambient,
                    weather,
                    fog is { } fogValue ? new AssetId(fogValue) : null),
                AssetPalette = ImmutableArray.Create(palette),
                Spawns = ImmutableArray.Create(spawns),
                Npcs = ImmutableArray.Create(placements),
                Warps = ImmutableArray.Create(warps),
                Revision = revision,
                Chunks = new ChunkIndex(entries),
            };

            maps.Add(new MapContent(definition, chunks.ToImmutable()));
        }

        reader.EnsureComplete();
        return new MapCatalog(maps);
    }

    private static GameRules ReadRules(ReadOnlySpan<byte> payload)
    {
        var reader = new Reader(payload);
        reader.ExpectMagic(RulesMagic, "rules");
        return new GameRules(
            new MovementRules(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()),
            new CombatRules(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()),
            new VitalsRules(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()),
            new ProgressionRules(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()),
            new LootRules(reader.ReadInt32()),
            new ShopRules(reader.ReadInt32(), reader.ReadInt32()))
        {
            TileSize = reader.ReadInt32(),
        };
    }

    private static LocalizationSet ReadLocalization(ReadOnlySpan<byte> payload)
    {
        var reader = new Reader(payload);
        reader.ExpectMagic(LocalizationMagic, "localization");
        var fallback = reader.ReadString();
        var localeCount = checked((int)reader.ReadUInt32());
        var locales = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>();
        for (var i = 0; i < localeCount; i++)
        {
            var locale = reader.ReadString();
            var entryCount = checked((int)reader.ReadUInt32());
            var entries = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
            for (var e = 0; e < entryCount; e++)
            {
                var key = new LocalizationKey(reader.ReadString());
                entries[key] = reader.ReadString();
            }

            locales[locale] = new LocalizationCatalog(locale, entries.ToImmutable());
        }

        return new LocalizationSet(locales.ToImmutable(), fallback);
    }

    private static ImmutableArray<UiDocument> ReadUiDocuments(ReadOnlySpan<byte> payload)
    {
        var reader = new Reader(payload);
        reader.ExpectMagic(UiMagic, "ui");
        var count = checked((int)reader.ReadUInt32());
        var documents = ImmutableArray.CreateBuilder<UiDocument>(count);
        for (var i = 0; i < count; i++)
        {
            var id = new UiDocumentId(reader.ReadGuid());
            documents.Add(new UiDocument(id, ImmutableArray.Create(reader.ReadBlob())));
        }

        reader.EnsureComplete();
        documents.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        return documents.MoveToImmutable();
    }

    private static LocalizationKey? OptionalKey(string? value) =>
        value is null ? null : new LocalizationKey(value);

    /// <summary>A bounds-checked reader for the compiler's section payloads.</summary>
    private ref struct Reader
    {
        private readonly ReadOnlySpan<byte> _payload;
        private int _offset;

        internal Reader(ReadOnlySpan<byte> payload)
        {
            _payload = payload;
            _offset = 0;
        }

        internal void ExpectMagic(uint expected, string section)
        {
            if (ReadUInt32() != expected)
            {
                throw new InvalidDataException($"The {section} section magic is not recognized.");
            }

            var version = ReadUInt16();
            if (version != 1)
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"The {section} section version {version} is not supported."));
            }

            _ = ReadUInt16();
        }

        internal int Offset => _offset;

        internal void EnsureComplete()
        {
            if (_offset != _payload.Length)
            {
                throw new InvalidDataException("The section payload has trailing bytes.");
            }
        }

        internal byte ReadByte() => Slice(1)[0];

        internal bool ReadBool() => ReadByte() != 0;

        internal ushort ReadUInt16()
        {
            var span = Slice(sizeof(ushort));
            return BinaryPrimitives.ReadUInt16LittleEndian(span);
        }

        internal int ReadInt32()
        {
            var span = Slice(sizeof(int));
            return BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        internal uint ReadUInt32()
        {
            var span = Slice(sizeof(uint));
            return BinaryPrimitives.ReadUInt32LittleEndian(span);
        }

        internal ulong ReadUInt64()
        {
            var span = Slice(sizeof(ulong));
            return BinaryPrimitives.ReadUInt64LittleEndian(span);
        }

        internal Guid ReadGuid() => new(Slice(16), bigEndian: true);

        internal Guid? ReadOptionalGuid()
        {
            // The writer always emits the 16-byte value after the presence flag, so a null optional
            // guid still occupies its full slot.
            var present = ReadBool();
            var value = ReadGuid();
            return present ? value : null;
        }

        internal string ReadString()
        {
            var length = ReadUInt16();
            return Encoding.UTF8.GetString(Slice(length));
        }

        internal string? ReadOptionalString() => ReadBool() ? ReadString() : null;

        internal byte[] ReadBlob()
        {
            var length = checked((int)ReadUInt32());
            return Slice(length).ToArray();
        }

        internal StatBlock ReadStats() =>
            new(ReadInt32(), ReadInt32(), ReadInt32(), ReadInt32(), ReadInt32());

        internal Vitals ReadVitals() =>
            new(ReadInt32(), ReadInt32(), ReadInt32(), ReadInt32());

        internal ImmutableArray<ItemStackDefinition> ReadStartingItems()
        {
            var count = checked((int)ReadUInt32());
            var items = ImmutableArray.CreateBuilder<ItemStackDefinition>(count);
            for (var i = 0; i < count; i++)
            {
                items.Add(new ItemStackDefinition(
                    new ContentId<ItemDefinition>(ReadGuid()),
                    ReadInt32()));
            }

            return items.MoveToImmutable();
        }

        internal EquipmentSlot? ReadEquipSlot()
        {
            var raw = ReadUInt16();
            return raw == 0 ? null : (EquipmentSlot)(raw - 1);
        }

        internal ImmutableArray<AttributeModifier> ReadModifiers()
        {
            var count = checked((int)ReadUInt32());
            var modifiers = ImmutableArray.CreateBuilder<AttributeModifier>(count);
            for (var i = 0; i < count; i++)
            {
                modifiers.Add(new AttributeModifier((AttributeKind)ReadByte(), ReadInt32()));
            }

            return modifiers.MoveToImmutable();
        }

        internal ImmutableArray<PotionEffect> ReadPotionEffects()
        {
            var count = checked((int)ReadUInt32());
            var effects = ImmutableArray.CreateBuilder<PotionEffect>(count);
            for (var i = 0; i < count; i++)
            {
                effects.Add(new PotionEffect((VitalKind)ReadByte(), ReadInt32(), ReadInt32()));
            }

            return effects.MoveToImmutable();
        }

        internal ImmutableArray<LootEntry> ReadDrops()
        {
            var count = checked((int)ReadUInt32());
            var drops = ImmutableArray.CreateBuilder<LootEntry>(count);
            for (var i = 0; i < count; i++)
            {
                drops.Add(new LootEntry(
                    new ContentId<ItemDefinition>(ReadGuid()),
                    ReadInt32(),
                    ReadInt32(),
                    ReadInt32()));
            }

            return drops.MoveToImmutable();
        }

        internal ImmutableArray<ShopItem> ReadShopItems()
        {
            var count = checked((int)ReadUInt32());
            var items = ImmutableArray.CreateBuilder<ShopItem>(count);
            for (var i = 0; i < count; i++)
            {
                items.Add(new ShopItem(
                    new ContentId<ItemDefinition>(ReadGuid()),
                    ReadInt32(),
                    ReadInt32()));
            }

            return items.MoveToImmutable();
        }

        internal ImmutableArray<TilesetTile> ReadTilesetTiles()
        {
            var count = checked((int)ReadUInt32());
            var tiles = ImmutableArray.CreateBuilder<TilesetTile>(count);
            for (var i = 0; i < count; i++)
            {
                tiles.Add(new TilesetTile
                {
                    Index = ReadInt32(),
                    SourceX = ReadInt32(),
                    SourceY = ReadInt32(),
                    Width = ReadInt32(),
                    Height = ReadInt32(),
                    Blocked = ReadBool(),
                    Flags = (TileFlags)ReadByte(),
                });
            }

            return tiles.MoveToImmutable();
        }

        private ReadOnlySpan<byte> Slice(int count)
        {
            if (count < 0 || (long)_offset + count > _payload.Length)
            {
                throw new InvalidDataException($"A section payload ends before a declared field at offset {_offset}.");
            }

            var value = _payload.Slice(_offset, count);
            _offset += count;
            return value;
        }
    }
}
