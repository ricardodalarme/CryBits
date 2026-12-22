using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// A GPU-backed texture created by <see cref="MonoGameTextureFactory"/>.
/// </summary>
/// <remarks>
/// The wrapper is public so a composition root can hold a typed reference, but the only member a
/// renderer needs is the <see cref="ITextureHandle"/> contract. Disposing the wrapper disposes the
/// texture exactly once.
/// </remarks>
public sealed class Texture2DHandle : ITextureHandle
{
    private bool _disposed;

    /// <summary>Wraps an uploaded texture.</summary>
    /// <param name="texture">The texture the cache owns.</param>
    /// <exception cref="ArgumentNullException"><paramref name="texture"/> is <see langword="null"/>.</exception>
    public Texture2DHandle(Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);

        Texture = texture;
    }

    /// <summary>The uploaded texture.</summary>
    public Texture2D Texture { get; }

    /// <inheritdoc />
    public int Width => Texture.Width;

    /// <inheritdoc />
    public int Height => Texture.Height;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Texture.Dispose();
        _disposed = true;
    }
}
