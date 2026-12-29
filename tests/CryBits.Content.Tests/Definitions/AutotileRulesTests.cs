using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Content.Tests.Definitions;

/// <summary>Verifies the deterministic 16-tile and 47-tile autotile mask rules.</summary>
public sealed class AutotileRulesTests
{
    /// <summary>The 16-tile layout maps the four orthogonal neighbours to slots 0 through 15.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData((byte)AutotileNeighbors.North, 1)]
    [InlineData((byte)AutotileNeighbors.East, 2)]
    [InlineData((byte)AutotileNeighbors.South, 4)]
    [InlineData((byte)AutotileNeighbors.West, 8)]
    [InlineData((byte)(AutotileNeighbors.North | AutotileNeighbors.East), 3)]
    [InlineData((byte)(AutotileNeighbors.East | AutotileNeighbors.South), 6)]
    [InlineData(
        (byte)(AutotileNeighbors.North | AutotileNeighbors.East | AutotileNeighbors.South | AutotileNeighbors.West),
        15
    )]
    public void Sixteen_layout_maps_cardinal_neighbours_to_slots(byte rawMask, int expected)
    {
        Assert.Equal(expected, AutotileRules.PatternIndex(AutotileLayout.Sixteen, rawMask));
    }

    /// <summary>The 16-tile layout ignores diagonals because it only reads the four sides.</summary>
    [Theory]
    [InlineData((byte)AutotileNeighbors.NorthEast, 0)]
    [InlineData((byte)(AutotileNeighbors.North | AutotileNeighbors.NorthEast), 1)]
    [InlineData((byte)(AutotileNeighbors.North | AutotileNeighbors.East | AutotileNeighbors.NorthEast), 3)]
    public void Sixteen_layout_ignores_diagonals(byte rawMask, int expected)
    {
        Assert.Equal(expected, AutotileRules.PatternIndex(AutotileLayout.Sixteen, rawMask));
    }

    /// <summary>The 47 canonical blob masks are unique, ascending, and canonical.</summary>
    [Fact]
    public void Blob47_has_exactly_the_47_canonical_masks()
    {
        var masks = AutotileRules.Blob47Masks;

        Assert.Equal(47, masks.Length);
        Assert.Equal(47, masks.Distinct().Count());
        Assert.Equal([.. masks.Order()], masks);
        Assert.All(masks, mask => Assert.Equal(mask, AutotileRules.Canonicalize(mask)));
        Assert.Equal(0, masks[0]);
        Assert.Equal(255, masks[^1]);
    }

    /// <summary>A diagonal only survives canonicalization when both adjacent sides are present.</summary>
    [Theory]
    [InlineData((byte)AutotileNeighbors.NorthEast, 0)]
    [InlineData((byte)(AutotileNeighbors.NorthEast | AutotileNeighbors.North), 1)]
    [InlineData((byte)(AutotileNeighbors.NorthEast | AutotileNeighbors.East), 4)]
    [InlineData((byte)(AutotileNeighbors.NorthEast | AutotileNeighbors.North | AutotileNeighbors.East), 7)]
    [InlineData((byte)(AutotileNeighbors.SouthEast | AutotileNeighbors.South | AutotileNeighbors.East), 28)]
    [InlineData((byte)(AutotileNeighbors.SouthWest | AutotileNeighbors.South | AutotileNeighbors.West), 112)]
    [InlineData((byte)(AutotileNeighbors.NorthWest | AutotileNeighbors.North | AutotileNeighbors.West), 193)]
    [InlineData(255, 255)]
    public void Blob47_canonicalizes_diagonals_against_their_sides(byte rawMask, int expected)
    {
        Assert.Equal(expected, AutotileRules.Canonicalize(rawMask));
    }

    /// <summary>Every raw mask resolves to a slot whose canonical mask equals the canonicalized input.</summary>
    [Fact]
    public void Blob47_maps_every_raw_mask_to_its_canonical_slot()
    {
        for (var raw = 0; raw < 256; raw++)
        {
            var slot = AutotileRules.PatternIndex(AutotileLayout.Blob47, (byte)raw);
            Assert.InRange(slot, 0, 46);
            Assert.Equal(AutotileRules.Canonicalize((byte)raw), AutotileRules.Blob47Masks[slot]);
        }
    }

    /// <summary>The common edge and corner shapes land on the expected blob slots.</summary>
    [Theory]
    [InlineData((byte)AutotileNeighbors.None, 0)]
    [InlineData((byte)AutotileNeighbors.North, 1)]
    [InlineData((byte)AutotileNeighbors.East, 2)]
    [InlineData((byte)(AutotileNeighbors.North | AutotileNeighbors.East), 3)]
    [InlineData((byte)(AutotileNeighbors.North | AutotileNeighbors.East | AutotileNeighbors.NorthEast), 4)]
    [InlineData(
        (byte)(AutotileNeighbors.North | AutotileNeighbors.East | AutotileNeighbors.South | AutotileNeighbors.West),
        21
    )]
    [InlineData(255, 46)]
    public void Blob47_maps_common_shapes_to_slots(byte rawMask, int expected)
    {
        Assert.Equal(expected, AutotileRules.PatternIndex(AutotileLayout.Blob47, rawMask));
    }

    /// <summary>An autotile definition resolves its pattern slot to the tileset tile index.</summary>
    [Fact]
    public void Autotile_definition_resolves_tile_index_from_mask()
    {
        var tiles = Enumerable.Range(10, 16).ToImmutableArray();
        var autotile = new AutotileDefinition
        {
            Name = "water",
            Layout = AutotileLayout.Sixteen,
            Tiles = tiles,
        };

        Assert.True(autotile.HasValidTileCount());
        Assert.Equal(10, autotile.ResolveTileIndex((byte)AutotileNeighbors.None));
        Assert.Equal(13, autotile.ResolveTileIndex((byte)(AutotileNeighbors.North | AutotileNeighbors.East)));
        Assert.Equal(25, autotile.ResolveTileIndex(255));
    }

    /// <summary>Resolving a rule with an undefined layout fails as invalid operation, not an argument error.</summary>
    [Fact]
    public void Autotile_definition_with_undefined_layout_cannot_resolve()
    {
        var autotile = new AutotileDefinition
        {
            Name = "broken",
            Layout = (AutotileLayout)99,
            Tiles = [0, 1, 2],
        };

        Assert.False(autotile.HasValidTileCount());
        Assert.Throws<InvalidOperationException>(() => autotile.ResolveTileIndex(0));
    }

    /// <summary>Resolving a rule with the wrong tile count fails instead of indexing out of range.</summary>
    [Fact]
    public void Autotile_definition_with_wrong_tile_count_cannot_resolve()
    {
        var autotile = new AutotileDefinition
        {
            Name = "broken",
            Layout = AutotileLayout.Blob47,
            Tiles = [0, 1, 2],
        };

        Assert.False(autotile.HasValidTileCount());
        Assert.Throws<InvalidOperationException>(() => autotile.ResolveTileIndex(0));
    }
}
