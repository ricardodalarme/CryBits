using CryBits.Rendering.DrawLists;
using Microsoft.Xna.Framework;

namespace CryBits.Client.MonoGame;

/// <summary>
/// The settings a sprite batch begins with.
/// </summary>
/// <param name="Transform">The world-to-screen matrix.</param>
/// <param name="Scissor">The viewport-pixel clip rectangle, or <see langword="null"/> for none.</param>
public readonly record struct SpriteBatchSettings(Matrix Transform, RectI? Scissor);

/// <summary>
/// The <see cref="Microsoft.Xna.Framework.Graphics.SpriteBatch"/> surface the renderer depends on.
/// </summary>
/// <remarks>
/// SpriteBatch needs a real graphics device, which a test host may not have. This interface is the
/// seam: <see cref="SpriteBatchAdapter"/> forwards to the real batch, and a recording implementation
/// asserts the command mapping in a headless test. The renderer never inspects a device directly.
/// </remarks>
public interface ISpriteBatch
{
    /// <summary>Begins a batch with a transform and optional clip.</summary>
    /// <param name="settings">The batch settings.</param>
    void Begin(SpriteBatchSettings settings);

    /// <summary>Ends the current batch.</summary>
    void End();

    /// <summary>Draws one sprite.</summary>
    /// <param name="texture">The texture to draw.</param>
    /// <param name="destination">The destination rectangle in draw-list space.</param>
    /// <param name="source">The source rectangle in texture pixels, or <see langword="null"/> for the whole texture.</param>
    /// <param name="tint">The color multiplied into the texture.</param>
    /// <param name="flip">The mirroring to apply.</param>
    /// <param name="rotation">Degrees clockwise about the middle of the destination.</param>
    void Draw(ITextureHandle texture, RectF destination, RectF? source, Rgba tint, SpriteFlip flip, int rotation = 0);
}
