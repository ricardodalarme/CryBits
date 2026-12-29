using CryBits.Client.MonoGame;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Tests.Scenes;
using CryBits.Rendering.Text;

namespace CryBits.Client.Tests.MonoGame;

/// <summary>Draw command to sprite batch mapping, exercised through the headless batch seam.</summary>
public sealed class MonoGameRendererTests
{
    private static readonly AssetId SpriteId = new(new Guid("00000000-0000-0000-0000-0000000000e1"));
    private static readonly AssetId FontId = new(new Guid("00000000-0000-0000-0000-0000000000e2"));
    private static readonly CameraView Camera = new(1024, 2048, 1, 32, 320, 200);

    [Fact]
    public void Draw_SpriteMapsDestinationSourceTintAndFlip()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 32);
        var batch = new RecordingSpriteBatch();
        var graphics = new RecordingGraphicsState();
        var renderer = new MonoGameRenderer(batch, textures, graphics, FontAtlasCatalog.Empty);

        renderer.BeginFrame();
        renderer.Draw(
            List(
                new SetCamera(Camera),
                new DrawSprite(
                    SpriteId,
                    new RectF(1024, 2048, 1024, 1024),
                    new RectF(0, 0, 32, 32),
                    5,
                    7,
                    Rgba.FromRgb(10, 20, 30),
                    SpriteFlip.Horizontal | SpriteFlip.Vertical
                )
            ),
            Camera
        );

        var draw = Assert.Single(batch.Draws);
        Assert.Equal(new RectF(1024, 2048, 1024, 1024), draw.Destination);
        Assert.Equal(new RectF(0, 0, 32, 32), draw.Source);
        Assert.Equal(Rgba.FromRgb(10, 20, 30), draw.Tint);
        Assert.Equal(SpriteFlip.Horizontal | SpriteFlip.Vertical, draw.Flip);
        Assert.Equal(1, graphics.RenderTargetResets);
        Assert.False(batch.IsOpen);
    }

    [Fact]
    public void Draw_AdditiveQuadAddsItsColourWithoutCoveringAnything()
    {
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            new FakeTextureCache(),
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );

        renderer.Draw(
            List(new DrawQuad(new RectF(0, 0, 1024, 1024), new Rgba(200, 100, 0, 102), 5, 0) { Additive = true }),
            Camera
        );

        Assert.Equal(new Rgba(80, 40, 0, 0), Assert.Single(batch.Draws).Tint);
    }

    [Fact]
    public void Draw_SeeThroughSpriteIsBlendedRatherThanAdded()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 32);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new DrawSprite(
                    SpriteId,
                    new RectF(0, 0, 1024, 1024),
                    null,
                    5,
                    0,
                    new Rgba(255, 255, 255, 102),
                    SpriteFlip.None
                )
            ),
            Camera
        );

        Assert.Equal(new Rgba(102, 102, 102, 102), Assert.Single(batch.Draws).Tint);
    }

    [Fact]
    public void Draw_PassesTheRotationOfASpriteOn()
    {
        var batch = new RecordingSpriteBatch();
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 8, 8);
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), new FontAtlasCatalog([]));

        renderer.Draw(
            List(
                new DrawSprite(SpriteId, new RectF(0, 0, 8, 8), null, 0, 0, Rgba.White, SpriteFlip.None)
                {
                    Rotation = 135,
                }
            ),
            Camera
        );

        Assert.Equal(135, Assert.Single(batch.Draws).Rotation);
    }

    [Fact]
    public void BeginFrame_ResetsTheRenderTarget()
    {
        var graphics = new RecordingGraphicsState();
        var renderer = new MonoGameRenderer(
            new RecordingSpriteBatch(),
            new FakeTextureCache(),
            graphics,
            FontAtlasCatalog.Empty
        );

        renderer.BeginFrame();
        renderer.BeginFrame();

        Assert.Equal(2, graphics.RenderTargetResets);
    }

    [Fact]
    public void Draw_DoesNotResetAHostRenderTarget()
    {
        var graphics = new RecordingGraphicsState();
        var renderer = new MonoGameRenderer(
            new RecordingSpriteBatch(),
            new FakeTextureCache(),
            graphics,
            FontAtlasCatalog.Empty
        );

        renderer.Draw(List(new SetCamera(Camera)), Camera);

        Assert.Equal(0, graphics.RenderTargetResets);
    }

    [Fact]
    public void Draw_SceneFrameActivatesTheFrameRevision()
    {
        var textures = new FakeTextureCache();
        var renderer = new MonoGameRenderer(
            new RecordingSpriteBatch(),
            textures,
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );
        var frame = new SceneFrame(
            List(new SetCamera(Camera)),
            Camera,
            new ContentRevision(new Guid("00000000-0000-0000-0000-0000000000e8")),
            0
        );

        renderer.Draw(frame);

        Assert.Equal(frame.Revision, textures.Revision);
    }

    [Fact]
    public void Draw_AppliesTheCameraAsABatchTransform()
    {
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            new FakeTextureCache(),
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );

        renderer.Draw(List(new SetCamera(Camera)), Camera);

        var settings = Assert.Single(batch.Begins);
        Assert.Equal(1f / 32f, settings.Transform.M11, 5);
        Assert.Equal(1f / 32f, settings.Transform.M22, 5);
        Assert.Equal(-32f, settings.Transform.M41, 5);
        Assert.Equal(-64f, settings.Transform.M42, 5);
        Assert.Null(settings.Scissor);
    }

    [Fact]
    public void Draw_QuadUsesTheWhiteIdentityTexture()
    {
        var textures = new FakeTextureCache();
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(new SetCamera(Camera), new DrawQuad(new RectF(0, 0, 10, 10), Rgba.FromRgb(1, 2, 3), 1, 2)),
            Camera
        );

        var draw = Assert.Single(batch.Draws);
        Assert.Same(textures.White, draw.Texture);
        Assert.Null(draw.Source);
        Assert.Equal(Rgba.FromRgb(1, 2, 3), draw.Tint);
    }

    [Fact]
    public void Draw_TextExpandsIntoGlyphSprites()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 8, 8);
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
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            textures,
            new RecordingGraphicsState(),
            new FontAtlasCatalog([atlas])
        );

        renderer.Draw(
            List(new SetCamera(Camera), new DrawText(FontId, "AB", PointF.Zero, Rgba.White, 1, 2, TextAlign.Left)),
            Camera
        );

        Assert.Equal(2, batch.Draws.Count);
        Assert.Equal(new RectF(0, 0, 8, 8), batch.Draws[0].Destination);
        Assert.Equal(new RectF(10, 0, 8, 8), batch.Draws[1].Destination);
    }

    [Fact]
    public void Draw_TextWithoutAnAtlasDrawsNothing()
    {
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            new FakeTextureCache(),
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );

        renderer.Draw(
            List(new SetCamera(Camera), new DrawText(FontId, "AB", PointF.Zero, Rgba.White, 1, 2, TextAlign.Left)),
            Camera
        );

        Assert.Empty(batch.Draws);
    }

    [Fact]
    public void Draw_NineSliceExpandsUsingTheUploadedSize()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 16);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(
                new SetCamera(Camera),
                new DrawNineSlice(SpriteId, new RectF(0, 0, 100, 80), new Thickness(8, 4, 8, 4), Rgba.White, 2, 3)
            ),
            Camera
        );

        Assert.Equal(9, batch.Draws.Count);
        Assert.Equal(new RectF(0, 0, 8, 4), batch.Draws[0].Destination);
    }

    [Fact]
    public void Draw_MissingTextureIsSkipped()
    {
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            new FakeTextureCache(),
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );

        renderer.Draw(
            List(
                new SetCamera(Camera),
                new DrawSprite(SpriteId, new RectF(0, 0, 10, 10), null, 0, 0, Rgba.White, SpriteFlip.None)
            ),
            Camera
        );

        Assert.Empty(batch.Draws);
    }

    [Fact]
    public void Draw_EmptyDestinationIsSkipped()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 32);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);

        renderer.Draw(
            List(new SetCamera(Camera), new DrawSprite(SpriteId, RectF.Empty, null, 0, 0, Rgba.White, SpriteFlip.None)),
            Camera
        );

        Assert.Empty(batch.Draws);
    }

    [Fact]
    public void Draw_ScissorRestartsTheBatchWithTheClip()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 32);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);
        var clip = new RectI(4, 5, 60, 70);

        renderer.Draw(
            new DrawList([new SetCamera(Camera), new SetScissor(clip), Sprite(), new SetScissor(null), Sprite()]),
            Camera
        );

        Assert.Equal(3, batch.Begins.Count);
        Assert.Equal(3, batch.Ends);
        Assert.Null(batch.Begins[0].Scissor);
        Assert.Equal(clip, batch.Begins[1].Scissor);
        Assert.Null(batch.Begins[2].Scissor);
        Assert.Equal(2, batch.Draws.Count);
    }

    [Fact]
    public void Draw_BuilderMidFrameScissorRestartsWithTheClip()
    {
        var textures = new FakeTextureCache();
        textures.Add(SpriteId, 32, 32);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);
        var clip = new RectI(1, 2, 30, 40);

        var builder = new DrawListBuilder();
        builder.Add(new SetCamera(Camera));
        builder.Add(Sprite());
        builder.Add(new SetScissor(clip));
        builder.Add(Sprite());
        builder.Add(new SetScissor(null));
        builder.Add(Sprite());

        renderer.Draw(builder.Build(), Camera);

        Assert.Equal(3, batch.Begins.Count);
        Assert.Null(batch.Begins[0].Scissor);
        Assert.Equal(clip, batch.Begins[1].Scissor);
        Assert.Null(batch.Begins[2].Scissor);
        Assert.Equal(3, batch.Draws.Count);
    }

    [Fact]
    public void Draw_SceneFrameOverlayStructuralCommandsRestartAfterTheWorldPass()
    {
        var textures = new FakeTextureCache();
        textures.Add(SceneFixture.Tileset, 64, 32);
        textures.Add(SceneFixture.Fringe, 64, 32);
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(batch, textures, new RecordingGraphicsState(), FontAtlasCatalog.Empty);
        var map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0));
        var clip = new RectI(10, 20, 30, 40);

        var overlays = new DrawListBuilder();
        overlays.Add(new SetCamera(new CameraView(0, 0, 1, 1, 320, 200)));
        overlays.Add(new SetScissor(clip));
        overlays.Add(new DrawQuad(new RectF(1, 2, 3, 4), Rgba.White, SceneLayers.Overlays, 0));

        var frame = new SceneBuilder(new MapSceneBuilder(SceneFixture.Assets), SceneFixture.Assets).Build(
            new SceneBuildRequest
            {
                Map = map,
                Revision = SceneFixture.RevisionA,
                Camera = Camera,
                Overlays = overlays.Build(),
            }
        );

        renderer.Draw(frame);

        Assert.Equal(3, batch.Begins.Count);
        Assert.Equal(-32f, batch.Begins[0].Transform.M41, 5);
        Assert.Equal(0f, batch.Begins[1].Transform.M41, 5);
        Assert.Equal(clip, batch.Begins[2].Scissor);
        Assert.Equal(3, batch.Draws.Count);
    }

    [Fact]
    public void Draw_CameraChangeRestartsWithTheNewTransform()
    {
        var batch = new RecordingSpriteBatch();
        var renderer = new MonoGameRenderer(
            batch,
            new FakeTextureCache(),
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );
        var moved = new CameraView(0, 0, 1, 32, 320, 200);

        renderer.Draw(List(new SetCamera(Camera), new SetCamera(moved)), Camera);

        Assert.Equal(2, batch.Begins.Count);
        Assert.Equal(-32f, batch.Begins[0].Transform.M41, 5);
        Assert.Equal(0f, batch.Begins[1].Transform.M41, 5);
    }

    [Fact]
    public void Activate_ForwardsTheRevisionToTheCache()
    {
        var textures = new FakeTextureCache();
        var renderer = new MonoGameRenderer(
            new RecordingSpriteBatch(),
            textures,
            new RecordingGraphicsState(),
            FontAtlasCatalog.Empty
        );
        var revision = new ContentRevision(new Guid("00000000-0000-0000-0000-0000000000e9"));

        renderer.Activate(revision);

        Assert.Equal(revision, textures.Revision);
    }

    [Fact]
    public void TransformOf_ScalesThenTranslatesTheOrigin()
    {
        var transform = MonoGameRenderer.TransformOf(new CameraView(320, 640, 3, 2, 100, 100));

        Assert.Equal(1.5f, transform.M11, 5);
        Assert.Equal(-480f, transform.M41, 5);
        Assert.Equal(-960f, transform.M42, 5);
    }

    private static DrawSprite Sprite() =>
        new(SpriteId, new RectF(0, 0, 1024, 1024), null, 0, 0, Rgba.White, SpriteFlip.None);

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
