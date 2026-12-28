using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Camera;

/// <summary>
/// An immutable, integer-origin camera view: the transform a backend applies to a draw list.
/// </summary>
/// <remarks>
/// <para>
/// The world origin is an integer <see cref="WorldPosition"/>, so following never
/// accumulates float drift. Zoom is a rational number of screen pixels per world unit
/// (<see cref="ZoomNumerator"/> / <see cref="ZoomDenominator"/>), which represents both fixed pixel-art
/// scales such as one pixel per 32 world units and integer magnifications such as 2x or 3/2.
/// </para>
/// <para>
/// Every integer transform floors towards negative infinity, matching the rest of the engine. That
/// makes <c>ScreenToWorld(WorldToScreenPixel(world))</c> the top-left world unit of the pixel that
/// contains that world position, so two sprites that share a pixel stay aligned.
/// </para>
/// <para>
/// The view is a value: a renderer can copy it into a uniform, a matrix, or a canvas transform
/// without sharing mutable state with the camera that produced it.
/// </para>
/// </remarks>
public readonly record struct CameraView
{
    /// <summary>The default pixel-art view: one pixel per 32 world units, at the world origin.</summary>
    public static readonly CameraView Default = new(0, 0, 1, 32, 800, 608);

    /// <summary>Creates a camera view.</summary>
    /// <param name="originX">The world X drawn at screen pixel zero.</param>
    /// <param name="originY">The world Y drawn at screen pixel zero.</param>
    /// <param name="zoomNumerator">The zoom numerator in pixels per world unit; must be positive.</param>
    /// <param name="zoomDenominator">The zoom denominator in world units per pixel; must be positive.</param>
    /// <param name="viewportWidth">The viewport width in pixels; must be positive.</param>
    /// <param name="viewportHeight">The viewport height in pixels; must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The zoom or a viewport dimension is not positive.
    /// </exception>
    public CameraView(
        int originX,
        int originY,
        int zoomNumerator,
        int zoomDenominator,
        int viewportWidth,
        int viewportHeight
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(zoomNumerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(zoomDenominator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);

        OriginX = originX;
        OriginY = originY;
        ZoomNumerator = zoomNumerator;
        ZoomDenominator = zoomDenominator;
        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
    }

    /// <summary>The world X drawn at screen pixel zero.</summary>
    public int OriginX { get; init; }

    /// <summary>The world Y drawn at screen pixel zero.</summary>
    public int OriginY { get; init; }

    /// <summary>The zoom numerator, in screen pixels per world unit.</summary>
    public int ZoomNumerator { get; init; }

    /// <summary>The zoom denominator, in world units per screen pixel.</summary>
    public int ZoomDenominator { get; init; }

    /// <summary>The viewport width in screen pixels.</summary>
    public int ViewportWidth { get; init; }

    /// <summary>The viewport height in screen pixels.</summary>
    public int ViewportHeight { get; init; }

    /// <summary>The scale in screen pixels per world unit.</summary>
    public float Scale => (float)ZoomNumerator / ZoomDenominator;

    /// <summary>The viewport as a pixel rectangle anchored at the origin.</summary>
    public RectI Viewport => new(0, 0, ViewportWidth, ViewportHeight);

    /// <summary>The world origin as a position.</summary>
    public WorldPosition Origin => new(OriginX, OriginY);

    /// <summary>Creates a view with an integer world-units-per-pixel scale.</summary>
    /// <param name="origin">The world position drawn at screen pixel zero.</param>
    /// <param name="viewportWidth">The viewport width in pixels.</param>
    /// <param name="viewportHeight">The viewport height in pixels.</param>
    /// <param name="worldUnitsPerPixel">How many world units one screen pixel covers; must be positive.</param>
    /// <returns>The camera view.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="worldUnitsPerPixel"/> is not positive.</exception>
    public static CameraView FromUnitsPerPixel(
        WorldPosition origin,
        int viewportWidth,
        int viewportHeight,
        int worldUnitsPerPixel
    ) => new(origin.X, origin.Y, 1, worldUnitsPerPixel, viewportWidth, viewportHeight);

    /// <summary>Creates a view from the presentation camera, if the host already owns one.</summary>
    /// <param name="camera">The presentation camera.</param>
    /// <returns>The equivalent immutable view.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="camera"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The presentation camera only supports an integer units-per-pixel scale, so the conversion is
    /// exact. The render camera extends it with rational zoom where a host needs it.
    /// </remarks>
    public static CameraView FromCamera2D(Camera2D camera)
    {
        ArgumentNullException.ThrowIfNull(camera);

        return new CameraView(
            camera.Origin.X,
            camera.Origin.Y,
            1,
            camera.UnitsPerPixel,
            camera.ViewportWidth,
            camera.ViewportHeight
        );
    }

    /// <summary>Returns the view with a different origin.</summary>
    /// <param name="origin">The new world origin.</param>
    /// <returns>The moved view.</returns>
    public CameraView WithOrigin(WorldPosition origin) => this with { OriginX = origin.X, OriginY = origin.Y };

    /// <summary>Returns the view with a different viewport size.</summary>
    /// <param name="width">The viewport width in pixels.</param>
    /// <param name="height">The viewport height in pixels.</param>
    /// <returns>The resized view.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is not positive.</exception>
    public CameraView WithViewport(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        return this with
        {
            ViewportWidth = width,
            ViewportHeight = height,
        };
    }

    /// <summary>Maps a world position to fractional screen pixels.</summary>
    /// <param name="world">The world position.</param>
    /// <returns>The screen position in pixels.</returns>
    public PointF WorldToScreen(WorldPosition world) => WorldToScreen(world.X, world.Y);

    /// <summary>Maps integer world coordinates to fractional screen pixels.</summary>
    /// <param name="worldX">The world X.</param>
    /// <param name="worldY">The world Y.</param>
    /// <returns>The screen position in pixels.</returns>
    public PointF WorldToScreen(int worldX, int worldY) =>
        new(
            ((long)worldX - OriginX) * ZoomNumerator / (float)ZoomDenominator,
            ((long)worldY - OriginY) * ZoomNumerator / (float)ZoomDenominator
        );

    /// <summary>Maps a draw-list rectangle to screen pixels.</summary>
    /// <param name="world">The rectangle in draw-list space.</param>
    /// <returns>The rectangle in screen pixels.</returns>
    public RectF WorldToScreen(RectF world)
    {
        var scale = Scale;
        return new RectF(
            (world.X - OriginX) * scale,
            (world.Y - OriginY) * scale,
            world.Width * scale,
            world.Height * scale
        );
    }

    /// <summary>Maps a world position to the screen pixel that contains it.</summary>
    /// <param name="world">The world position.</param>
    /// <returns>The containing screen pixel; it may lie outside the viewport.</returns>
    public ScreenPoint WorldToScreenPixel(WorldPosition world) =>
        new(
            FloorDiv(((long)world.X - OriginX) * ZoomNumerator, ZoomDenominator),
            FloorDiv(((long)world.Y - OriginY) * ZoomNumerator, ZoomDenominator)
        );

    /// <summary>How many whole screen pixels a distance in world units covers at this zoom.</summary>
    /// <param name="worldUnits">The distance in world units.</param>
    public int PixelsFor(int worldUnits) => FloorDiv((long)worldUnits * ZoomNumerator, ZoomDenominator);

    /// <summary>Maps a screen pixel to the world position at its top-left corner.</summary>
    /// <param name="screen">The screen pixel.</param>
    /// <returns>The world position of the pixel's top-left corner.</returns>
    /// <exception cref="OverflowException">The result is outside the <see cref="int"/> range.</exception>
    public WorldPosition ScreenToWorld(ScreenPoint screen) =>
        new(
            checked(OriginX + FloorDiv((long)screen.X * ZoomDenominator, ZoomNumerator)),
            checked(OriginY + FloorDiv((long)screen.Y * ZoomDenominator, ZoomNumerator))
        );

    /// <summary>The visible world rectangle, rounded outwards to whole world units.</summary>
    /// <remarks>
    /// The width and height are ceiling divisions, so the rectangle always covers every pixel of the
    /// viewport even when the zoom is not an integer scale.
    /// </remarks>
    public WorldBounds VisibleWorld
    {
        get
        {
            var width = checked((int)CeilDiv((long)ViewportWidth * ZoomDenominator, ZoomNumerator));
            var height = checked((int)CeilDiv((long)ViewportHeight * ZoomDenominator, ZoomNumerator));
            return new WorldBounds(OriginX, OriginY, width, height);
        }
    }

    /// <summary>
    /// Holds the view over a map, so nothing outside it is shown. A map narrower or lower than the view is
    /// centred on that axis.
    /// </summary>
    /// <param name="map">The rectangle of the map, in world units.</param>
    /// <param name="step">The grid the origin stays on, usually one art pixel in world units.</param>
    /// <param name="shake">
    /// A shake added to the view. It moves a centred map, and never past the edge of a larger one.
    /// </param>
    public CameraView KeptInside(WorldBounds map, int step, WorldPosition shake = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);

        var view = VisibleWorld;
        return this with
        {
            OriginX = KeptAxis(OriginX, shake.X, view.Width, map.X, map.Width, step),
            OriginY = KeptAxis(OriginY, shake.Y, view.Height, map.Y, map.Height, step),
        };
    }

    private static int KeptAxis(int origin, int shake, int view, int start, int length, int step)
    {
        if (view >= length)
        {
            return start - (FloorDiv((view - (long)length) / 2, step) * step) + shake;
        }

        var last = start + (FloorDiv((long)length - view, step) * step);
        return Math.Clamp(origin + shake, start, last);
    }

    /// <summary>Divides and rounds towards negative infinity using 64-bit arithmetic.</summary>
    /// <param name="value">The dividend.</param>
    /// <param name="divisor">The positive divisor.</param>
    /// <returns>The floored quotient.</returns>
    private static int FloorDiv(long value, int divisor)
    {
        var quotient = value / divisor;
        if (value % divisor < 0)
        {
            quotient--;
        }

        return checked((int)quotient);
    }

    /// <summary>Divides and rounds towards positive infinity using 64-bit arithmetic.</summary>
    /// <param name="value">The dividend.</param>
    /// <param name="divisor">The positive divisor.</param>
    /// <returns>The ceiled quotient.</returns>
    private static long CeilDiv(long value, int divisor)
    {
        var quotient = value / divisor;
        if (value % divisor > 0)
        {
            quotient++;
        }

        return quotient;
    }
}
