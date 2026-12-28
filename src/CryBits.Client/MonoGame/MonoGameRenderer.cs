using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Sprites;
using CryBits.Rendering.Text;
using Microsoft.Xna.Framework;

namespace CryBits.Client.MonoGame;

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
/// The renderer never touches a render target on its own. The composition contract is: call
/// <see cref="BeginFrame"/> once at the start of a frame (which unbinds any target left behind), then
/// bind a host render target if the pass needs one, then call <see cref="Draw(DrawList, CameraView)"/>
/// for each pass. A target bound between <see cref="BeginFrame"/> and a draw is preserved, so a host
/// can compose world and UI passes into its own targets and resolve them itself.
/// </para>
/// <para>
/// <see cref="Draw(SceneFrame)"/> activates the frame's content revision when the cache is on a
/// different one. That keeps a host that builds a new frame from a newer catalog from drawing its
/// asset identities against the previous revision's uploads; the cache disposes the old uploads and
/// reprovisions lazily.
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
    public MonoGameRenderer(ISpriteBatch batch, ITextureCache textures, IGraphicsState graphics, FontAtlasCatalog fonts)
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

    /// <summary>Begins a frame by unbinding any render target left by a host pass.</summary>
    /// <remarks>
    /// Call once per frame before binding a host target and before the first draw. Calling it twice is
    /// harmless but redundant; it never touches the content revision or the batch.
    /// </remarks>
    public void BeginFrame()
    {
        End();
        _graphics.ResetRenderTarget();
    }

    /// <summary>Draws one composed scene frame.</summary>
    /// <param name="frame">The frame to draw.</param>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// A frame built from a different revision than the active cache activates that revision first.
    /// The cache disposes the previous uploads; the draw then re-uploads on demand.
    /// </remarks>
    public void Draw(SceneFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (_textures.Revision != frame.Revision)
        {
            _textures.Activate(frame.Revision);
        }

        Draw(frame.DrawList, frame.Camera);
    }

    /// <summary>Draws a draw list with a camera transform.</summary>
    /// <param name="drawList">The commands to execute.</param>
    /// <param name="camera">The world-to-screen transform.</param>
    /// <exception cref="ArgumentNullException"><paramref name="drawList"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The draw does not reset the render target: call <see cref="BeginFrame"/> at the start of the
    /// frame and bind the target the pass should reach. A batch left open by a previous call is closed
    /// before this one begins, so a failure cannot leak an open batch into the next pass.
    /// </remarks>
    public void Draw(DrawList drawList, CameraView camera)
    {
        ArgumentNullException.ThrowIfNull(drawList);

        End();
        _camera = camera;
        _scissor = null;
        Begin();

        try
        {
            foreach (var command in drawList.Items)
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
                            FormattableString.Invariant($"Unsupported draw command '{command.GetType().Name}'.")
                        );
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
        var scale = camera.Scale;
        return Matrix.CreateScale(scale, scale, 1f)
            * Matrix.CreateTranslation(-camera.OriginX * scale, -camera.OriginY * scale, 0f);
    }

    private void DrawSpriteCommand(DrawSprite sprite)
    {
        if (sprite.Destination.IsEmpty)
        {
            return;
        }

        var texture = _textures.Get(sprite.Asset);
        if (texture is null)
        {
            return;
        }

        _batch.Draw(
            texture,
            sprite.Destination,
            sprite.Source,
            Blended(sprite.Tint, sprite.Additive),
            sprite.Flip,
            sprite.Rotation
        );
    }

    // Premultiplied colour with no alpha adds to what is behind, so glows need no second batch.
    private static Rgba Blended(Rgba color, bool additive)
    {
        var premultiplied = Premultiplied(color);
        return additive ? new Rgba(premultiplied.R, premultiplied.G, premultiplied.B, 0) : premultiplied;
    }

    // Draw lists carry straight alpha and the batch blends premultiplied colour.
    private static Rgba Premultiplied(Rgba color) =>
        new((byte)(color.R * color.A / 255), (byte)(color.G * color.A / 255), (byte)(color.B * color.A / 255), color.A);

    private void DrawQuadCommand(DrawQuad quad)
    {
        if (quad.Destination.IsEmpty)
        {
            return;
        }

        _batch.Draw(_textures.GetWhite(), quad.Destination, null, Blended(quad.Color, quad.Additive), SpriteFlip.None);
    }

    private void DrawTextCommand(DrawText text)
    {
        if (!_fonts.TryGet(text.Font, out var atlas))
        {
            return;
        }

        foreach (
            var glyph in TextLayout.Layout(
                atlas,
                text.Text,
                text.Position,
                text.Color,
                text.Layer,
                text.YSort,
                text.Align
            )
        )
        {
            DrawSpriteCommand(glyph);
        }
    }

    private void DrawNineSliceCommand(DrawNineSlice slice)
    {
        var texture = _textures.Get(slice.Asset);
        if (texture is null)
        {
            return;
        }

        foreach (
            var part in NineSlice.Expand(
                slice.Asset,
                slice.Destination,
                slice.Border,
                slice.Tint,
                slice.Layer,
                slice.YSort,
                texture.Width,
                texture.Height
            )
        )
        {
            _batch.Draw(texture, part.Destination, part.Source, Premultiplied(part.Tint), part.Flip);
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
