using CryBits.Core.Ids;
using CryBits.Editor.Skia;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Tests.Skia;

/// <summary>Draw command to Skia canvas mapping, exercised through a recording canvas.</summary>
public sealed class SkiaMapRendererTests
{
    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-000000000111"));
    private static readonly AssetId FontId = new(new Guid("00000000-0000-0000-0000-000000000112"));
    private static readonly CameraView Camera = new(1024, 2048, 1, 32, 320, 200);
    private static readonly RectI Bounds = new(0, 0, 320, 200);

    [Fact]
    public void Draw_TransformsSpritesIntoViewportPixels()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 32, 32);
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new SetCamera(Camera),
                new DrawSprite(
                    SpriteId,
                    new RectF(1024, 2048, 1024, 1024),
                    new RectF(0, 0, 32, 32),
                    0,
                    0,
                    Rgba.White,
                    SpriteFlip.None
                )
            ),
            Camera,
            canvas,
            Bounds
        );

        var draw = Assert.Single(canvas.Operations.OfType<RecordedImage>());
        Assert.Equal(new RectF(0, 0, 32, 32), draw.Destination);
        Assert.Equal(new RectF(0, 0, 32, 32), draw.Source);
        Assert.Same(images.Get(SpriteId), draw.Image);
    }

    [Fact]
    public void Draw_QuadBecomesAScreenSpaceRectangle()
    {
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);
        var color = Rgba.FromRgb(10, 20, 30);

        renderer.Draw(
            List(new SetCamera(Camera), new DrawQuad(new RectF(1024, 2048, 1024, 1024), color, 1, 2)),
            Camera,
            canvas,
            Bounds
        );

        var draw = Assert.Single(canvas.Operations.OfType<RecordedRect>());
        Assert.Equal(new RectF(0, 0, 32, 32), draw.Destination);
        Assert.Equal(color, draw.Color);
    }

    [Fact]
    public void Draw_TextExpandsIntoImageDraws()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 8, 8);
        var atlas = new FontAtlas(
            FontId,
            16,
            12,
            4,
            [
                new RenderFontGlyph('A', SpriteId, new RectF(0, 0, 8, 8), 0, 0, 10),
                new RenderFontGlyph('B', SpriteId, new RectF(8, 0, 8, 8), 0, 0, 10),
            ]
        );
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, new FontAtlasCatalog([atlas]));

        renderer.Draw(
            List(
                new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)),
                new DrawText(FontId, "AB", PointF.Zero, Rgba.White, 1, 2, TextAlign.Left)
            ),
            new CameraView(0, 0, 1, 1, 320, 200),
            canvas,
            Bounds
        );

        var glyphs = canvas.Operations.OfType<RecordedImage>().ToArray();
        Assert.Equal(2, glyphs.Length);
        Assert.Equal(new RectF(0, 0, 8, 8), glyphs[0].Destination);
        Assert.Equal(new RectF(10, 0, 8, 8), glyphs[1].Destination);
    }

    [Fact]
    public void Draw_TextWithoutAnAtlasDrawsNothing()
    {
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(new SetCamera(Camera), new DrawText(FontId, "AB", PointF.Zero, Rgba.White, 1, 2, TextAlign.Left)),
            Camera,
            canvas,
            Bounds
        );

        Assert.Empty(canvas.Operations.OfType<RecordedImage>());
    }

    [Fact]
    public void Draw_NineSliceExpandsUsingTheUploadedSize()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 32, 16);
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)),
                new DrawNineSlice(SpriteId, new RectF(0, 0, 100, 80), new Thickness(8, 4, 8, 4), Rgba.White, 2, 3)
            ),
            new CameraView(0, 0, 1, 1, 320, 200),
            canvas,
            Bounds
        );

        Assert.Equal(9, canvas.Operations.OfType<RecordedImage>().Count());
    }

    [Fact]
    public void Draw_MissingImageIsSkipped()
    {
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new SetCamera(Camera),
                new DrawSprite(SpriteId, new RectF(0, 0, 10, 10), null, 0, 0, Rgba.White, SpriteFlip.None)
            ),
            Camera,
            canvas,
            Bounds
        );

        Assert.Empty(canvas.Operations.OfType<RecordedImage>());
    }

    [Fact]
    public void Draw_RejectsNonZeroBoundsOrigin()
    {
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);
        var canvas = new RecordingSkiaCanvas();

        Assert.Throws<ArgumentException>(() =>
            renderer.Draw(
                List(new SetCamera(new CameraView(0, 0, 1, 1, 320, 200))),
                new CameraView(0, 0, 1, 1, 320, 200),
                canvas,
                new RectI(16, 16, 320, 200)
            )
        );
    }

    [Fact]
    public void Draw_RejectsMismatchedViewportAndBounds()
    {
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);
        var canvas = new RecordingSkiaCanvas();

        Assert.Throws<ArgumentException>(() =>
            renderer.Draw(
                List(new SetCamera(new CameraView(0, 0, 1, 1, 320, 200))),
                new CameraView(0, 0, 1, 1, 320, 200),
                canvas,
                new RectI(0, 0, 640, 400)
            )
        );
    }

    [Fact]
    public void Draw_SceneFrameActivatesTheFrameRevision()
    {
        var images = new FakeSkiaImageCache();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);
        var frame = new SceneFrame(
            List(new SetCamera(Camera)),
            Camera,
            new ContentRevision(new Guid("00000000-0000-0000-0000-000000000118")),
            0
        );

        renderer.Draw(frame, new RecordingSkiaCanvas(), Bounds);

        Assert.Equal(frame.Revision, images.Revision);
    }

    [Fact]
    public void Draw_ScissorSavesClipsAndRestores()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 32, 32);
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);
        var clip = new RectI(4, 5, 60, 70);

        renderer.Draw(
            new DrawList([
                new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)),
                new SetScissor(clip),
                new DrawQuad(new RectF(0, 0, 10, 10), Rgba.White, 0, 0),
                new SetScissor(null),
                new DrawQuad(new RectF(0, 0, 10, 10), Rgba.White, 0, 0),
            ]),
            new CameraView(0, 0, 1, 1, 320, 200),
            canvas,
            Bounds
        );

        Assert.Collection(
            canvas.Operations,
            operation => Assert.IsType<RecordedSave>(operation),
            operation => Assert.Equal(Bounds, Assert.IsType<RecordedClip>(operation).Rect),
            operation => Assert.IsType<RecordedSave>(operation),
            operation => Assert.Equal(clip, Assert.IsType<RecordedClip>(operation).Rect),
            operation => Assert.IsType<RecordedRect>(operation),
            operation => Assert.IsType<RecordedRestore>(operation),
            operation => Assert.IsType<RecordedRect>(operation),
            operation => Assert.IsType<RecordedRestore>(operation)
        );
    }

    [Fact]
    public void Draw_BuilderMidFrameScissorSavesClipsAndRestores()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 32, 32);
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);
        var clip = new RectI(4, 5, 60, 70);
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)));
        builder.Add(new DrawQuad(new RectF(0, 0, 10, 10), Rgba.White, 0, 0));
        builder.Add(new SetScissor(clip));
        builder.Add(new DrawQuad(new RectF(0, 0, 10, 10), Rgba.White, 0, 0));
        builder.Add(new SetScissor(null));
        builder.Add(new DrawQuad(new RectF(0, 0, 10, 10), Rgba.White, 0, 0));

        renderer.Draw(builder.Build(), new CameraView(0, 0, 1, 1, 320, 200), canvas, Bounds);

        Assert.Collection(
            canvas.Operations,
            operation => Assert.IsType<RecordedSave>(operation),
            operation => Assert.Equal(Bounds, Assert.IsType<RecordedClip>(operation).Rect),
            operation => Assert.IsType<RecordedRect>(operation),
            operation => Assert.IsType<RecordedSave>(operation),
            operation => Assert.Equal(clip, Assert.IsType<RecordedClip>(operation).Rect),
            operation => Assert.IsType<RecordedRect>(operation),
            operation => Assert.IsType<RecordedRestore>(operation),
            operation => Assert.IsType<RecordedRect>(operation),
            operation => Assert.IsType<RecordedRestore>(operation)
        );
    }

    [Fact]
    public void Draw_SceneFrameOverlayCameraReprojectsOnlyTheOverlay()
    {
        var images = new FakeSkiaImageCache();
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);
        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(Camera));
        builder.Add(new DrawQuad(new RectF(1024, 2048, 1024, 1024), Rgba.White, 0, 0));
        builder.Add(new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)));
        builder.Add(new SetScissor(new RectI(1, 2, 3, 4)));
        builder.Add(new DrawQuad(new RectF(10, 20, 30, 40), Rgba.White, SceneLayers.Overlays, 0));
        var frame = new SceneFrame(
            builder.Build(),
            Camera,
            new ContentRevision(new Guid("00000000-0000-0000-0000-000000000117")),
            0
        );

        renderer.Draw(frame, canvas, Bounds);

        var quads = canvas.Operations.OfType<RecordedRect>().ToArray();
        Assert.Equal(2, quads.Length);
        Assert.Equal(new RectF(0, 0, 32, 32), quads[0].Destination);
        Assert.Equal(new RectF(10, 20, 30, 40), quads[1].Destination);
    }

    [Fact]
    public void Draw_CameraChangeReprojectsFollowingCommands()
    {
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(new FakeSkiaImageCache(), FontAtlasCatalog.Empty);
        var moved = new CameraView(0, 0, 1, 32, 320, 200);

        renderer.Draw(
            List(
                new SetCamera(Camera),
                new SetCamera(moved),
                new DrawQuad(new RectF(1024, 2048, 1024, 1024), Rgba.White, 0, 0)
            ),
            Camera,
            canvas,
            Bounds
        );

        var draw = Assert.Single(canvas.Operations.OfType<RecordedRect>());
        Assert.Equal(new RectF(32, 64, 32, 32), draw.Destination);
    }

    [Fact]
    public void Draw_SkipsGeometryOutsideTheViewport()
    {
        var images = new FakeSkiaImageCache();
        images.Add(SpriteId, 32, 32);
        var canvas = new RecordingSkiaCanvas();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)),
                new DrawSprite(SpriteId, new RectF(400, 400, 10, 10), null, 0, 0, Rgba.White, SpriteFlip.None)
            ),
            new CameraView(0, 0, 1, 1, 320, 200),
            canvas,
            Bounds
        );

        Assert.Empty(canvas.Operations.OfType<RecordedImage>());
    }

    [Fact]
    public void Activate_ForwardsTheRevisionToTheCache()
    {
        var images = new FakeSkiaImageCache();
        var renderer = new SkiaMapRenderer(images, FontAtlasCatalog.Empty);
        var revision = new ContentRevision(new Guid("00000000-0000-0000-0000-000000000119"));

        renderer.Activate(revision);

        Assert.Equal(revision, images.Revision);
    }

    private static DrawList List(params DrawCommand[] commands)
    {
        var builder = new DrawListBuilder();
        foreach (var command in commands)
        {
            builder.Add(command);
        }

        return builder.Build();
    }
}
