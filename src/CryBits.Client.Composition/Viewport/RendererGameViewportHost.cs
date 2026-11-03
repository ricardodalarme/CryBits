using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CryBits.Client.UI.Views.Controls;

namespace CryBits.Client.Composition.Viewport;

/// <summary>
/// Supplies the presented frame of the game's renderer.
/// </summary>
/// <remarks>
/// <para>
/// This is the narrow edge a MonoGame surface will implement later. The host asks for the current frame as
/// an Avalonia <see cref="IImage"/> and draws it into the control's <see cref="DrawingContext"/>; the
/// control never sees a graphics device, a swap chain, or a platform handle.
/// </para>
/// <para>
/// <b>Deferred scope.</b> Native MonoGame-in-Avalonia interop needs a top-level handle, a device-lost reset
/// policy, and a CI-safe test without a window server. W8-H does not ship it: the default source returns
/// <see langword="null"/> and the host presents its own DrawingContext surface, which keeps the shell
/// runnable and the interface honest.
/// </para>
/// </remarks>
public interface IRendererSurfaceSource
{
    /// <summary>Gets the current frame, or <see langword="null"/> when no device frame is available.</summary>
    /// <param name="pixelSize">The surface size in device pixels.</param>
    /// <returns>The frame to present, or <see langword="null"/>.</returns>
    IImage? GetFrame(PixelSize pixelSize);

    /// <summary>Creates device resources for the surface.</summary>
    /// <param name="pixelSize">The surface size in device pixels.</param>
    void Create(PixelSize pixelSize);

    /// <summary>Resizes device resources.</summary>
    /// <param name="pixelSize">The new surface size in device pixels.</param>
    void Resize(PixelSize pixelSize);

    /// <summary>Destroys device resources.</summary>
    void Destroy();
}

/// <summary>
/// The game viewport host that presents through a real Avalonia drawing context.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Render"/> always draws into the control's own drawing context, which is the contract
/// <see cref="IGameViewportHost"/> chose. When a renderer surface is available its frame is drawn; before
/// the device exists, the host paints the surface background so the control has a visible, sized area
/// instead of an empty hole.
/// </para>
/// <para>
/// Bitmap-backed presentation is deliberate: it needs no platform handle and works in the headless test
/// host. The native MonoGame child-window path remains deferred and is reported as such.
/// </para>
/// </remarks>
public sealed class RendererGameViewportHost : IGameViewportHost
{
    private static readonly IBrush SurfaceBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x18));

    private readonly IRendererSurfaceSource? _renderer;
    private PixelSize _pixelSize;

    /// <summary>Creates the host.</summary>
    /// <param name="renderer">The renderer surface source, or <see langword="null"/> for the placeholder.</param>
    public RendererGameViewportHost(IRendererSurfaceSource? renderer = null)
    {
        _renderer = renderer;
    }

    /// <summary>Returns whether a surface is currently created.</summary>
    public bool IsCreated { get; private set; }

    /// <summary>The last arranged bounds.</summary>
    public GameViewportBounds Bounds { get; private set; }

    /// <summary>The number of render calls.</summary>
    public int RenderCount { get; private set; }

    /// <summary>Returns whether the last render received a drawing context.</summary>
    public bool ReceivedDrawingContext { get; private set; }

    /// <summary>Returns whether a renderer frame was presented rather than the placeholder.</summary>
    public bool PresentedRendererFrame { get; private set; }

    /// <summary>The number of create calls.</summary>
    public int CreateCount { get; private set; }

    /// <summary>The number of resize calls.</summary>
    public int ResizeCount { get; private set; }

    /// <summary>The number of destroy calls.</summary>
    public int DestroyCount { get; private set; }

    /// <inheritdoc />
    public void Create(in GameViewportBounds bounds)
    {
        if (bounds.IsEmpty)
        {
            return;
        }

        Bounds = bounds;
        _pixelSize = ToPixelSize(bounds);
        _renderer?.Create(_pixelSize);
        IsCreated = true;
        CreateCount++;
    }

    /// <inheritdoc />
    public void Resize(in GameViewportBounds bounds)
    {
        Bounds = bounds;

        if (bounds.IsEmpty)
        {
            return;
        }

        var size = ToPixelSize(bounds);
        if (size == _pixelSize)
        {
            return;
        }

        _pixelSize = size;
        _renderer?.Resize(size);
        ResizeCount++;
    }

    /// <inheritdoc />
    public void Render(DrawingContext context, in GameViewportBounds bounds)
    {
        ArgumentNullException.ThrowIfNull(context);

        Bounds = bounds;
        ReceivedDrawingContext = true;
        RenderCount++;

        if (bounds.IsEmpty)
        {
            return;
        }

        var destination = new Rect(0, 0, bounds.Width, bounds.Height);

        // The background is always painted first: a transparent or undrawn surface reads as a layout bug,
        // and the placeholder path has no device frame to show.
        context.FillRectangle(SurfaceBrush, destination);

        IImage? frame = _renderer?.GetFrame(_pixelSize);
        PresentedRendererFrame = frame is not null;

        if (frame is not null)
        {
            context.DrawImage(frame, destination);
        }
    }

    /// <inheritdoc />
    public void Destroy()
    {
        _renderer?.Destroy();
        IsCreated = false;
        DestroyCount++;
    }

    private static PixelSize ToPixelSize(in GameViewportBounds bounds) =>
        new(
            Math.Max(1, (int)Math.Round(bounds.Width * bounds.DpiScale)),
            Math.Max(1, (int)Math.Round(bounds.Height * bounds.DpiScale)));
}
