using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;

namespace CryBits.Content.Pipeline.Tests;

/// <summary>Cutting character sheets by their common layouts.</summary>
public sealed class SheetPatternTests
{
    [Theory]
    [InlineData(96, 128, SheetPatternKind.Walk3x4)]
    [InlineData(48, 64, SheetPatternKind.Walk3x4)]
    [InlineData(576, 384, SheetPatternKind.RpgMakerEight)]
    [InlineData(384, 256, SheetPatternKind.RpgMakerEight)]
    [InlineData(128, 192, SheetPatternKind.RpgMakerXp)]
    [InlineData(384, 768, SheetPatternKind.Walk3x4)]
    [InlineData(64, 16, SheetPatternKind.Strip)]
    public void The_size_of_an_image_suggests_its_layout(int width, int height, SheetPatternKind expected) =>
        Assert.Equal(expected, SheetPatterns.Guess(width, height).Pattern);

    [Fact]
    public void An_rpg_maker_character_stands_on_the_middle_picture_and_its_rows_are_reordered()
    {
        var cut = SheetPatterns.Build(SheetPatterns.Cut(96, 128, new SheetCutOptions(SheetPatternKind.RpgMakerSingle)));

        Assert.Equal(SpriteSheetDirections.Four, cut.Sheet.Directions);
        // Up is the fourth row and down the first one.
        Assert.Equal((32, 96), At(cut, "idle", 0, 0));
        Assert.Equal((32, 0), At(cut, "idle", 2, 0));
        Assert.Equal(
            [(32, 32), (64, 32), (32, 32), (0, 32)],
            Enumerable.Range(0, 4).Select(picture => At(cut, "walk", 3, picture))
        );
    }

    [Fact]
    public void One_of_eight_characters_is_cut_from_its_own_block()
    {
        var cut = SheetPatterns.Build(
            SheetPatterns.Cut(384, 256, new SheetCutOptions(SheetPatternKind.RpgMakerEight, Character: 6))
        );

        // Character 6 is the second block of the second line: from x 96, y 128. Down is its first row.
        Assert.Equal((128, 128), At(cut, "idle", 2, 0));
        Assert.All(cut.Frames, frame => Assert.InRange(frame.X, 96, 160));
        Assert.All(cut.Frames, frame => Assert.InRange(frame.Y, 128, 224));
    }

    [Fact]
    public void Columns_can_be_directions_in_any_order()
    {
        var cut = SheetPatterns.Build(
            SheetPatterns.Cut(
                64,
                112,
                new SheetCutOptions(SheetPatternKind.DirectionColumns, Pictures: 7, Order: "DULR")
            )
        );

        Assert.Equal((16, 0), At(cut, "idle", 0, 0));
        Assert.Equal((48, 96), At(cut, "walk", 1, 6));
    }

    [Fact]
    public void A_sheet_with_three_sides_mirrors_the_fourth()
    {
        var cut = SheetPatterns.Build(
            SheetPatterns.Cut(64, 48, new SheetCutOptions(SheetPatternKind.DirectionRows, Pictures: 4, Order: "DUR"))
        );

        Assert.True(cut.Sheet.TryGetAnimation("walk", out var walk));
        var right = walk!.FrameIndices.Skip(4).Take(4).Select(index => cut.Frames[index]).ToArray();
        var left = walk.FrameIndices.Skip(12).Take(4).Select(index => cut.Frames[index]).ToArray();
        Assert.Equal(right.Select(frame => frame with { Mirrored = true }), left);
        Assert.All(right, frame => Assert.False(frame.Mirrored));
    }

    [Fact]
    public void A_strip_faces_every_way_at_once()
    {
        var cut = SheetPatterns.Build(
            SheetPatterns.Cut(64, 16, new SheetCutOptions(SheetPatternKind.Strip, Pictures: 4))
        );

        Assert.Equal(SpriteSheetDirections.One, cut.Sheet.Directions);
        Assert.Equal(4, cut.Frames.Length);
    }

    [Fact]
    public void An_edge_and_gaps_are_left_out_of_the_pictures()
    {
        // 3 pictures of 16 and 2 gaps of 2, 4 of 16 and 3 gaps, with 1 pixel around.
        var cut = SheetPatterns.Build(
            SheetPatterns.Cut(54, 72, new SheetCutOptions(SheetPatternKind.Walk3x4, Edge: 1, Gap: 2))
        );

        Assert.All(cut.Frames, frame => Assert.Equal((16, 16), (frame.Width, frame.Height)));
        Assert.Equal((19, 37), At(cut, "walk", 2, 0));
        Assert.Equal((1, 1, 18, 18), SheetPatterns.Grid(cut.Frames));
    }

    [Theory]
    [InlineData(100, 128, SheetPatternKind.Walk3x4)]
    [InlineData(2, 2, SheetPatternKind.RpgMakerXp)]
    public void An_image_that_does_not_divide_says_why(int width, int height, SheetPatternKind pattern)
    {
        var error = Assert.Throws<ArgumentException>(() =>
            SheetPatterns.Cut(width, height, new SheetCutOptions(pattern))
        );

        Assert.Contains("does not divide", error.Message, StringComparison.Ordinal);
    }

    private static (int X, int Y) At(SheetCut cut, string name, int direction, int picture)
    {
        Assert.True(cut.Sheet.TryGetAnimation(name, out var clip));
        var frame = cut.Frames[
            clip!.FrameIndices[(direction * clip.FramesPerDirection(cut.Sheet.Directions)) + picture]
        ];
        return (frame.X, frame.Y);
    }
}
