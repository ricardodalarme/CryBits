using Avalonia.Media;

namespace CryBits.Client.UI.Views.Controls;

/// <summary>
/// The arranged size and DPI scale of a hosted game viewport.
/// </summary>
/// <remarks>
/// The size is in device-independent pixels and the scale is the top level's render scaling, so a host that
/// creates a native surface can size it in device pixels without reading a toolkit.
/// </remarks>
/// <param name="Width">The arranged width in device-independent pixels.</param>
/// <param name="Height">The arranged height in device-independent pixels.</param>
/// <param name="DpiScale">The top level's render scaling; <c>1.0</c> is unscaled.</param>
public readonly record struct GameViewportBounds(double Width, double Height, double DpiScale)
{
    /// <summary>Returns whether the bounds describe no surface.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0 || DpiScale <= 0;
}

/// <summary>
/// The seam that hosts the game's rendering surface inside the Avalonia visual tree.
/// </summary>
/// <remarks>
/// <para>
/// The interface is deliberately narrow: create a surface for the bounds, resize it, present one frame into
/// the Avalonia drawing context, and destroy it. The implementation owns everything platform-specific — a
/// native child window, a swap chain, a MonoGame graphics device, or a render target handed to another
/// process. The Avalonia control never sees a graphics API type.
/// </para>
/// <para>
/// <b>Presentation contract.</b> <see cref="Render(DrawingContext, in GameViewportBounds)"/> receives the
/// Avalonia drawing context and the destination bounds. A host presents its current frame with
/// <c>context.DrawImage(surfaceBitmap, destinationRect)</c>, or with an equivalent drawing call when the
/// surface is a render target it can copy. This is the chosen embedding: the host owns the surface and the
/// control owns the drawing slot, so both a bitmap-backed and a native-child-window host fit the same seam.
/// </para>
/// <para>
/// <b>Deferred scope.</b> This package ships only the seam and a no-op placeholder. The native
/// MonoGame-in-Avalonia interop is W8-H work: it needs a platform view handle, a device-lost/reset policy,
/// and a test that can run on CI without a window server. The placeholder records the lifecycle so the
/// control's create/resize/render/destroy contract is tested now.
/// </para>
/// </remarks>
public interface IGameViewportHost
{
    /// <summary>Creates the rendering surface for the first arranged bounds.</summary>
    /// <param name="bounds">The arranged size and DPI scale.</param>
    void Create(in GameViewportBounds bounds);

    /// <summary>Reports new arranged bounds after the window or DPI changed.</summary>
    /// <param name="bounds">The new size and DPI scale.</param>
    void Resize(in GameViewportBounds bounds);

    /// <summary>Presents one frame into the Avalonia drawing context.</summary>
    /// <param name="context">The drawing context of the control.</param>
    /// <param name="bounds">The destination size and DPI scale.</param>
    /// <remarks>
    /// The host draws its latest surface frame into <paramref name="context"/> at
    /// <paramref name="bounds"/>. It must not retain the context or the drawing call's state after the
    /// method returns.
    /// </remarks>
    void Render(DrawingContext context, in GameViewportBounds bounds);

    /// <summary>Destroys the surface and releases the device resources.</summary>
    void Destroy();
}

/// <summary>
/// A host that creates no surface and records the lifecycle calls.
/// </summary>
/// <remarks>
/// The placeholder keeps the shell runnable and gives the headless tests an observable create/resize/render
/// sequence. It never allocates a device, so the UI tests run without a GPU.
/// </remarks>
public sealed class PlaceholderGameViewportHost : IGameViewportHost
{
    /// <summary>Returns whether a surface is currently created.</summary>
    public bool IsCreated { get; private set; }

    /// <summary>The last arranged bounds.</summary>
    public GameViewportBounds Bounds { get; private set; }

    /// <summary>The number of create calls.</summary>
    public int CreateCount { get; private set; }

    /// <summary>The number of resize calls.</summary>
    public int ResizeCount { get; private set; }

    /// <summary>The number of render calls.</summary>
    public int RenderCount { get; private set; }

    /// <summary>Returns whether the last render call received a usable drawing context.</summary>
    public bool ReceivedDrawingContext { get; private set; }

    /// <summary>The number of destroy calls.</summary>
    public int DestroyCount { get; private set; }

    /// <inheritdoc />
    public void Create(in GameViewportBounds bounds)
    {
        IsCreated = true;
        Bounds = bounds;
        CreateCount++;
    }

    /// <inheritdoc />
    public void Resize(in GameViewportBounds bounds)
    {
        Bounds = bounds;
        ResizeCount++;
    }

    /// <inheritdoc />
    public void Render(DrawingContext context, in GameViewportBounds bounds)
    {
        Bounds = bounds;
        ReceivedDrawingContext = context is not null;
        RenderCount++;
    }

    /// <inheritdoc />
    public void Destroy()
    {
        IsCreated = false;
        DestroyCount++;
    }
}
