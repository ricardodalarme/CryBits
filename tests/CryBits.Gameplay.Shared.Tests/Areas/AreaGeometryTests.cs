using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Areas;

namespace CryBits.Gameplay.Shared.Tests.Areas;

/// <summary>Verifies the integer edges of every ground-area shape.</summary>
public sealed class AreaGeometryTests
{
    private static Position At(int x, int y, Direction facing = Direction.Down) =>
        new(new MapId(Guid.Parse("11111111-2222-4333-8444-555555555555")), new WorldPosition(x, y), facing);

    /// <summary>A circle includes its exact edge and rejects one unit past it.</summary>
    [Fact]
    public void Circle_ends_at_its_radius()
    {
        var anchor = new WorldPosition(2000, 2000);
        const int Radius = 5;
        const int Limit = Radius * WorldUnits.PerTile;

        Assert.True(AreaGeometry.InCircle(anchor, anchor.Translate(Limit, 0), Radius));
        Assert.False(AreaGeometry.InCircle(anchor, anchor.Translate(Limit + 1, 0), Radius));
        Assert.True(AreaGeometry.InCircle(anchor, anchor.Translate(0, -Limit), Radius));
        Assert.False(AreaGeometry.InCircle(anchor, anchor.Translate(0, -Limit - 1), Radius));

        // A 3-4-5 diagonal whose centre distance is exactly the radius.
        Assert.True(AreaGeometry.InCircle(anchor, anchor.Translate(Limit * 3 / 5, Limit * 4 / 5), Radius));
        Assert.False(AreaGeometry.InCircle(anchor, anchor.Translate(Limit * 3 / 5 + 1, Limit * 4 / 5), Radius));
    }

    /// <summary>A line includes its exact length and half-width, and nothing behind or past them.</summary>
    [Fact]
    public void Line_ends_at_its_length_and_half_width()
    {
        var anchor = new WorldPosition(-1000, -2000);
        const int Length = 3;
        const int Width = 2;
        const int ForwardLimit = Length * WorldUnits.PerTile;
        const int SideLimit = Width * WorldUnits.PerTile / 2;

        Assert.True(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(ForwardLimit, 0), Length, Width));
        Assert.False(
            AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(ForwardLimit + 1, 0), Length, Width)
        );
        Assert.True(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(1, SideLimit), Length, Width));
        Assert.False(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(1, SideLimit + 1), Length, Width));
        Assert.True(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(1, -SideLimit), Length, Width));
        Assert.False(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(1, -SideLimit - 1), Length, Width));
        Assert.True(AreaGeometry.InLine(anchor, Direction.Right, anchor, Length, Width));
        Assert.False(AreaGeometry.InLine(anchor, Direction.Right, anchor.Translate(-1, 0), Length, Width));

        // The same strip turned up, left and down.
        Assert.True(AreaGeometry.InLine(anchor, Direction.Up, anchor.Translate(0, -ForwardLimit), Length, Width));
        Assert.False(AreaGeometry.InLine(anchor, Direction.Up, anchor.Translate(0, ForwardLimit), Length, Width));
        Assert.True(AreaGeometry.InLine(anchor, Direction.Left, anchor.Translate(-ForwardLimit, 0), Length, Width));
        Assert.True(AreaGeometry.InLine(anchor, Direction.Down, anchor.Translate(0, ForwardLimit), Length, Width));
    }

    /// <summary>A cone ends at its length and the exact 60-degree boundary.</summary>
    [Fact]
    public void Cone_ends_at_its_length_and_angle()
    {
        var anchor = new WorldPosition(2000, 2000);
        const int Length = 5;
        const int Limit = Length * WorldUnits.PerTile;

        Assert.True(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(Limit, 0), Length));
        Assert.False(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(Limit + 1, 0), Length));
        Assert.True(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(1000, 1732), Length));
        Assert.False(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(1000, 1733), Length));
        Assert.False(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(-1000, 0), Length));
        Assert.False(AreaGeometry.InCone(anchor, Direction.Right, anchor.Translate(0, 1000), Length));
        Assert.True(AreaGeometry.InCone(anchor, Direction.Right, anchor, Length));
    }

    /// <summary>A rectangle includes its exact centred edges and rejects the next unit.</summary>
    [Fact]
    public void Rectangle_ends_at_its_centred_width_and_height()
    {
        var anchor = new WorldPosition(-3000, 4000);
        const int Width = 3;
        const int Height = 2;
        const int HalfWidth = Width * WorldUnits.PerTile / 2;
        const int HalfHeight = Height * WorldUnits.PerTile / 2;

        Assert.True(AreaGeometry.InRectangle(anchor, anchor.Translate(HalfWidth, HalfHeight), Width, Height));
        Assert.True(AreaGeometry.InRectangle(anchor, anchor.Translate(-HalfWidth, -HalfHeight), Width, Height));
        Assert.False(AreaGeometry.InRectangle(anchor, anchor.Translate(HalfWidth + 1, 0), Width, Height));
        Assert.False(AreaGeometry.InRectangle(anchor, anchor.Translate(0, HalfHeight + 1), Width, Height));
        Assert.False(AreaGeometry.InRectangle(anchor, anchor.Translate(-HalfWidth - 1, 0), Width, Height));
        Assert.False(AreaGeometry.InRectangle(anchor, anchor.Translate(0, -HalfHeight - 1), Width, Height));
    }

    /// <summary>A line or cone without a cardinal facing has no target, even at its anchor.</summary>
    [Fact]
    public void Directional_shapes_are_empty_without_a_cardinal_facing()
    {
        var anchor = At(3000, 3000, Direction.None);
        var target = new WorldPosition(2000, 3000);
        var here = anchor.World;

        Assert.False(AreaGeometry.InLine(anchor.World, Direction.None, target, 3, 2));
        Assert.False(AreaGeometry.InLine(anchor.World, Direction.None, here, 3, 2));
        Assert.False(AreaGeometry.InCone(anchor.World, Direction.None, target, 3));
        Assert.False(AreaGeometry.InCone(anchor.World, Direction.None, here, 3));
        Assert.False(AreaGeometry.Contains(AreaShape.Line, anchor, 1, 3, 2, 1, target));
        Assert.False(AreaGeometry.Contains(AreaShape.Cone, anchor, 1, 3, 2, 1, target));
        Assert.False(AreaGeometry.Contains(AreaShape.Line, anchor, 1, 3, 2, 1, here));
        Assert.False(AreaGeometry.Contains(AreaShape.Cone, anchor, 1, 3, 2, 1, here));
    }

    /// <summary>The shape dispatch uses the facing for the directional shapes.</summary>
    [Fact]
    public void Contains_dispatches_each_shape_with_its_facing()
    {
        var anchor = At(3000, 3000, Direction.Left);
        var left = new WorldPosition(1000, 3000);
        var right = new WorldPosition(5000, 3000);

        Assert.True(AreaGeometry.Contains(AreaShape.Circle, anchor, 2, 1, 1, 1, right));
        Assert.True(AreaGeometry.Contains(AreaShape.Line, anchor, 1, 2, 1, 1, left));
        Assert.False(AreaGeometry.Contains(AreaShape.Line, anchor, 1, 2, 1, 1, right));
        Assert.True(AreaGeometry.Contains(AreaShape.Cone, anchor, 1, 2, 1, 1, left));
        Assert.False(AreaGeometry.Contains(AreaShape.Cone, anchor, 1, 2, 1, 1, right));
        Assert.True(AreaGeometry.Contains(AreaShape.Rectangle, anchor, 1, 1, 4, 2, right));
    }
}
