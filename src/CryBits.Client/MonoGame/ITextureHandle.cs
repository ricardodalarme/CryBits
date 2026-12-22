using CryBits.Rendering.Assets;

namespace CryBits.Rendering.MonoGame;

/// <summary>A backend-uploaded texture that a sprite batch can draw.</summary>
/// <remarks>
/// The handle hides <c>Texture2D</c> behind an interface so the command-to-batch mapping can be tested
/// without a graphics device. The real implementation is <see cref="Texture2DHandle"/>; a test can
/// supply a recording handle.
/// </remarks>
public interface ITextureHandle : IDisposable
{
    /// <summary>The texture width in pixels.</summary>
    int Width { get; }

    /// <summary>The texture height in pixels.</summary>
    int Height { get; }
}

/// <summary>Uploads decoded asset images into backend textures.</summary>
/// <remarks>
/// A factory is the only place that touches a <c>GraphicsDevice</c>. Keeping creation behind this
/// interface lets <see cref="TextureCache"/> enforce revision activation and single-upload semantics
/// in a headless test.
/// </remarks>
public interface ITextureFactory
{
    /// <summary>Uploads one decoded image.</summary>
    /// <param name="image">The decoded pixels.</param>
    /// <returns>The uploaded texture, owned by the cache.</returns>
    ITextureHandle Create(AssetImage image);
}
