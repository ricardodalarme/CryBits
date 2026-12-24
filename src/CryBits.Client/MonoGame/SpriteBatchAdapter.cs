using CryBits.Rendering.DrawLists;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.MonoGame;

/// <summary>
/// Forwards a draw-list frame to a real <see cref="SpriteBatch"/>.
/// </summary>
/// <remarks>
/// <para>
/// The batch is deferred and alpha-blended, with point sampling so pixel art never blurs. The draw
/// list is already ordered by the scene builder, so deferred sorting is exactly the order the list
/// carries; no secondary sort is applied.
/// </para>
/// <para>
/// Scissor state lives on the graphics device, not on the batch, so the adapter sets the device clip
/// rectangle before beginning and enables scissor testing only when a clip is requested. A scissor
/// change mid-list is handled by the renderer restarting the batch.
/// </para>
/// </remarks>
public sealed class SpriteBatchAdapter : ISpriteBatch, IDisposable
{
    private readonly SpriteBatch _batch;
    private readonly GraphicsDevice _device;
    private readonly RasterizerState _scissorState;

    private bool _begun;

    /// <summary>Creates an adapter over a sprite batch.</summary>
    /// <param name="batch">The batch to forward to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="batch"/> is <see langword="null"/>.</exception>
    public SpriteBatchAdapter(SpriteBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        _batch = batch;
        _device = batch.GraphicsDevice;
        _scissorState = new RasterizerState
        {
            CullMode = CullMode.None,
            ScissorTestEnable = true,
        };
    }

    /// <summary>Returns whether a batch is currently open.</summary>
    public bool IsBegun => _begun;

    /// <inheritdoc />
    public void Begin(SpriteBatchSettings settings)
    {
        if (_begun)
        {
            throw new InvalidOperationException("A sprite batch is already open.");
        }

        RasterizerState? rasterizer = null;
        if (settings.Scissor is { } scissor)
        {
            _device.ScissorRectangle = new Rectangle(scissor.X, scissor.Y, scissor.Width, scissor.Height);
            rasterizer = _scissorState;
        }

        _batch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.PointClamp,
            DepthStencilState.None,
            rasterizer,
            effect: null,
            settings.Transform);

        _begun = true;
    }

    /// <inheritdoc />
    public void End()
    {
        if (!_begun)
        {
            return;
        }

        _batch.End();
        _begun = false;
    }

    /// <inheritdoc />
    public void Draw(ITextureHandle texture, RectF destination, RectF? source, Rgba tint, SpriteFlip flip, int rotation = 0)
    {
        ArgumentNullException.ThrowIfNull(texture);

        if (!_begun)
        {
            throw new InvalidOperationException("A sprite batch must be open before drawing.");
        }

        if (texture is not Texture2DHandle handle)
        {
            throw new ArgumentException("The texture was not created by this backend.", nameof(texture));
        }

        Rectangle? sourceRectangle = source is { } sourceRect
            ? new Rectangle(
                (int)sourceRect.X,
                (int)sourceRect.Y,
                (int)sourceRect.Width,
                (int)sourceRect.Height)
            : null;

        float sourceWidth = sourceRectangle?.Width ?? handle.Width;
        float sourceHeight = sourceRectangle?.Height ?? handle.Height;

        var scale = new Vector2(
            sourceWidth <= 0f ? 1f : destination.Width / sourceWidth,
            sourceHeight <= 0f ? 1f : destination.Height / sourceHeight);

        SpriteEffects effects = SpriteEffects.None;
        if ((flip & SpriteFlip.Horizontal) != 0)
        {
            effects |= SpriteEffects.FlipHorizontally;
        }

        if ((flip & SpriteFlip.Vertical) != 0)
        {
            effects |= SpriteEffects.FlipVertically;
        }

        // A turned sprite turns about its middle, so it is placed by its middle.
        var origin = rotation == 0 ? Vector2.Zero : new Vector2(sourceWidth / 2f, sourceHeight / 2f);
        var position = rotation == 0
            ? new Vector2(destination.X, destination.Y)
            : new Vector2(destination.X + (destination.Width / 2f), destination.Y + (destination.Height / 2f));

        _batch.Draw(
            handle.Texture,
            position,
            sourceRectangle,
            new Color(tint.R, tint.G, tint.B, tint.A),
            MathHelper.ToRadians(rotation),
            origin,
            scale,
            effects,
            layerDepth: 0f);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        End();
        _scissorState.Dispose();
    }
}
