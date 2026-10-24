using CryBits.Core.Math;
using CryBits.Presentation.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Camera;

/// <summary>
/// A mutable camera that follows a target and produces immutable <see cref="CameraView"/> values.
/// </summary>
/// <remarks>
/// <para>
/// The camera is the rendering-side counterpart of <see cref="Camera2D"/>. It keeps the same
/// integer-only contract and adds rational zoom, which a content editor needs when it magnifies a map
/// beyond a whole pixel per world unit. Following is expressed as an instant centre, a bounded step,
/// or a bounds clamp; the camera never reads a clock, so the host decides how often to call it.
/// </para>
/// <para>
/// The origin is always snapped to the pixel grid. For a rational zoom the grid step is
/// <c>ZoomDenominator / gcd(ZoomNumerator, ZoomDenominator)</c> world units, the largest step that
/// maps to a whole pixel. A camera that is on the grid produces the same pixels on every host, and a
/// sprite is never sampled half a pixel off.
/// </para>
/// </remarks>
public sealed class RenderCamera
{
    private CameraView _view;

    /// <summary>Creates a camera at the world origin.</summary>
    /// <param name="viewportWidth">The viewport width in pixels; must be positive.</param>
    /// <param name="viewportHeight">The viewport height in pixels; must be positive.</param>
    /// <param name="worldUnitsPerPixel">
    /// How many world units one screen pixel covers; must be positive. The default matches a 32-pixel
    /// tile at <see cref="WorldUnits.PerTile"/> world units per tile.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension or the scale is not positive.</exception>
    public RenderCamera(int viewportWidth, int viewportHeight, int worldUnitsPerPixel = 32)
    {
        _view = new CameraView(0, 0, 1, worldUnitsPerPixel, viewportWidth, viewportHeight);
    }

    /// <summary>Creates a camera from an existing view.</summary>
    /// <param name="view">The initial view.</param>
    public RenderCamera(CameraView view)
    {
        _view = Snap(view);
    }

    /// <summary>The current immutable view.</summary>
    public CameraView View => _view;

    /// <summary>The viewport width in pixels.</summary>
    public int ViewportWidth => _view.ViewportWidth;

    /// <summary>The viewport height in pixels.</summary>
    public int ViewportHeight => _view.ViewportHeight;

    /// <summary>The world position drawn at screen pixel zero.</summary>
    public WorldPosition Origin => _view.Origin;

    /// <summary>The number of world units covered by one viewport width.</summary>
    public int ViewportWidthUnits => (int)FloorDiv((long)_view.ViewportWidth * _view.ZoomDenominator, _view.ZoomNumerator);

    /// <summary>The number of world units covered by one viewport height.</summary>
    public int ViewportHeightUnits => (int)FloorDiv((long)_view.ViewportHeight * _view.ZoomDenominator, _view.ZoomNumerator);

    /// <summary>Creates a camera from the presentation camera.</summary>
    /// <param name="camera">The presentation camera.</param>
    /// <returns>A render camera with the same integer transform.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="camera"/> is <see langword="null"/>.</exception>
    public static RenderCamera FromCamera2D(Camera2D camera) => new(CameraView.FromCamera2D(camera));

    /// <summary>Snaps a world position down to the camera's pixel grid.</summary>
    /// <param name="world">The world position.</param>
    /// <returns>The top-left world unit of the pixel that contains <paramref name="world"/>.</returns>
    public WorldPosition SnapToPixel(WorldPosition world)
    {
        int step = PixelStep();
        return new WorldPosition(
            (int)(FloorDiv(world.X, step) * step),
            (int)(FloorDiv(world.Y, step) * step));
    }

    /// <summary>Places the camera origin at a world position, snapped to the pixel grid.</summary>
    /// <param name="origin">The world position to draw at screen pixel (0, 0).</param>
    public void SetOrigin(WorldPosition origin)
    {
        _view = _view.WithOrigin(SnapToPixel(origin));
    }

    /// <summary>Centres the viewport on a world position.</summary>
    /// <param name="target">The world position to centre, snapped to the pixel grid.</param>
    /// <remarks>
    /// Centring rounds the half-viewport down, so an even and an odd viewport both stay on the pixel
    /// grid and the target lands on the same pixel relative to the viewport on every host.
    /// </remarks>
    public void CenterOn(WorldPosition target)
    {
        SetOrigin(CenterOrigin(target));
    }

    /// <summary>Moves the camera towards a centred target by at most a bounded step.</summary>
    /// <param name="target">The world position to centre.</param>
    /// <param name="maxStepUnits">The maximum distance to move each axis this call, in world units.</param>
    /// <returns><see langword="true"/> when the camera reached the target origin.</returns>
    /// <remarks>
    /// The step is rounded down to whole pixels with a floor of one pixel, so a smooth follow never
    /// lands between pixels and never overshoots. A non-positive <paramref name="maxStepUnits"/> leaves
    /// the camera unchanged and reports whether it is already on target.
    /// </remarks>
    public bool MoveTowards(WorldPosition target, int maxStepUnits)
    {
        WorldPosition desired = SnapToPixel(CenterOrigin(target));

        if (maxStepUnits <= 0)
        {
            return Origin == desired;
        }

        int stepPixels = (int)Math.Max(1L, (long)maxStepUnits * _view.ZoomNumerator / _view.ZoomDenominator);
        int step = (int)Math.Max(1L, (long)stepPixels * _view.ZoomDenominator / _view.ZoomNumerator);

        var x = Step(Origin.X, desired.X, step);
        var y = Step(Origin.Y, desired.Y, step);
        _view = _view.WithOrigin(SnapToPixel(new WorldPosition(x, y)));

        return Origin == desired;
    }

    /// <summary>Constrains the origin so the viewport stays inside a world rectangle.</summary>
    /// <param name="bounds">The world rectangle the viewport may show.</param>
    /// <remarks>
    /// A viewport wider or taller than the bounds is pinned to the bounds' leading edge rather than
    /// being centred, which is what a small map in a large window expects. The clamp preserves pixel
    /// alignment, so the origin stays on the pixel grid.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> is empty.</exception>
    public void ClampTo(WorldBounds bounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bounds.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bounds.Height, 0);

        int step = PixelStep();
        int minX = (int)(FloorDiv(bounds.X, step) * step);
        int minY = (int)(FloorDiv(bounds.Y, step) * step);
        int maxX = (int)(FloorDiv(bounds.Right, step) * step) - ViewportWidthUnits;
        int maxY = (int)(FloorDiv(bounds.Bottom, step) * step) - ViewportHeightUnits;

        _view = Snap(_view.WithOrigin(new WorldPosition(
            ClampAxis(Origin.X, minX, maxX),
            ClampAxis(Origin.Y, minY, maxY))));
    }

    /// <summary>Returns whether a world position is inside the viewport.</summary>
    /// <param name="world">The world position.</param>
    /// <returns><see langword="true"/> when the position is inside the visible world rectangle.</returns>
    public bool IsVisible(WorldPosition world)
    {
        WorldBounds visible = _view.VisibleWorld;
        return world.X >= visible.X
            && world.Y >= visible.Y
            && world.X < visible.Right
            && world.Y < visible.Bottom;
    }

    /// <summary>Resizes the viewport while keeping the same centre.</summary>
    /// <param name="width">The new viewport width in pixels; must be positive.</param>
    /// <param name="height">The new viewport height in pixels; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is not positive.</exception>
    public void Resize(int width, int height)
    {
        WorldPosition centre = ScreenToWorld(new ScreenPoint(_view.ViewportWidth / 2, _view.ViewportHeight / 2));
        _view = Snap(_view.WithViewport(width, height));
        CenterOn(centre);
    }

    /// <summary>Maps a screen pixel back to a world position.</summary>
    /// <param name="screen">The screen pixel.</param>
    /// <returns>The world position of the pixel's top-left corner.</returns>
    public WorldPosition ScreenToWorld(ScreenPoint screen) => _view.ScreenToWorld(screen);

    /// <summary>Returns the viewport rectangle intersected with a pixel rectangle.</summary>
    /// <param name="rect">The rectangle to clip.</param>
    /// <returns>The visible part of the rectangle.</returns>
    public RectI IntersectViewport(RectI rect) => _view.Viewport.Intersect(rect);

    /// <summary>Snaps a view's origin onto the pixel grid.</summary>
    /// <param name="view">The view to snap.</param>
    /// <returns>The snapped view.</returns>
    private static CameraView Snap(CameraView view)
    {
        int step = PixelStep(view);
        return view.WithOrigin(new WorldPosition(
            (int)(FloorDiv(view.OriginX, step) * step),
            (int)(FloorDiv(view.OriginY, step) * step)));
    }

    /// <summary>The pixel grid step of the current view.</summary>
    private int PixelStep() => PixelStep(_view);

    /// <summary>The pixel grid step of a view.</summary>
    private static int PixelStep(CameraView view)
    {
        long divisor = Gcd(view.ZoomNumerator, view.ZoomDenominator);
        return (int)(view.ZoomDenominator / divisor);
    }

    /// <summary>Computes the greatest common divisor.</summary>
    private static long Gcd(long left, long right)
    {
        while (right != 0)
        {
            (left, right) = (right, left % right);
        }

        return left;
    }

    private WorldPosition CenterOrigin(WorldPosition target)
    {
        return new WorldPosition(
            checked(target.X - (ViewportWidthUnits / 2)),
            checked(target.Y - (ViewportHeightUnits / 2)));
    }

    private static int Step(int value, int target, int step)
    {
        var remaining = (long)target - value;
        if (remaining == 0)
        {
            return value;
        }

        if (remaining > 0)
        {
            return remaining <= step ? target : value + step;
        }

        return -remaining <= step ? target : value - step;
    }

    private static int ClampAxis(int value, int min, int max)
    {
        if (max < min)
        {
            return min;
        }

        return Math.Clamp(value, min, max);
    }

    private static long FloorDiv(long value, long divisor)
    {
        long quotient = value / divisor;
        if (value % divisor < 0)
        {
            quotient--;
        }

        return quotient;
    }
}
