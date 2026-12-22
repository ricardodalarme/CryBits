using CryBits.Core.Math;

namespace CryBits.Presentation.Camera;

/// <summary>
/// An integer-only camera mapping world units to screen pixels.
/// </summary>
/// <remarks>
/// <para>
/// The camera owns the origin of the visible world rectangle and a fixed <see cref="UnitsPerPixel"/>
/// scale. Both transforms are integer divisions, so the same world position always maps to the same
/// pixel on every host, and the reverse transform lands exactly on the pixel grid. No float rounding,
/// no accumulating drift, and no per-frame state carried in world coordinates.
/// </para>
/// <para>
/// The camera never reads a clock. Following is expressed as either an instant centre or a bounded
/// integer step, so the host decides how often to call it and the result stays deterministic.
/// </para>
/// <para>
/// Pixel snapping is the contract between the two transforms:
/// <c>ScreenToWorld(WorldToScreen(world))</c> equals <see cref="SnapToPixel"/> of that world position.
/// At <see cref="UnitsPerPixel"/> 1 that is the identity. Pass the snapped value to a renderer so
/// sprites that share a pixel stay aligned while entities still collide on their exact integer world
/// positions.
/// </para>
/// </remarks>
public sealed class Camera2D
{
    /// <summary>Creates a camera looking at the world origin.</summary>
    /// <param name="viewportWidth">The viewport width in pixels; must be positive.</param>
    /// <param name="viewportHeight">The viewport height in pixels; must be positive.</param>
    /// <param name="unitsPerPixel">How many world units one pixel covers; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">A dimension or the scale is not positive.</exception>
    public Camera2D(int viewportWidth, int viewportHeight, int unitsPerPixel = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(unitsPerPixel);

        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
        UnitsPerPixel = unitsPerPixel;
        Origin = WorldPosition.Zero;
    }

    /// <summary>The viewport width in pixels.</summary>
    public int ViewportWidth { get; }

    /// <summary>The viewport height in pixels.</summary>
    public int ViewportHeight { get; }

    /// <summary>How many world units one screen pixel covers.</summary>
    public int UnitsPerPixel { get; }

    /// <summary>The viewport width in world units.</summary>
    public int ViewportWidthUnits => checked(ViewportWidth * UnitsPerPixel);

    /// <summary>The viewport height in world units.</summary>
    public int ViewportHeightUnits => checked(ViewportHeight * UnitsPerPixel);

    /// <summary>The world position drawn at screen pixel (0, 0).</summary>
    public WorldPosition Origin { get; private set; }

    /// <summary>Maps a world position to the screen pixel that contains it.</summary>
    /// <param name="world">The world position.</param>
    /// <returns>The containing screen pixel; it may lie outside the viewport.</returns>
    public ScreenPoint WorldToScreen(WorldPosition world)
    {
        return new ScreenPoint(
            IntegerMath.FloorDiv(world.X - Origin.X, UnitsPerPixel),
            IntegerMath.FloorDiv(world.Y - Origin.Y, UnitsPerPixel));
    }

    /// <summary>Maps a screen pixel to the world position at its top-left corner.</summary>
    /// <param name="screen">The screen pixel.</param>
    /// <returns>The world position of the pixel's top-left corner.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public WorldPosition ScreenToWorld(ScreenPoint screen)
    {
        return new WorldPosition(
            checked(Origin.X + (screen.X * UnitsPerPixel)),
            checked(Origin.Y + (screen.Y * UnitsPerPixel)));
    }

    /// <summary>Snaps a world position down to the pixel grid.</summary>
    /// <param name="world">The world position.</param>
    /// <returns>The top-left world position of the pixel containing <paramref name="world"/>.</returns>
    public WorldPosition SnapToPixel(WorldPosition world)
    {
        return new WorldPosition(
            IntegerMath.FloorDiv(world.X, UnitsPerPixel) * UnitsPerPixel,
            IntegerMath.FloorDiv(world.Y, UnitsPerPixel) * UnitsPerPixel);
    }

    /// <summary>Places the camera origin at a world position, snapped to the pixel grid.</summary>
    /// <param name="origin">The world position to draw at screen pixel (0, 0).</param>
    public void SetOrigin(WorldPosition origin)
    {
        Origin = SnapToPixel(origin);
    }

    /// <summary>Centres the viewport on a world position.</summary>
    /// <param name="target">The world position to centre, snapped to the pixel grid.</param>
    /// <remarks>
    /// Centring rounds the half-viewport down, so an even and an odd viewport both stay on the pixel
    /// grid and the target lands on the same pixel relative to the viewport on every host.
    /// </remarks>
    public void CenterOn(WorldPosition target)
    {
        Origin = SnapToPixel(CenterOrigin(target));
    }

    /// <summary>Moves the camera towards a centred target by at most a bounded step.</summary>
    /// <param name="target">The world position to centre.</param>
    /// <param name="maxStepUnits">The maximum distance to move each axis this call, in world units.</param>
    /// <returns><see langword="true"/> when the camera reached the target origin.</returns>
    /// <remarks>
    /// The step is rounded down to whole pixels with a floor of one pixel, so a smooth follow never
    /// lands between pixels and never overshoots. A non-positive <paramref name="maxStepUnits"/>
    /// leaves the camera unchanged and reports whether it is already on target.
    /// </remarks>
    public bool MoveTowards(WorldPosition target, int maxStepUnits)
    {
        WorldPosition desired = SnapToPixel(CenterOrigin(target));

        if (maxStepUnits <= 0)
        {
            return Origin == desired;
        }

        var stepPixels = Math.Max(1, maxStepUnits / UnitsPerPixel);
        var step = stepPixels * UnitsPerPixel;

        var x = Step(Origin.X, desired.X, step);
        var y = Step(Origin.Y, desired.Y, step);
        Origin = new WorldPosition(x, y);

        return Origin == desired;
    }

    /// <summary>Constrains the origin so the viewport stays inside a world rectangle.</summary>
    /// <param name="bounds">The world rectangle the viewport may show.</param>
    /// <remarks>
    /// A viewport wider or taller than the bounds is pinned to the bounds' left or top edge rather
    /// than being centred, which is what a small map in a large window expects. The clamp preserves
    /// pixel alignment, so the origin stays on the pixel grid.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bounds"/> is empty.</exception>
    public void ClampTo(WorldBounds bounds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bounds.Width, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bounds.Height, 0);

        var minX = SnapToPixel(new WorldPosition(bounds.X, bounds.Y)).X;
        var minY = SnapToPixel(new WorldPosition(bounds.X, bounds.Y)).Y;

        var maxX = SnapToPixel(new WorldPosition(bounds.Right, bounds.Bottom)).X - ViewportWidthUnits;
        var maxY = SnapToPixel(new WorldPosition(bounds.Right, bounds.Bottom)).Y - ViewportHeightUnits;

        Origin = new WorldPosition(
            ClampAxis(Origin.X, minX, maxX),
            ClampAxis(Origin.Y, minY, maxY));
    }

    /// <summary>Returns whether a world position is inside the viewport.</summary>
    /// <param name="world">The world position.</param>
    /// <returns><see langword="true"/> when the position is inside the visible world rectangle.</returns>
    public bool IsVisible(WorldPosition world)
    {
        return world.X >= Origin.X
            && world.Y >= Origin.Y
            && world.X < Origin.X + ViewportWidthUnits
            && world.Y < Origin.Y + ViewportHeightUnits;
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
        // A viewport larger than the bounds has max < min; pin to the leading edge instead of
        // producing a value outside the bounds.
        if (max < min)
        {
            return min;
        }

        return Math.Clamp(value, min, max);
    }
}
