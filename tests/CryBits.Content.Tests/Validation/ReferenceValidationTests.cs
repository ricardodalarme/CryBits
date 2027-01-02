using CryBits.Content.Definitions.Items;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the cross-catalog reference diagnostic codes.</summary>
public sealed class ReferenceValidationTests
{
    /// <summary>A class starting item that does not resolve is reported.</summary>
    [Fact]
    public void Missing_start_item_is_reported()
    {
        var definition = ValidationTestData.CreateClass() with
        {
            StartingItems = [new ItemStackDefinition(ValidationTestData.UnknownItemId, 1)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingStartItem,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}")
        );
    }

    /// <summary>An NPC loot entry that references a missing item is reported.</summary>
    [Fact]
    public void Missing_item_reference_is_reported()
    {
        var definition = ValidationTestData.CreateNpc() with
        {
            Drops = [new LootEntry(ValidationTestData.UnknownItemId, 500, 1, 1)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [definition]));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingItem);
    }

    /// <summary>An item required class that does not resolve is reported.</summary>
    [Fact]
    public void Missing_class_reference_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { RequiredClass = ValidationTestData.UnknownClassId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingClass,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>A map NPC placement that references a missing NPC is reported.</summary>
    [Fact]
    public void Missing_npc_reference_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Npcs = [new NpcPlacement(ValidationTestData.UnknownNpcId, new TilePosition(8, 8))],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingNpc);
    }

    /// <summary>An NPC shop that does not resolve is reported.</summary>
    [Fact]
    public void Missing_shop_reference_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with { Shop = ValidationTestData.UnknownShopId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingShop);
    }

    /// <summary>A warp destination map that does not resolve is reported.</summary>
    [Fact]
    public void Missing_map_reference_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(12, 12),
                    new WarpTarget(ValidationTestData.UnknownMapId, new TilePosition(1, 1), Direction.Up)
                ),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingMap,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/warp/12,12")
        );
    }

    /// <summary>An asset reference that does not resolve is reported.</summary>
    [Fact]
    public void Missing_asset_reference_is_reported()
    {
        var tileset = ValidationTestData.CreateTileset() with { Texture = ValidationTestData.UnknownAssetId };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingAsset,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"tileset/{ValidationTestData.TilesetId.Value:D}")
        );
    }

    /// <summary>A map palette asset that does not resolve is reported.</summary>
    [Fact]
    public void Missing_palette_asset_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette = [Core.Ids.AssetId.Empty, ValidationTestData.UnknownAssetId],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingAsset,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}")
        );
    }

    /// <summary>Tiles on a layer the map does not list are reported.</summary>
    [Fact]
    public void Tiles_on_an_unknown_layer_are_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var chunk = ValidationTestData.CreateChunkForDefinition(
            definition,
            new ChunkCoord(0, 0),
            ground: ValidationTestData.CreateLayer(1)
        );
        var renumbered = definition with
        {
            Layers = [definition.Layers[0] with { Id = new MapLayerId(7) }, definition.Layers[1]],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(renumbered, [chunk]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidMapLayers, DiagnosticSeverity.Error);
    }

    /// <summary>A layer list without a fringe layer is reported.</summary>
    [Fact]
    public void A_map_without_a_fringe_layer_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        definition = definition with { Layers = [definition.Layers[0]] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidMapLayers, DiagnosticSeverity.Error);
    }

    /// <summary>Slot 0 is the see-through cell of every layer.</summary>
    [Fact]
    public void A_picture_in_palette_slot_zero_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette = [ValidationTestData.TilesetTextureAssetId],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidPaletteSlotZero, DiagnosticSeverity.Error);
    }

    /// <summary>An empty palette slot means "nothing here" and is not a missing asset.</summary>
    [Fact]
    public void Empty_palette_slot_is_accepted()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette = [Core.Ids.AssetId.Empty, ValidationTestData.TilesetTextureAssetId],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.MissingAsset);
    }

    /// <summary>A tile index equal to the palette length is outside the palette.</summary>
    [Fact]
    public void Palette_index_equal_to_the_palette_length_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var layer = ValidationTestData.CreateLayer((ushort)definition.AssetPaletteLength);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidPaletteIndex,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/0,0")
        );
    }

    /// <summary>A populated layer on a map with an empty palette reports its first index.</summary>
    [Fact]
    public void Empty_palette_with_a_populated_layer_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with { AssetPalette = [] };
        var layer = ValidationTestData.CreateLayer(1);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidPaletteIndex, DiagnosticSeverity.Error);
    }

    /// <summary>The final palette entry is a valid index.</summary>
    [Fact]
    public void Last_valid_palette_index_is_accepted()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette =
            [
                Core.Ids.AssetId.Empty,
                ValidationTestData.TilesetTextureAssetId,
                ValidationTestData.IconAssetId,
            ],
        };

        var layer = ValidationTestData.CreateLayer(2);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertDoesNotContain(report, ValidationCodes.InvalidPaletteIndex);
    }

    /// <summary>Repeated invalid indices in one layer collapse into a single diagnostic.</summary>
    [Fact]
    public void Duplicate_palette_indices_in_one_layer_are_reported_once()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var layer = ValidationTestData.CreateLayer(7);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        var count = report.Diagnostics.Count(diagnostic => diagnostic.Code == ValidationCodes.InvalidPaletteIndex);
        Assert.Equal(1, count);
    }

    /// <summary>Palette diagnostics are ordered by their chunk source.</summary>
    [Fact]
    public void Palette_diagnostics_are_ordered_by_chunk_source()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var layer = ValidationTestData.CreateLayer(7);
        var chunks = new[]
        {
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(1, 0), ground: layer),
            ValidationTestData.CreateChunkForDefinition(definition, new ChunkCoord(0, 0), ground: layer),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        var sources = report
            .Diagnostics.Where(diagnostic => diagnostic.Code == ValidationCodes.InvalidPaletteIndex)
            .Select(diagnostic => diagnostic.Source)
            .ToList();

        Assert.Equal(
            [
                FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/0,0"),
                FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/1,0"),
            ],
            sources
        );
        ValidationAssertions.AssertCanonicalOrder(report.Diagnostics);
    }

    [Fact]
    public void Minimap_picture_must_exist_and_be_a_texture()
    {
        var valid = ValidationTestData.CreateFirstDefinition() with
        {
            Minimap = new MapMinimap(enabled: true, ValidationTestData.TilesetTextureAssetId),
        };
        Assert.Empty(ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(valid)).Diagnostics);

        var missing = ValidationTestData.CreateFirstDefinition() with
        {
            Minimap = new MapMinimap(enabled: true, ValidationTestData.UnknownAssetId),
        };
        var missingReport = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(missing));
        Assert.Contains(missingReport.Diagnostics, d => d.Code == ValidationCodes.MissingAsset);

        var music = ValidationTestData.CreateFirstDefinition() with
        {
            Minimap = new MapMinimap(enabled: true, ValidationTestData.MusicAssetId),
        };
        var musicReport = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(music));
        Assert.Contains(musicReport.Diagnostics, d => d.Code == ValidationCodes.InvalidDescriptor);
    }
}
