using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Rendering.MonoGame;

/// <summary>
/// The device-level state a frame boundary must reset.
/// </summary>
/// <remarks>
/// A frame always starts on the back buffer: a previous frame or a host post-process may have left a
/// render target bound. Resetting it explicitly prevents the next scene from being composed into a
/// stale target, which is the classic "invisible world" bug after a UI pass.
/// </remarks>
public interface IGraphicsState
{
    /// <summary>Unbinds any render target so drawing reaches the back buffer.</summary>
    void ResetRenderTarget();
}

/// <summary>
/// Resets the state of a real <see cref="GraphicsDevice"/> at a frame boundary.
/// </summary>
public sealed class GraphicsState : IGraphicsState
{
    private readonly GraphicsDevice _device;

    /// <summary>Creates the state over a device.</summary>
    /// <param name="device">The device to reset.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is <see langword="null"/>.</exception>
    public GraphicsState(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        _device = device;
    }

    /// <inheritdoc />
    public void ResetRenderTarget() => _device.SetRenderTarget(null);
}
