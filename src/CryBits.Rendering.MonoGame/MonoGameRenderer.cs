using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Sprites;
using CryBits.Rendering.Text;
using Microsoft.Xna.Framework;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// Executes a renderer-agnostic draw list with a MonoGame <see cref="ISpriteBatch"/>.
/// </summary>
/// <remarks>
/// <para>
/// The renderer is a thin executor: it resolves textures, expands text and nine-slice commands through
/// the shared helpers, and forwards sprites to the batch in list order. It never sorts, never creates a
/// texture per frame, and never reads pixels back.
/// </para>
/// <para>
/// The camera becomes the batch transform matrix, so destinations stay in world units and the GPU does
/// the scaling. A scissor or a camera change mid-list restarts the batch; the scene builder emits the
/// camera first, so a steady frame begins exactly once.
/// </para>
/// <para>
/// Every frame starts by unbinding any render target. A host that composes world and UI passes through
/// render targets must call <see cref="Draw(DrawList, CameraView)"/> per pass and bind its own target
/// around it; the renderer only guarantees that it does not inherit the previous pass's target.
/// </para>
/// </remarks>
public sealed class MonoGameRenderer
{
    private readonly ISpriteBatch _batch;
    private readonly ITextureCache _textures;
    private readonly IGraphicsState _graphics;
    private readonly FontAtlasCatalog _fonts;

    private bool _begun;
    private CameraView _camera;
    private RectI? _scissor;

    /// <summary>Creates a renderer.</summary>
    /// <param name="batch">The sprite batch to execute into.</param>
    /// <param name="textures">The texture cache of the active content revision.</param>
    /// <param name="graphics">The device state reset at each frame boundary.</param>
    /// <param name="fonts">The baked font atlases of the active content revision.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public MonoGameRenderer(
        ISpriteBatch batch,
        ITextureCache textures,
        IGraphicsState graphics,
        FontAtlasCatalog fonts)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(textures);
        ArgumentNullException.ThrowIfNull(graphics);
        ArgumentNullException.ThrowIfNull(fonts);

        _batch = batch;
        _textures = textures;
        _graphics = graphics;
        _fonts = fonts;
        _camera = CameraView.Default;
    }

    /// <summary>Activates a content revision, dropping every texture from the previous one.</summary>
    /// <param name="revision">The revision the following frames draw.</param>
    public void Activate(ContentRevision revision) => _textures.Activate(revision);

    /// <summary>Draws one composed scene frame.</summary>
    /// <param name="frame">The frame to draw.</param>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is <see langword="null"/>.</exception>
    public void Draw(SceneFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        Draw(frame.DrawList, frame.Camera);
    }

    /// <summary>Draws a draw list with a camera transform.</summary>
    /// <param name="drawList">The commands to execute.</param>
    /// <param name="camera">The world-to-screen transform.</param>
    /// <exception cref="ArgumentNullException"><paramref name="drawList"/> is <see langword="null"/>.</exception>
    public void Draw(DrawList drawList, CameraView camera)
    {
        ArgumentNullException.ThrowIfNull(drawList);

        _graphics.ResetRenderTarget();
        _camera = camera;
        _scissor = null;
        Begin();

        try
        {
            foreach (DrawCommand command in drawList.Items)
            {
                switch (command)
                {
                    case SetCamera setCamera:
                        RestartCamera(setCamera.Camera);
                        break;
                    case SetScissor setScissor:
                        RestartScissor(setScissor.Rect);
                        break;
                    case DrawSprite sprite:
                        DrawSpriteCommand(sprite);
                        break;
                    case DrawQuad quad:
                        DrawQuadCommand(quad);
                        break;
                    case DrawText text:
                        DrawTextCommand(text);
                        break;
                    case DrawNineSlice slice:
                        DrawNineSliceCommand(slice);
                        break;
                    default:
                        throw new NotSupportedException(
                            FormattableString.Invariant($"Unsupported draw command '{command.GetType().Name}'."));
                }
            }
        }
        finally
        {
            End();
        }
    }

    /// <summary>Builds the matrix that maps world units to screen pixels.</summary>
    /// <param name="camera">The camera to convert.</param>
    /// <returns>The batch transform.</returns>
    public static Matrix TransformOf(CameraView camera)
    {
        float scale = camera.Scale;
        return Matrix.CreateScale(scale, scale, 1f)
            * Matrix.CreateTranslation(-camera.OriginX * scale, -camera.OriginY * scale, 0f);
    }

    private void DrawSpriteCommand(DrawSprite sprite)
    {
        if (sprite.Destination.IsEmpty)
        {
            return;
        }

        ITextureHandle? texture = _textures.Get(sprite.Asset);
        if (texture is null)
        {
            return;
        }

        _batch.Draw(texture, sprite.Destination, sprite.Source, sprite.Tint, sprite.Flip);
    }

    private void DrawQuadCommand(DrawQuad quad)
    {
        if (quad.Destination.IsEmpty)
        {
            return;
        }

        _batch.Draw(_textures.GetWhite(), quad.Destination, null, quad.Color, SpriteFlip.None);
    }

    private void DrawTextCommand(DrawText text)
    {
        if (!_fonts.TryGet(text.Font, out FontAtlas? atlas))
        {
            return;
        }

        foreach (DrawSprite glyph in TextLayout.Layout(
            atlas,
            text.Text,
            text.Position,
            text.Color,
            text.Layer,
            text.YSort,
            text.Align))
        {
            DrawSpriteCommand(glyph);
        }
    }

    private void DrawNineSliceCommand(DrawNineSlice slice)
    {
        ITextureHandle? texture = _textures.Get(slice.Asset);
        if (texture is null)
        {
            return;
        }

        foreach (DrawSprite part in NineSlice.Expand(
            slice.Asset,
            slice.Destination,
            slice.Border,
            slice.Tint,
            slice.Layer,
            slice.YSort,
            texture.Width,
            texture.Height))
        {
            _batch.Draw(texture, part.Destination, part.Source, part.Tint, part.Flip);
        }
    }

    private void RestartCamera(CameraView camera)
    {
        if (camera == _camera)
        {
            return;
        }

        End();
        _camera = camera;
        Begin();
    }

    private void RestartScissor(RectI? scissor)
    {
        if (scissor == _scissor)
        {
            return;
        }

        End();
        _scissor = scissor;
        Begin();
    }

    private void Begin()
    {
        _batch.Begin(new SpriteBatchSettings(TransformOf(_camera), _scissor));
        _begun = true;
    }

    private void End()
    {
        if (!_begun)
        {
            return;
        }

        _batch.End();
        _begun = false;
    }
}
