using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using System.Collections.Immutable;

namespace CryBits.Rendering.Tests.DrawLists;

/// <summary>Draw-list ordering, structural commands, and immutability.</summary>
public sealed class DrawListBuilderTests
{
    private static readonly AssetId AssetA = Id(1);
    private static readonly AssetId AssetB = Id(2);

    [Fact]
    public void Build_SortsByLayerThenYSort()
    {
        var builder = new DrawListBuilder();
        builder.Add(Sprite(AssetA, layer: 2, ySort: 5));
        builder.Add(Sprite(AssetB, layer: 1, ySort: 90));
        builder.Add(Sprite(AssetA, layer: 1, ySort: 10));

        DrawList list = builder.Build();

        Assert.Equal(3, list.Count);
        Assert.Equal(new[] { 1, 1, 2 }, list.Items.Select(command => ((DrawSprite)command).Layer));
        Assert.Equal(new[] { 10, 90, 5 }, list.Items.Select(command => ((DrawSprite)command).YSort));
    }

    [Fact]
    public void Build_KeepsInsertionOrderForEqualLayerAndYSort()
    {
        var builder = new DrawListBuilder();
        DrawSprite first = Sprite(AssetA, layer: 3, ySort: 7);
        DrawSprite second = Sprite(AssetB, layer: 3, ySort: 7);
        builder.Add(first);
        builder.Add(second);

        DrawList list = builder.Build();

        Assert.Same(first, list.Items[0]);
        Assert.Same(second, list.Items[1]);
    }

    [Fact]
    public void Build_KeepsStructuralCommandsInInsertionOrder()
    {
        var builder = new DrawListBuilder();
        var camera = new CryBits.Rendering.Camera.CameraView(0, 0, 1, 32, 320, 200);
        var scissor = new SetScissor(new RectI(4, 5, 6, 7));
        builder.Add(Sprite(AssetA, layer: 1, ySort: 1));
        builder.Add(scissor);
        builder.Add(new SetCamera(camera));

        DrawList list = builder.Build();

        Assert.IsType<DrawSprite>(list.Items[0]);
        Assert.IsType<SetScissor>(list.Items[1]);
        Assert.IsType<SetCamera>(list.Items[2]);
    }

    [Fact]
    public void Build_SortsOnlyWithinContiguousDrawRuns()
    {
        var builder = new DrawListBuilder();
        var clip = new SetScissor(new RectI(0, 0, 10, 10));
        builder.Add(Sprite(AssetA, layer: 4, ySort: 1));
        builder.Add(Sprite(AssetB, layer: 3, ySort: 1));
        builder.Add(clip);
        builder.Add(Sprite(AssetA, layer: 2, ySort: 1));
        builder.Add(Sprite(AssetB, layer: 1, ySort: 1));

        DrawList list = builder.Build();

        Assert.Equal(
            new[] { 3, 4, -1, 1, 2 },
            list.Items.Select(command => command is DrawSprite sprite ? sprite.Layer : -1));
        Assert.IsType<SetScissor>(list.Items[2]);
    }

    [Fact]
    public void Build_MidFrameScissorStaysBetweenTheDrawRuns()
    {
        var builder = new DrawListBuilder();
        var camera = new CryBits.Rendering.Camera.CameraView(0, 0, 1, 32, 320, 200);
        var clip = new SetScissor(new RectI(1, 2, 3, 4));
        builder.Add(new SetCamera(camera));
        builder.Add(Sprite(AssetA, layer: 2, ySort: 2));
        builder.Add(clip);
        builder.Add(Sprite(AssetB, layer: 1, ySort: 1));
        builder.Add(new SetScissor(null));
        builder.Add(Sprite(AssetA, layer: 0, ySort: 0));

        DrawList list = builder.Build();

        Assert.Collection(
            list.Items,
            command => Assert.IsType<SetCamera>(command),
            command => Assert.Equal(2, Assert.IsType<DrawSprite>(command).Layer),
            command => Assert.Same(clip, command),
            command => Assert.Equal(1, Assert.IsType<DrawSprite>(command).Layer),
            command => Assert.Null(Assert.IsType<SetScissor>(command).Rect),
            command => Assert.Equal(0, Assert.IsType<DrawSprite>(command).Layer));
    }

    [Fact]
    public void AddRange_AppendsEveryCommand()
    {
        var inner = new DrawListBuilder();
        inner.Add(Sprite(AssetA, layer: 1, ySort: 1));
        inner.Add(Sprite(AssetB, layer: 2, ySort: 2));

        var outer = new DrawListBuilder();
        outer.AddRange(inner.Build());
        outer.Add(Sprite(AssetA, layer: 0, ySort: 0));

        DrawList list = outer.Build();

        Assert.Equal(3, list.Count);
        Assert.Equal(0, ((DrawSprite)list.Items[0]).Layer);
    }

    [Fact]
    public void Empty_ListHasNoCommands()
    {
        Assert.True(DrawList.Empty.IsEmpty);
        Assert.Empty(DrawList.Empty.Items);

        var uninitialized = new DrawList(default);
        Assert.True(uninitialized.IsEmpty);
        Assert.Empty(uninitialized.Items);
    }

    [Fact]
    public void QuadAndTextAreOrderedByTheirOwnLayer()
    {
        var camera = new CryBits.Rendering.Camera.CameraView(0, 0, 1, 32, 320, 200);
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(camera));
        builder.Add(new DrawQuad(new RectF(0, 0, 4, 4), Rgba.White, Layer: 9, YSort: 1));
        builder.Add(new DrawText(AssetA, "x", PointF.Zero, Rgba.White, Layer: 2, YSort: 1, TextAlign.Left));

        DrawList list = builder.Build();

        Assert.IsType<SetCamera>(list.Items[0]);
        Assert.IsType<DrawText>(list.Items[1]);
        Assert.IsType<DrawQuad>(list.Items[2]);
    }

    [Fact]
    public void RgbaPacksAndUnpacksInRgbaOrder()
    {
        Rgba color = Rgba.FromRgba(0x11223344);

        Assert.Equal(new Rgba(0x11, 0x22, 0x33, 0x44), color);
        Assert.Equal(0x11223344u, color.ToRgba());
        Assert.Equal(new Rgba(0x11, 0x22, 0x33, 0xFF), color.WithAlpha(0xFF));
        Assert.Equal(Rgba.Transparent, Rgba.White.Multiply(Rgba.Transparent));
        Assert.Equal(Rgba.White, Rgba.White.Multiply(Rgba.White));
    }

    [Fact]
    public void RectF_ExposesExclusiveEdgesAndIntersection()
    {
        var left = new RectF(0, 0, 10, 10);
        var right = new RectF(5, 5, 10, 10);

        Assert.Equal(10f, left.Right);
        Assert.Equal(10f, left.Bottom);
        Assert.True(left.Intersects(right));
        Assert.Equal(new RectF(5, 5, 5, 5), left.Intersect(right));
        Assert.False(left.Intersects(new RectF(10, 10, 1, 1)));
        Assert.Equal(new RectF(3, 4, 10, 10), left.Offset(3, 4));
    }

    [Fact]
    public void ImmutableCommandsCannotBeReordered()
    {
        var builder = new DrawListBuilder();
        builder.Add(Sprite(AssetA, layer: 2, ySort: 2));
        builder.Add(Sprite(AssetB, layer: 1, ySort: 1));

        DrawList list = builder.Build();
        DrawList other = builder.Build();

        Assert.NotSame(list, other);
        Assert.IsType<DrawSprite>(list.Items[0]);
        Assert.IsType<DrawSprite>(other.Items[0]);
    }

    private static DrawSprite Sprite(AssetId asset, int layer, int ySort) =>
        new(asset, new RectF(0, 0, 1, 1), null, layer, ySort, Rgba.White, SpriteFlip.None);

    private static AssetId Id(byte value) => new(new Guid(value, 0, 0, new byte[8]));
}
