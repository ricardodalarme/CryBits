using CryBits.Content.Definitions;
using CryBits.Content.Maps;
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
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}"));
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
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}"));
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
                    new WarpTarget(ValidationTestData.UnknownMapId, new TilePosition(1, 1), Direction.Up)),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingMap,
            DiagnosticSeverity.Error,
            FormattableString.Invariant(
                $"map/{ValidationTestData.FirstMapId.Value:D}/warp/12,12"));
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
            FormattableString.Invariant($"tileset/{ValidationTestData.TilesetId.Value:D}"));
    }

    /// <summary>A map palette asset that does not resolve is reported.</summary>
    [Fact]
    public void Missing_palette_asset_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            AssetPalette = [ValidationTestData.UnknownAssetId],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.MissingAsset,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}"));
    }
}
