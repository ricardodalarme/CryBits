using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the identity and schema diagnostic codes.</summary>
public sealed class IdentityValidationTests
{
    /// <summary>A definition without a name key is rejected.</summary>
    [Fact]
    public void Missing_name_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Name = default };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        var diagnostic = ValidationAssertions.AssertContains(report, ValidationCodes.MissingName);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}"), diagnostic.Source);
    }

    /// <summary>A map without a zone identity is rejected.</summary>
    [Fact]
    public void Empty_zone_identity_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with { Zone = Core.Ids.ZoneId.Empty };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        var diagnostic = ValidationAssertions.AssertContains(report, ValidationCodes.MissingId);
        Assert.Equal(FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}"), diagnostic.Source);
    }

    /// <summary>Duplicate definition identities never reach validation: the catalog rejects them.</summary>
    [Fact]
    public void Duplicate_definition_identities_are_rejected_by_the_catalog()
    {
        var item = ValidationTestData.CreateItem();
        var duplicate = item with { Name = new Content.Localization.LocalizationKey("item.potion.copy") };

        Assert.Throws<ArgumentException>(() =>
            new Content.Catalogs.DefinitionCatalog<ItemDefinition>([item, duplicate])
        );
    }

    /// <summary>An enum field holding an undefined value is rejected.</summary>
    [Fact]
    public void Undefined_enum_value_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Kind = (ItemKind)99 };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>A class starting with no facing is rejected with a clear reason.</summary>
    [Fact]
    public void A_class_starting_with_no_direction_is_reported()
    {
        var hero = ValidationTestData.CreateClass() with { StartDirection = Direction.None };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [hero]));
        var diagnostic = ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}")
        );

        Assert.Contains("None", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("directional area", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A non-positive NPC movement speed is rejected.</summary>
    [Fact]
    public void Non_positive_limit_is_reported()
    {
        var npc = ValidationTestData.CreateNpc() with { MovementSpeed = 0 };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(npcs: [npc]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidLimit,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"npc/{ValidationTestData.NpcId.Value:D}")
        );
    }

    /// <summary>A tileset with two tiles sharing one index is rejected.</summary>
    [Fact]
    public void Duplicate_tileset_index_is_reported()
    {
        var tileset = ValidationTestData.CreateTileset() with
        {
            Tiles =
            [
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(0, 32, 0, 32, 32, true, TileFlags.None),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.DuplicateTilesetIndex,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"tileset/{ValidationTestData.TilesetId.Value:D}")
        );
    }

    /// <summary>An enum flag outside the defined mask is rejected.</summary>
    [Fact]
    public void Undefined_tile_flag_is_reported()
    {
        var tileset = ValidationTestData.CreateTileset() with
        {
            Tiles = [new TilesetTile(0, 0, 0, 32, 32, false, (TileFlags)200)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(report, ValidationCodes.UndefinedEnum);
    }

    /// <summary>An undefined attribute modifier kind is rejected.</summary>
    [Fact]
    public void Undefined_attribute_kind_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Modifiers = [new AttributeModifier((AttributeKind)99, 1)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>An undefined potion vital kind is rejected.</summary>
    [Fact]
    public void Undefined_vital_kind_is_reported()
    {
        var item = ValidationTestData.CreateItem() with { Effects = [new ChangeVitalEffect((VitalKind)99, 10)] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(items: [item]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"item/{ValidationTestData.ItemId.Value:D}")
        );
    }

    /// <summary>An undefined warp target facing is rejected.</summary>
    [Fact]
    public void Undefined_warp_facing_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(12, 12),
                    new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(1, 1), (Direction)99)
                ),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.UndefinedEnum,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/warp/12,12")
        );
    }
}
