using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Validation;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the autotile rule diagnostics of the content validator.</summary>
public sealed class AutotileValidationTests
{
    /// <summary>A valid autotile rule produces no diagnostics.</summary>
    [Fact]
    public void Valid_autotile_produces_no_diagnostics()
    {
        var tileset = ValidationTestData.CreateTileset() with
        {
            Autotiles =
            [
                new AutotileDefinition
                {
                    Name = "grass",
                    Layout = AutotileLayout.Sixteen,
                    Tiles = [.. Enumerable.Repeat(0, 16)],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        Assert.DoesNotContain(report.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.InvalidAutotile);
        Assert.DoesNotContain(report.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.MissingAutotileTile);
    }

    /// <summary>A rule with the wrong number of tiles is rejected.</summary>
    [Fact]
    public void Wrong_tile_count_is_reported()
    {
        var tileset = ValidationTestData.CreateTileset() with
        {
            Autotiles =
            [
                new AutotileDefinition
                {
                    Name = "grass",
                    Layout = AutotileLayout.Blob47,
                    Tiles = [0, 1],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAutotile,
            Core.Diagnostics.DiagnosticSeverity.Error,
            FormattableString.Invariant($"tileset/{ValidationTestData.TilesetId.Value:D}")
        );
    }

    /// <summary>Two autotiles of one tileset cannot share a name.</summary>
    [Fact]
    public void Duplicate_autotile_name_is_reported()
    {
        var rule = new AutotileDefinition
        {
            Name = "water",
            Layout = AutotileLayout.Sixteen,
            Tiles = [.. Enumerable.Repeat(0, 16)],
        };
        var tileset = ValidationTestData.CreateTileset() with { Autotiles = [rule, rule] };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(report, ValidationCodes.InvalidAutotile);
    }

    /// <summary>An autotile that references a tile the tileset does not define is rejected.</summary>
    [Fact]
    public void Unknown_tile_index_is_reported()
    {
        var tiles = Enumerable.Range(0, 16).Select(index => index == 15 ? 99 : index).ToArray();
        var tileset = ValidationTestData.CreateTileset() with
        {
            Autotiles =
            [
                new AutotileDefinition
                {
                    Name = "water",
                    Layout = AutotileLayout.Sixteen,
                    Tiles = [.. tiles],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(report, ValidationCodes.MissingAutotileTile);
    }

    /// <summary>An undefined layout value is reported as an undefined enum.</summary>
    [Fact]
    public void Undefined_layout_is_reported()
    {
        var tileset = ValidationTestData.CreateTileset() with
        {
            Autotiles =
            [
                new AutotileDefinition
                {
                    Name = "water",
                    Layout = (AutotileLayout)99,
                    Tiles = [0],
                },
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(tilesets: [tileset]));

        ValidationAssertions.AssertContains(report, ValidationCodes.UndefinedEnum);
    }

    /// <summary>A tileset autotile is preserved by record equality and validation.</summary>
    [Fact]
    public void Tileset_with_autotiles_round_trips_through_with_expression()
    {
        var autotile = new AutotileDefinition
        {
            Name = "water",
            Layout = AutotileLayout.Blob47,
            Tiles = [.. Enumerable.Range(0, 47)],
        };
        var tileset = ValidationTestData.CreateTileset() with { Autotiles = [autotile] };

        Assert.Single(tileset.Autotiles);
        Assert.Equal(autotile, tileset.Autotiles[0]);
        Assert.False(tileset.HasDuplicateTileIndices());
    }
}
