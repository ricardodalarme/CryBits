using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using CryBits.Content.Assets;
using CryBits.Content.Bundles;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Content.Reading;
using CryBits.Content.Rules;
using CryBits.Content.Validation;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests;

/// <summary>
/// Pins the runtime bundle decoder to the compiler: a compiled fixture must decode into the same
/// catalogs, and malformed input must produce a structured failure instead of an exception.
/// </summary>
/// <remarks>
/// <para>
/// The parity test compiles the shared authoring fixture, decodes the produced bundle, and compares every
/// catalog the snapshot carries. Chunk payloads are re-encoded with the compiler codec and compared byte
/// for byte, which proves the runtime chunk reader is the exact inverse of the writer.
/// </para>
/// <para>
/// The malformed matrix rebuilds bundles whose section payloads are individually corrupted, so each
/// decode path is exercised against a container whose section digest and Merkle root are still valid. A
/// failure therefore comes from the section reader, not from the container reader.
/// </para>
/// </remarks>
public sealed class ContentBundleSnapshotReaderTests
{
    /// <summary>The fixture compiles and decodes back into the same content.</summary>
    [Fact]
    public void Read_round_trips_the_compiled_fixture()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            files.Authoring[CompilerTestWorkspace.UiPath] = $$"""{"id":"{{CompilerTestWorkspace.UiDocumentId}}"}""";
            AddSecondChunk(files);
        });
        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, Describe(decoded.Error));
        Assert.Equal(CompilerTestWorkspace.Revision, decoded.Revision);
        Assert.Equal(result.SchemaHash, decoded.SchemaHash);
        Assert.Equal(result.BundleHash, decoded.BundleHash);
        Assert.NotNull(decoded.Snapshot);
        Assert.NotNull(decoded.Metadata);
        Assert.Equal(ContentBundleFormat.CurrentVersion, decoded.Metadata.FormatVersion);
        Assert.Equal(ContentSchemaVersion.Current.Value, decoded.Metadata.SchemaVersion);
        Assert.Equal(0, decoded.Metadata.ErrorCount);
        Assert.Equal(0, decoded.Metadata.WarningCount);

        var snapshot = decoded.Snapshot;
        Assert.Equal(ContentSchemaVersion.Current, snapshot.SchemaVersion);

        AssertDefinitions(snapshot.Definitions);
        AssertMaps(snapshot.Maps, bytes, result.SchemaHash);
        Assert.Equal(GameRules.Default, snapshot.Rules);
        AssertLocalization(snapshot.Localization);
        AssertAssets(snapshot.Assets);
        AssertUiDocuments(decoded.UiDocuments);
    }

    /// <summary>A map without an explicit zone defaults to its own map identity (ADR-073).</summary>
    [Fact]
    public void Read_defaults_a_map_without_a_zone_to_the_map_id()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.FirstMapPath] = files
                .Authoring[CompilerTestWorkspace.FirstMapPath]
                .Replace($"\"zone\": \"{CompilerTestWorkspace.ZoneId}\",", string.Empty, StringComparison.Ordinal)
        );
        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, Describe(decoded.Error));
        var first = decoded.Snapshot!.Maps.Get(new MapId(CompilerTestWorkspace.FirstMapId));
        Assert.Equal(new ZoneId(CompilerTestWorkspace.FirstMapId), first.Definition.Zone);
        var second = decoded.Snapshot.Maps.Get(new MapId(CompilerTestWorkspace.SecondMapId));
        Assert.Equal(new ZoneId(CompilerTestWorkspace.ZoneId), second.Definition.Zone);
    }

    /// <summary>The decode result reports the bundle digests the caller can verify independently.</summary>
    [Fact]
    public void Read_returns_the_digest_of_the_bundle_bytes()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, Describe(decoded.Error));
        Assert.Equal(ContentHash.From(bytes), decoded.BundleHash);
    }

    /// <summary>The empty input is a container failure, not an exception.</summary>
    [Fact]
    public void Read_rejects_empty_input()
    {
        var decoded = ContentBundleSnapshotReader.Read([], ContentHash.Empty);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.BundleInvalid, decoded.Error!.Value.Code);
        Assert.Null(decoded.Snapshot);
    }

    /// <summary>A truncated bundle is reported as a container failure.</summary>
    [Fact]
    public void Read_rejects_a_truncated_bundle()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes[..(bytes.Length / 2)], result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.BundleInvalid, decoded.Error!.Value.Code);
    }

    /// <summary>Trailing bytes past the footer are rejected.</summary>
    [Fact]
    public void Read_rejects_trailing_bytes()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var extended = new byte[bytes.Length + 1];
        bytes.CopyTo(extended, 0);

        var decoded = ContentBundleSnapshotReader.Read(extended, result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.BundleInvalid, decoded.Error!.Value.Code);
    }

    /// <summary>A bundle compiled for another schema is rejected before any section is decoded.</summary>
    [Fact]
    public void Read_rejects_a_schema_mismatch()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, _) = workspace.CompileToBytes();
        var otherSchema = ContentSchemaIdentity.Compute(
            new ContentSchemaVersion(ContentSchemaVersion.Current.Value + 1)
        );

        var decoded = ContentBundleSnapshotReader.Read(bytes, otherSchema);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.BundleInvalid, decoded.Error!.Value.Code);
    }

    /// <summary>An activation for a different revision is refused.</summary>
    [Fact]
    public void Read_rejects_a_revision_mismatch()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var otherRevision = new ContentRevision(Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000f"));

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash, otherRevision);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.RevisionMismatch, decoded.Error!.Value.Code);
        Assert.Null(decoded.Snapshot);
    }

    /// <summary>A bundle that is missing a required section cannot be activated.</summary>
    [Fact]
    public void Read_rejects_a_missing_section()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var bundle = ReadBundle(bytes, result.SchemaHash);
        var reduced = new ContentBundle(
            bundle.Revision,
            bundle.SchemaHash,
            bundle.Sections.RemoveAll(static section => section.Id == ContentSectionId.Localization)
        );

        var decoded = ContentBundleSnapshotReader.Read(ContentBundleWriter.Write(reduced), result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.MissingSection, decoded.Error!.Value.Code);
        Assert.Equal(ContentSectionId.Localization, decoded.Error!.Value.Section);
    }

    /// <summary>Every malformed section fails structurally and keeps no snapshot.</summary>
    /// <param name="section">The section to corrupt.</param>
    /// <param name="mutate">The mutation applied to the section payload.</param>
    /// <param name="expected">
    /// The expected error code: a section failure for a corrupt payload, a metadata mismatch when the
    /// metadata disagrees with the decoded catalogs.
    /// </param>
    [Theory]
    [MemberData(nameof(MalformedSections))]
    public void Read_reports_malformed_sections(
        ContentSectionId section,
        Func<byte[], byte[]> mutate,
        ContentSnapshotReadErrorCode expected
    )
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var corrupted = RewriteSection(bytes, result.SchemaHash, section, mutate);

        var decoded = ContentBundleSnapshotReader.Read(corrupted, result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(expected, decoded.Error!.Value.Code);
        Assert.False(string.IsNullOrWhiteSpace(decoded.Error!.Value.Message));
        Assert.Null(decoded.Snapshot);
        Assert.Empty(decoded.UiDocuments);
    }

    /// <summary>A bundle with an old definitions section layout reports the unsupported version.</summary>
    [Fact]
    public void Read_rejects_the_old_definitions_section_version()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var corrupted = RewriteSection(bytes, result.SchemaHash, ContentSectionId.Definitions, static payload =>
            Set(payload, 4, 1)
        );

        var decoded = ContentBundleSnapshotReader.Read(corrupted, result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.MalformedSection, decoded.Error!.Value.Code);
        Assert.Equal(ContentSectionId.Definitions, decoded.Error!.Value.Section);
        Assert.Contains("definitions section version 1", decoded.Error!.Value.Message, StringComparison.Ordinal);
    }

    /// <summary>The malformed-input matrix.</summary>
    public static TheoryData<ContentSectionId, Func<byte[], byte[]>, ContentSnapshotReadErrorCode> MalformedSections =>
        new()
        {
            {
                ContentSectionId.Definitions,
                static payload => Set(payload, 4, 1),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Definitions,
                static payload => Set(payload, 8, 0xFF),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Maps,
                static payload => Set(payload, 4, 9),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Maps,
                static payload => Truncate(payload, 1),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Rules,
                static payload => Truncate(payload, 3),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Localization,
                static payload => Truncate(payload, 2),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.UiDocuments,
                static payload => Set(payload, 8, 0xFF),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Assets,
                static payload => Set(payload, 4, 3),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Assets,
                static payload => Truncate(payload, 4),
                ContentSnapshotReadErrorCode.MalformedSection
            },
            {
                ContentSectionId.Metadata,
                static payload => Set(payload, 9, (byte)(payload[9] ^ 1)),
                ContentSnapshotReadErrorCode.MetadataMismatch
            },
            {
                ContentSectionId.Metadata,
                // The schema version is the four bytes after the header.
                static payload =>
                    Set(Set(Set(Set(payload, 8, 0), 9, 0), 10, 0), 11, 0),
                ContentSnapshotReadErrorCode.MalformedSection
            },
        };

    /// <summary>An autotile layout value outside the enum is a malformed definitions section.</summary>
    [Fact]
    public void Read_rejects_an_undefined_autotile_layout()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => AddAutotile(files, "water-zzz"));
        var (bytes, result) = workspace.CompileToBytes();
        var corrupted = RewriteSection(bytes, result.SchemaHash, ContentSectionId.Definitions, payload =>
            ChangeAutotileLayout(payload, "\"water-zzz\"")
        );

        var decoded = ContentBundleSnapshotReader.Read(corrupted, result.SchemaHash);

        Assert.True(decoded.IsFailure);
        Assert.Equal(ContentSnapshotReadErrorCode.MalformedSection, decoded.Error!.Value.Code);
        Assert.Contains("layout", decoded.Error!.Value.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An autotile whose declared tile count disagrees with its layout is refused by the validator the server runs on a loaded bundle.</summary>
    [Fact]
    public void A_loaded_autotile_with_the_wrong_tile_count_does_not_validate()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => AddAutotile(files, "water-zzz"));
        var (bytes, result) = workspace.CompileToBytes();
        var corrupted = RewriteSection(bytes, result.SchemaHash, ContentSectionId.Definitions, payload =>
            ChangeAutotileLayout(payload, "\"blob47\"")
        );

        var decoded = ContentBundleSnapshotReader.Read(corrupted, result.SchemaHash);

        Assert.False(decoded.IsFailure, Describe(decoded.Error));
        Assert.Contains(ContentValidator.Validate(decoded.Snapshot!).Diagnostics, diagnostic =>
            diagnostic.Message.Contains("needs 47 tiles", StringComparison.Ordinal)
        );
    }

    private static string Describe(ContentSnapshotReadError? error) =>
        error is not { } value
            ? "success"
            : $"{value.Code} in {value.Section?.ToString() ?? "bundle"} at {value.Offset?.ToString() ?? "?"}: {value.Message}";

    /// <summary>Rules decode with distinct non-default tunables; the default values are not assumed.</summary>
    [Fact]
    public void Read_decodes_non_default_rules()
    {
        var expected = new GameRules(
            new MovementRules(48, 96, 5, 3),
            new CombatRules(7, 2, 25, 1750, 5, 2, 10, 2),
            new VitalsRules(20, 2, 3),
            new ProgressionRules(250, 175, 80, 4, 60),
            new LootRules(850),
            new ShopRules(900, 400)
        );

        using var workspace = CompilerTestWorkspace.Create(files => files.Authoring["rules.json"] = NonDefaultRules());
        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, Describe(decoded.Error));
        Assert.Equal(expected, decoded.Snapshot!.Rules);
    }

    /// <summary>Adds a second authored chunk so chunk parity covers more than one coordinate.</summary>
    /// <param name="files">The fixture files to extend.</param>
    private static void AddSecondChunk(WorkspaceFiles files)
    {
        var map = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.FirstMapPath])!;
        var chunks = map["chunks"]!.AsArray();
        var added = JsonNode.Parse(chunks[0]!.ToJsonString())!;
        added["x"] = 1;
        added["y"] = 0;
        chunks.Add(added);
        files.Authoring[CompilerTestWorkspace.FirstMapPath] = map.ToJsonString();
    }

    /// <summary>A complete rules document whose values differ from every default.</summary>
    /// <returns>The rules JSON.</returns>
    private static string NonDefaultRules() => /*lang=json,strict*/
        """
        {
          "fallbackLocale": "en",
          "movement": {
            "walkUnitsPerTick": 48,
            "runUnitsPerTick": 96,
            "diagonalCostNumerator": 5,
            "diagonalCostDenominator": 3
          },
          "combat": {
            "baseDamage": 7,
            "defenseScale": 2,
            "criticalChancePerMille": 25,
            "criticalMultiplierPerMille": 1750,
            "attackWindUpTicks": 5,
            "attackHitTicks": 2,
            "attackRecoveryTicks": 10,
            "attackRangeTiles": 2
          },
          "vitals": {
            "regenIntervalTicks": 20,
            "hpPerRegen": 2,
            "mpPerRegen": 3
          },
          "progression": {
            "baseExperience": 250,
            "experienceGrowthPerMille": 175,
            "maxLevel": 80,
            "statPointsPerLevel": 4,
            "partySharePercent": 60
          },
          "loot": {
            "globalChanceMultiplierPerMille": 850
          },
          "shops": {
            "buyMultiplierPerMille": 900,
            "sellMultiplierPerMille": 400
          }
        }
        """;

    private static byte[] Set(byte[] payload, int index, byte value)
    {
        payload[index] = value;
        return payload;
    }

    private static void AddAutotile(WorkspaceFiles files, string name)
    {
        var path = CompilerTestWorkspace.DefinitionsPath;
        var tiles = string.Join(",", Enumerable.Repeat(0, 16));
        files.Authoring[path] = files
            .Authoring[path]
            .Replace(
                "\"tileHeight\": 32,",
                $"\"tileHeight\": 32,\n              \"autotiles\": [ {{ \"name\": \"{name}\", \"layout\": \"sixteen\", \"tiles\": [{tiles}] }} ],",
                StringComparison.Ordinal
            );
    }

    // The section is an eight byte header and the records as JSON; this writes another layout into the autotile.
    private static byte[] ChangeAutotileLayout(byte[] payload, string layout)
    {
        var json = JsonNode.Parse(payload.AsSpan(8))!;
        var autotile = json["tilesets"]!
            .AsArray()
            .SelectMany(tileset => tileset!["autotiles"]?.AsArray() ?? [])
            .Single(found => (string?)found!["name"] == "water-zzz")!;
        autotile["layout"] = JsonNode.Parse(layout);
        return [.. payload[..8], .. Encoding.UTF8.GetBytes(json.ToJsonString())];
    }

    private static byte[] Truncate(byte[] payload, int bytes) => payload[..^bytes];

    private static ContentBundle ReadBundle(byte[] bytes, ContentHash schemaHash)
    {
        var read = ContentBundleReader.Read(bytes, schemaHash);
        Assert.True(read.Success, read.Error?.Message);
        return read.Bundle!;
    }

    private static byte[] RewriteSection(
        byte[] bytes,
        ContentHash schemaHash,
        ContentSectionId id,
        Func<byte[], byte[]> mutate
    )
    {
        var bundle = ReadBundle(bytes, schemaHash);
        var sections = ImmutableArray.CreateBuilder<ContentSection>(bundle.Sections.Length);
        foreach (var section in bundle.Sections)
        {
            if (section.Id != id)
            {
                sections.Add(section);
                continue;
            }

            var payload = mutate(section.Payload.ToArray());
            sections.Add(new ContentSection(section.Id, section.Version, payload, section.Compress));
        }

        return ContentBundleWriter.Write(
            new ContentBundle(bundle.Revision, bundle.SchemaHash, sections.MoveToImmutable())
        );
    }

    private static void AssertDefinitions(DefinitionSet definitions)
    {
        Assert.Equal(1, definitions.Classes.Count);
        var classDefinition = definitions.Classes.All[0];
        Assert.Equal(CompilerTestWorkspace.ClassId, classDefinition.Id.Value);
        Assert.Equal("class.warrior.name", classDefinition.Name.Value);
        Assert.Equal("class.warrior.description", classDefinition.Description!.Value.Value);
        Assert.Equal(CompilerTestWorkspace.SpriteAssetId, classDefinition.Sprite.Value);
        Assert.Null(classDefinition.FemaleSprite);
        Assert.Equal(Gender.Unisex, classDefinition.AllowedGenders);
        Assert.Equal(new StatBlock(5, 4, 3, 2, 1), classDefinition.BaseStats);
        Assert.Equal(new Vitals(100, 50, 100, 50), classDefinition.BaseVitals);
        Assert.Single(classDefinition.StartingItems);
        Assert.Equal(CompilerTestWorkspace.ItemId, classDefinition.StartingItems[0].Item.Value);
        Assert.Equal(3, classDefinition.StartingItems[0].Amount);
        Assert.Equal(CompilerTestWorkspace.FirstMapId, classDefinition.StartMap.Value);
        Assert.Equal(new TilePosition(10, 10), classDefinition.StartPosition);
        Assert.Equal(Direction.Down, classDefinition.StartDirection);

        Assert.Equal(1, definitions.Items.Count);
        var item = definitions.Items.All[0];
        Assert.Equal(CompilerTestWorkspace.ItemId, item.Id.Value);
        Assert.Equal("item.potion.name", item.Name.Value);
        Assert.Equal(CompilerTestWorkspace.IconAssetId, item.Icon.Value);
        Assert.Equal(ItemKind.Consumable, item.Kind);
        Assert.True(item.Stackable);
        Assert.Equal(99, item.MaxStack);
        Assert.Null(item.EquipSlot);
        Assert.Null(item.RequiredClass);
        Assert.Equal(25, item.Price);
        Assert.Equal(15, item.PotionExperience);
        Assert.Single(item.Modifiers);
        Assert.Equal(AttributeKind.Intelligence, item.Modifiers[0].Kind);
        Assert.Equal(2, item.Modifiers[0].Amount);
        Assert.Equal(9, item.Effects.Length);
        Assert.Equal(new DamageEffect(10), item.Effects[0]);
        Assert.Equal(new HealEffect(30), item.Effects[1]);
        Assert.Equal(new ChangeVitalEffect(VitalKind.Mp, -5), item.Effects[2]);
        Assert.Equal(
            new GiveItemEffect(new ContentId<ItemDefinition>(CompilerTestWorkspace.ItemId), 1),
            item.Effects[3]
        );
        Assert.Equal(
            new TakeItemEffect(new ContentId<ItemDefinition>(CompilerTestWorkspace.ItemId), 1),
            item.Effects[4]
        );
        Assert.Equal(new GiveExperienceEffect(25), item.Effects[5]);
        Assert.Equal(
            new WarpEffect(new MapId(CompilerTestWorkspace.FirstMapId), new TilePosition(4, 4)),
            item.Effects[6]
        );
        Assert.Equal(new ApplyStatusEffect("burning", 10), item.Effects[7]);
        Assert.Equal(new RemoveStatusEffect("burning"), item.Effects[8]);

        Assert.Equal(1, definitions.Npcs.Count);
        var npc = definitions.Npcs.All[0];
        Assert.Equal(CompilerTestWorkspace.NpcId, npc.Id.Value);
        Assert.Equal(NpcBehavior.Aggressive, npc.Behavior);
        Assert.Equal(new StatBlock(1, 2, 0, 1, 0), npc.Stats);
        Assert.Equal(new Vitals(20, 0, 20, 0), npc.Vitals);
        Assert.Equal(4, npc.AggroRangeTiles);
        Assert.Equal(8, npc.MovementSpeed);
        Assert.Equal(40, npc.ExperienceReward);
        Assert.Single(npc.Drops);
        Assert.Equal(500, npc.Drops[0].ChancePerMille);
        Assert.Equal("npc.slime.dialogue", npc.Dialogue!.Value.Value);
        Assert.Equal(CompilerTestWorkspace.ShopId, npc.Shop!.Value.Value);
        Assert.Equal(30, npc.RespawnSeconds);

        Assert.Equal(1, definitions.Shops.Count);
        var shop = definitions.Shops.All[0];
        Assert.Equal(CompilerTestWorkspace.ShopId, shop.Id.Value);
        Assert.Single(shop.Items);
        Assert.Equal(25, shop.Items[0].BuyPrice);
        Assert.Equal(12, shop.Items[0].SellPrice);

        Assert.Equal(1, definitions.Tilesets.Count);
        var tileset = definitions.Tilesets.All[0];
        Assert.Equal(CompilerTestWorkspace.TilesetId, tileset.Id.Value);
        Assert.Equal(CompilerTestWorkspace.TilesetTextureAssetId, tileset.Texture.Value);
        Assert.Equal(32, tileset.TileWidth);
        Assert.Equal(32, tileset.TileHeight);
        Assert.Equal(2, tileset.Tiles.Length);
        Assert.True(tileset.Tiles[1].Blocked);
        Assert.Equal(TileFlags.FlipX | TileFlags.Autotile, tileset.Tiles[1].Flags);
    }

    private static void AssertMaps(MapCatalog maps, byte[] bundleBytes, ContentHash schemaHash)
    {
        Assert.Equal(2, maps.Count);
        var first = maps.Get(new MapId(CompilerTestWorkspace.FirstMapId));
        Assert.Equal(new ZoneId(CompilerTestWorkspace.ZoneId), first.Definition.Zone);
        Assert.Equal("map.arena.name", first.Definition.Name.Value);
        Assert.Equal(new TileRect(0, 0, 64, 64), first.Definition.Bounds);
        Assert.Equal(CompilerTestWorkspace.MusicAssetId, first.Definition.Environment.Music!.Value.Value);
        Assert.Equal(3, first.Definition.Environment.Darkness);
        Assert.Equal(
            Guid.Parse("5eaa0000-0000-4000-8000-000000000001"),
            first.Definition.Environment.Weather!.Value.Value
        );
        Assert.Null(first.Definition.Environment.FogTexture);
        Assert.Equal(2, first.Definition.AssetPaletteLength);
        Assert.Equal(CompilerTestWorkspace.TilesetTextureAssetId, first.Definition.AssetPalette[1].Value);
        Assert.Equal(1, first.Definition.Revision);
        Assert.Single(first.Definition.Spawns);
        Assert.Equal(SpawnKind.Player, first.Definition.Spawns[0].Kind);
        Assert.Equal(new TilePosition(10, 10), first.Definition.Spawns[0].Position);
        Assert.Single(first.Definition.Npcs);
        Assert.True(first.Definition.Npcs[0].InheritsRespawn);
        Assert.Single(first.Definition.Warps);
        Assert.Equal(CompilerTestWorkspace.SecondMapId, first.Definition.Warps[0].Target.Map.Value);
        Assert.Equal(Direction.Up, first.Definition.Warps[0].Target.Facing);

        Assert.Equal(2, first.Chunks.Count);
        var chunk = first.GetChunk(new ChunkCoord(0, 0));
        Assert.Equal(1, chunk.Revision);
        Assert.Equal(ContentHash.From(MapChunkCodec.Encode(chunk)), chunk.Hash);
        Assert.True(chunk.Collision.IsBlocked(5, 5));
        Assert.Equal(2, chunk.Attributes[TileGeometry.LocalIndex(5, 5)].Light);
        Assert.Equal("trap", chunk.Attributes[TileGeometry.LocalIndex(5, 5)].Trigger);
        Assert.Equal(4, chunk.Attributes.Count);
        Assert.True(first.TryGetChunk(new ChunkCoord(1, 0), out var neighbor));

        // The re-encoded payload must be the exact bytes the bundle carries, which pins the runtime
        // chunk reader to the compiler writer rather than to a plausible reimplementation.
        var section = ReadBundle(bundleBytes, schemaHash)
            .Sections.First(static candidate => candidate.Id == ContentSectionId.Maps);
        var mapsPayload = section.Payload.ToArray();
        foreach (var map in maps.Items)
        {
            foreach (var payload in map.Chunks.Values)
            {
                Assert.Contains(MapChunkCodec.Encode(payload), mapsPayload);
            }
        }

        var second = maps.Get(new MapId(CompilerTestWorkspace.SecondMapId));
        Assert.Equal(2, second.Definition.Revision);
        Assert.Null(second.Definition.Environment.Music);
        Assert.Null(second.Definition.Environment.Weather);
        Assert.Empty(second.Definition.Npcs);
        Assert.Empty(second.Definition.Warps);
        Assert.Single(second.Chunks);
    }

    private static void AssertLocalization(LocalizationSet localization)
    {
        Assert.Equal("en", localization.FallbackLocale);
        Assert.Single(localization.Locales);
        Assert.Equal("Café Potion", localization.Get(new LocalizationKey("item.potion.name")));
        Assert.Equal("Warrior", localization.Get(new LocalizationKey("class.warrior.name")));
        Assert.Equal(13, localization.Locales["en"].Count);
    }

    private static void AssertAssets(AssetCatalog assets)
    {
        // Six authored assets plus the derived texture-atlas page asset the compiler appends.
        Assert.Equal(7, assets.Count);
        var sprite = assets.Get(new AssetId(CompilerTestWorkspace.SpriteAssetId));
        Assert.Equal(AssetKind.Animation, sprite.Kind);
        Assert.Equal(2, sprite.Frames.Length);
        Assert.Equal(4, sprite.Frames[0].DurationTicks);
        Assert.Equal(16, sprite.PivotX);
        Assert.Equal(24, sprite.PivotY);

        var music = assets.Get(new AssetId(CompilerTestWorkspace.MusicAssetId));
        Assert.Equal(AssetKind.Music, music.Kind);
        Assert.Equal(AssetKind.Font, assets.Get(new AssetId(CompilerTestWorkspace.FontAssetId)).Kind);
    }

    private static void AssertUiDocuments(ImmutableArray<ContentUiDocument> documents)
    {
        Assert.Single(documents);
        Assert.Equal(CompilerTestWorkspace.UiDocumentId, documents[0].Id);

        // Canonical JSON of a single-property object is deterministic, so the exact bytes pin the
        // document payload without re-implementing the canonicalizer in the test.
        var payload = Encoding.UTF8.GetString(documents[0].Payload.Span);
        Assert.Equal(FormattableString.Invariant($$"""{"id":"{{CompilerTestWorkspace.UiDocumentId}}"}"""), payload);
    }
}
