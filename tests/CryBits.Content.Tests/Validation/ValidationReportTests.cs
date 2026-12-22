using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the validation report contract and the validator's global behavior.</summary>
public sealed class ValidationReportTests
{
    /// <summary>The fixture snapshot is valid and produces no diagnostic at all.</summary>
    [Fact]
    public void Valid_fixture_snapshot_is_valid_and_silent()
    {
        var snapshot = ValidationTestData.CreateSnapshot();

        var report = ContentValidator.Validate(snapshot);

        Assert.True(report.IsValid);
        Assert.False(report.HasErrors);
        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(0, report.WarningCount);
        Assert.Empty(report.Diagnostics);
    }

    /// <summary>The empty snapshot is valid.</summary>
    [Fact]
    public void Empty_snapshot_is_valid()
    {
        var report = ContentValidator.Validate(ContentSnapshot.Empty);

        Assert.True(report.IsValid);
        Assert.Empty(report.Diagnostics);
    }

    /// <summary>A null snapshot is a caller error and is rejected.</summary>
    [Fact]
    public void Null_snapshot_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => ContentValidator.Validate(null!));
    }

    /// <summary>The report exposes error and warning counts with a consistent validity flag.</summary>
    [Fact]
    public void Report_exposes_counts_and_validity()
    {
        var entries = ValidationTestData.CreateEntries()
            .SetItem(ValidationTestData.ItemNameKey, " ");

        var snapshot = ValidationTestData.CreateSnapshot(
            items: [ValidationTestData.CreateItem() with { Icon = ValidationTestData.UnknownAssetId }],
            localization: ValidationTestData.CreateLocalization(entries));

        var report = ContentValidator.Validate(snapshot);

        Assert.False(report.IsValid);
        Assert.True(report.HasErrors);
        Assert.Equal(1, report.ErrorCount);
        Assert.Equal(1, report.WarningCount);
        Assert.Equal(2, report.Diagnostics.Count);
        Assert.Equal(DiagnosticSeverity.Error, report.Diagnostics[0].Severity);
        Assert.Equal(DiagnosticSeverity.Warning, report.Diagnostics[1].Severity);
    }

    /// <summary>Multiple diagnostics are ordered by severity, then code, then source.</summary>
    [Fact]
    public void Diagnostics_are_ordered_by_severity_then_code_then_source()
    {
        var entries = ValidationTestData.CreateEntries().Remove(ValidationTestData.ItemNameKey);

        var snapshot = ValidationTestData.CreateSnapshot(
            classes: [ValidationTestData.CreateClass() with { StartingItems = [] }],
            items:
            [
                ValidationTestData.CreateItem() with
                {
                    Icon = ValidationTestData.UnknownAssetId,
                    Kind = (ItemKind)99,
                    Price = -5,
                },
            ],
            npcs:
            [
                ValidationTestData.CreateNpc() with
                {
                    Drops = [new LootEntry(ValidationTestData.ItemId, 2000, 5, 1)],
                },
            ],
            localization: ValidationTestData.CreateLocalization(entries));

        var report = ContentValidator.Validate(snapshot);

        Assert.True(report.ErrorCount >= 5);
        ValidationAssertions.AssertCanonicalOrder(report.Diagnostics);

        var codes = report.Diagnostics.Select(diagnostic => diagnostic.Code).ToList();
        Assert.Contains(ValidationCodes.MissingAsset, codes);
        Assert.Contains(ValidationCodes.UndefinedEnum, codes);
        Assert.Contains(ValidationCodes.InvalidLimit, codes);
        Assert.Contains(ValidationCodes.InvalidLootChance, codes);
        Assert.Contains(ValidationCodes.InvalidLootRange, codes);
        Assert.Contains(ValidationCodes.MissingKey, codes);
    }

    /// <summary>Validation is deterministic: the same snapshot yields the same ordered diagnostics.</summary>
    [Fact]
    public void Repeated_validation_is_deterministic()
    {
        var snapshot = ValidationTestData.CreateSnapshot(
            items: [ValidationTestData.CreateItem() with { Icon = ValidationTestData.UnknownAssetId, MaxStack = 0 }],
            npcs:
            [
                ValidationTestData.CreateNpc() with
                {
                    Shop = ValidationTestData.UnknownShopId,
                    Drops = [new LootEntry(ValidationTestData.UnknownItemId, 0, 0, 0)],
                },
            ]);

        var first = ContentValidator.Validate(snapshot);
        var second = ContentValidator.Validate(snapshot);

        Assert.Equal(first.Diagnostics, second.Diagnostics);
        Assert.Equal(first.ErrorCount, second.ErrorCount);
        Assert.Equal(first.WarningCount, second.WarningCount);
    }

    /// <summary>Validation never mutates the snapshot it reads.</summary>
    [Fact]
    public void Validation_does_not_mutate_the_snapshot()
    {
        var snapshot = ValidationTestData.CreateSnapshot();
        var definitions = snapshot.Definitions;
        var maps = snapshot.Maps;
        var assets = snapshot.Assets;
        var localization = snapshot.Localization;
        var itemCount = definitions.Items.Count;
        var item = definitions.Items.Get(ValidationTestData.ItemId);
        var map = maps.Get(ValidationTestData.FirstMapId);

        _ = ContentValidator.Validate(snapshot);

        Assert.Same(definitions, snapshot.Definitions);
        Assert.Same(maps, snapshot.Maps);
        Assert.Same(assets, snapshot.Assets);
        Assert.Same(localization, snapshot.Localization);
        Assert.Equal(itemCount, snapshot.Definitions.Items.Count);
        Assert.Same(item, snapshot.Definitions.Items.Get(ValidationTestData.ItemId));
        Assert.Same(map, snapshot.Maps.Get(ValidationTestData.FirstMapId));
    }

    /// <summary>Definitions holding default arrays, garbage enums, and extreme bounds never throw.</summary>
    [Fact]
    public void Invalid_data_inside_definitions_never_throws()
    {
        var entries = ValidationTestData.CreateEntries()
            .SetItem(ValidationTestData.ItemNameKey, null!);

        var snapshot = ValidationTestData.CreateSnapshot(
            classes:
            [
                ValidationTestData.CreateClass() with
                {
                    Name = default,
                    Description = null,
                    StartingItems = default,
                    StartDirection = (CryBits.Core.Math.Direction)42,
                    AllowedGenders = 0,
                },
            ],
            items:
            [
                ValidationTestData.CreateItem() with
                {
                    Icon = default,
                    Modifiers = default,
                    PotionEffects = default,
                    Kind = (ItemKind)(-1),
                },
            ],
            npcs:
            [
                ValidationTestData.CreateNpc() with
                {
                    Drops = default,
                    Behavior = (NpcBehavior)77,
                    AggroRangeTiles = int.MinValue,
                    MovementSpeed = -1,
                    RespawnSeconds = -100,
                },
            ],
            shops: [ValidationTestData.CreateShop() with { Items = default }],
            tilesets:
            [
                ValidationTestData.CreateTileset() with
                {
                    Tiles = default,
                    TileWidth = 0,
                    Texture = default,
                },
            ],
            maps:
            [
                ValidationTestData.CreateFirstMap(
                    ValidationTestData.CreateFirstDefinition() with
                    {
                        Bounds = new CryBits.Core.Math.TileRect(0, 0, int.MaxValue, int.MaxValue),
                        AssetPalette = default,
                        Spawns = default,
                        Npcs = default,
                        Warps = default,
                        Name = default,
                    }),
                ValidationTestData.CreateSecondMap(),
            ],
            assets:
            [
                .. ValidationTestData.CreateAssets(),
                new CryBits.Content.Assets.AssetDescriptor(
                    ValidationTestData.UnknownAssetId,
                    CryBits.Content.Assets.AssetKind.Animation,
                    CryBits.Core.Hashing.ContentHash.FromUtf8("garbage"),
                    0,
                    0,
                    0,
                    0,
                    0,
                    [new CryBits.Content.Assets.AnimationFrame(0, 0, 32, 32, 4)]),
            ],
            localization: ValidationTestData.CreateLocalization(entries));

        var report = ContentValidator.Validate(snapshot);

        Assert.False(report.IsValid);
        ValidationAssertions.AssertCanonicalOrder(report.Diagnostics);
        ValidationAssertions.AssertContains(report, ValidationCodes.MissingName);
        ValidationAssertions.AssertContains(report, ValidationCodes.UndefinedEnum);
        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidLimit);
        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidDescriptor);
        ValidationAssertions.AssertContains(report, ValidationCodes.MissingAsset);
    }

    /// <summary>The snapshot catalogs are unchanged after a failing validation.</summary>
    [Fact]
    public void Failing_validation_leaves_the_catalogs_intact()
    {
        var snapshot = ValidationTestData.CreateSnapshot(
            localization: ValidationTestData.CreateLocalization(
                ValidationTestData.CreateEntries().Remove(ValidationTestData.ItemNameKey)));

        var report = ContentValidator.Validate(snapshot);

        Assert.False(report.IsValid);
        Assert.Equal(13, snapshot.Localization.Locales["en"].Count);
        Assert.False(snapshot.Localization.HasKey(ValidationTestData.ItemNameKey));
        Assert.Equal(1, snapshot.Definitions.Items.Count);
    }

    /// <summary>The report exposes its diagnostics through a read-only list.</summary>
    [Fact]
    public void Diagnostics_collection_is_read_only()
    {
        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(
                items: [ValidationTestData.CreateItem() with { Icon = ValidationTestData.UnknownAssetId }]));

        var diagnostics = Assert.IsAssignableFrom<IList<Diagnostic>>(report.Diagnostics);

        Assert.True(diagnostics.IsReadOnly);
        Assert.Throws<NotSupportedException>(
            () => diagnostics.Add(new Diagnostic("content.test", DiagnosticSeverity.Error, "message")));
    }
}
