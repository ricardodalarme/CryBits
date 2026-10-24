using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Skia;

/// <summary>
/// An Avalonia custom draw operation that renders a draw list with SkiaSharp.
/// </summary>
/// <remarks>
/// <para>
/// Avalonia hands the operation a drawing context and, when the Skia renderer is active, an
/// <see cref="ISkiaSharpApiLeaseFeature"/> whose canvas is already transformed into the operation's
/// local coordinates. The renderer takes that lease and draws the frame directly, so pan and zoom never
/// round-trip through a bitmap and nothing is copied to the CPU.
/// </para>
/// <para>
/// The operation is immutable after construction. A new frame is a new operation; Avalonia compares
/// operations by reference because the draw list and camera are value snapshots.
/// </para>
/// </remarks>
public sealed class SkiaMapDrawOperation : ICustomDrawOperation
{
    private readonly SkiaMapRenderer _renderer;
    private readonly DrawList _drawList;
    private readonly CameraView _camera;
    private readonly RectI _bounds;

    /// <summary>Creates a draw operation for one frame.</summary>
    /// <param name="renderer">The renderer that owns the image cache and fonts.</param>
    /// <param name="drawList">The draw list to render.</param>
    /// <param name="camera">The camera the list was built for.</param>
    /// <param name="bounds">The operation bounds in Avalonia coordinates.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="renderer"/> or <paramref name="drawList"/> is <see langword="null"/>.
    /// </exception>
    public SkiaMapDrawOperation(SkiaMapRenderer renderer, DrawList drawList, CameraView camera, RectI bounds)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(drawList);

        _renderer = renderer;
        _drawList = drawList;
        _camera = camera;
        _bounds = bounds;
    }

    /// <summary>Activates a content revision for the next rendered frame.</summary>
    /// <param name="revision">The revision to activate.</param>
    public void Activate(ContentRevision revision) => _renderer.Activate(revision);

    /// <inheritdoc />
    public Rect Bounds => new(_bounds.X, _bounds.Y, _bounds.Width, _bounds.Height);

    /// <inheritdoc />
    public bool HitTest(Point p) => Bounds.Contains(p);

    /// <inheritdoc />
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    /// <inheritdoc />
    public void Render(ImmediateDrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.TryGetFeature<ISkiaSharpApiLeaseFeature>(out ISkiaSharpApiLeaseFeature? feature))
        {
            return;
        }

        using ISkiaSharpApiLease lease = feature.Lease();
        _renderer.Draw(_drawList, _camera, new SkiaCanvas(lease.SkCanvas), _bounds);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // The renderer owns the image cache and fonts; the operation owns no unmanaged state.
    }
}
