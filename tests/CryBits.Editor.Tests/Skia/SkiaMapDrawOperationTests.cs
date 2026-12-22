using Avalonia;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Skia;
using CryBits.Rendering.Text;

namespace CryBits.Rendering.Tests.Skia;

/// <summary>The Avalonia draw operation's local-viewport contract.</summary>
public sealed class SkiaMapDrawOperationTests
{
    private static readonly CameraView Camera = new(0, 0, 1, 32, 320, 200);

    [Fact]
    public void Ctor_AcceptsACameraMatchingTheOperationSize()
    {
        var operation = new SkiaMapDrawOperation(Renderer(), DrawList.Empty, Camera, new RectI(12, 24, 320, 200));

        Assert.Equal(new Rect(12, 24, 320, 200), operation.Bounds);
    }

    [Fact]
    public void Ctor_RejectsACameraWithADifferentViewport()
    {
        Assert.Throws<ArgumentException>(() => new SkiaMapDrawOperation(
            Renderer(),
            DrawList.Empty,
            Camera,
            new RectI(0, 0, 640, 400)));
    }

    [Fact]
    public void Ctor_RejectsAnEmptyOperation()
    {
        Assert.Throws<ArgumentException>(() => new SkiaMapDrawOperation(
            Renderer(),
            DrawList.Empty,
            Camera,
            new RectI(0, 0, 0, 0)));
    }

    private static SkiaMapRenderer Renderer() => new(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);
}
