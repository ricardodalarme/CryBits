using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Editor.Rendering;

/// <summary>The viewport pixel that contains a world position.</summary>
/// <param name="X">The horizontal pixel.</param>
/// <param name="Y">The vertical pixel.</param>
public readonly record struct CanvasPixel(int X, int Y);

/// <summary>
/// The zoom and pan intent of the map canvas, expressed as an integer <see cref="CameraView"/>.
/// </summary>
/// <remarks>
/// <para>
/// The viewport is editor state, not renderer state: the canvas asks it for a camera view and the
/// Skia backend consumes that immutable value. Pan and zoom never rasterize, never read pixels back,
/// and never mutate a draw list.
/// </para>
/// <para>
/// Zoom is a rational number of screen pixels per world unit. A zoom step keeps the anchored world
/// position inside the same screen pixel; because the camera origin is an integer world unit, a
/// rational zoom quantizes the anchor to the nearest representable world-grid position rather than
/// pretending to be exact sub-unit arithmetic.
/// </para>
/// <para>
/// The origin is snapped to the camera pixel grid for zoom and centring operations, so a tile edge
/// lands on a whole screen pixel where the zoom allows it. Panning instead accumulates the unconsumed
/// screen distance, so a slow drag keeps advancing the image even at zoom steps whose scale is not an
/// integer number of world units per pixel. Hit-testing uses the same integer conversion as drawing,
/// so a click and a sprite agree about the tile under the pointer.
/// </para>
/// </remarks>
public sealed class MapViewport
{
    /// <summary>The authored tile cell size in pixels.</summary>
    public const int TilePixels = 32;

    /// <summary>How many world units one authored art pixel covers.</summary>
    public const int WorldUnitsPerPixel = WorldUnits.PerTile / TilePixels;

    private static readonly int[] ZoomSteps = [1, 2, 3, 4, 6, 8, 12];
    private long _panCarryX;
    private long _panCarryY;

    /// <summary>The edge of one tile in art pixels at zoom one.</summary>
    public int TileSize { get; private set; } = TilePixels;

    /// <summary>Uses the tile size of the open game, keeping the top-left corner in place.</summary>
    public void SetTileSize(int tileSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);
        if (tileSize == TileSize)
        {
            return;
        }

        TileSize = tileSize;
        Camera = CreateCamera(Camera.OriginX, Camera.OriginY, ZoomIndex, Camera.ViewportWidth, Camera.ViewportHeight);
        ResetPanCarry();
        SnapAndClamp();
    }

    /// <summary>Creates a viewport over a map's tile bounds.</summary>
    /// <param name="viewportWidth">The viewport width in screen pixels; it is clamped to at least one.</param>
    /// <param name="viewportHeight">The viewport height in screen pixels; it is clamped to at least one.</param>
    /// <param name="bounds">The map bounds used to clamp panning. An empty rectangle disables clamping.</param>
    public MapViewport(int viewportWidth, int viewportHeight, TileRect bounds)
    {
        Camera = CreateCamera(0, 0, 0, Math.Max(1, viewportWidth), Math.Max(1, viewportHeight));
        Bounds = bounds;
        Clamp();
    }

    /// <summary>The number of zoom steps, from one art pixel per screen pixel to twelve.</summary>
    public static int ZoomStepCount => ZoomSteps.Length;

    /// <summary>The camera view the canvas renders with.</summary>
    public CameraView Camera { get; private set; }

    /// <summary>The current zoom step index.</summary>
    public int ZoomIndex { get; private set; }

    /// <summary>The number of screen pixels one authored art pixel covers at the current step.</summary>
    public int Zoom => ZoomSteps[ZoomIndex];

    /// <summary>The viewport width in screen pixels.</summary>
    public int ViewportWidth => Camera.ViewportWidth;

    /// <summary>The viewport height in screen pixels.</summary>
    public int ViewportHeight => Camera.ViewportHeight;

    /// <summary>The map bounds panning is clamped to.</summary>
    public TileRect Bounds { get; private set; }

    /// <summary>The tile under a viewport pixel.</summary>
    /// <param name="screenX">The horizontal viewport pixel.</param>
    /// <param name="screenY">The vertical viewport pixel.</param>
    /// <returns>The tile whose top-left world corner contains the pixel.</returns>
    /// <remarks>
    /// The conversion floors towards negative infinity, so a pixel to the left of the origin maps to
    /// tile <c>-1</c> instead of wrapping to <c>0</c>.
    /// </remarks>
    public TilePosition ScreenToTile(int screenX, int screenY)
    {
        var worldX = ScreenToWorldX(screenX);
        var worldY = ScreenToWorldY(screenY);
        return new TilePosition(
            checked((int)FloorDiv(worldX, WorldUnits.PerTile)),
            checked((int)FloorDiv(worldY, WorldUnits.PerTile))
        );
    }

    /// <summary>The exact world position under a viewport pixel.</summary>
    /// <param name="screenX">The horizontal viewport pixel.</param>
    /// <param name="screenY">The vertical viewport pixel.</param>
    /// <returns>The world position at the top-left corner of the pixel.</returns>
    public WorldPosition ScreenToWorld(int screenX, int screenY) =>
        new(ScreenToWorldX(screenX), ScreenToWorldY(screenY));

    /// <summary>The screen pixel that contains a tile's top-left corner.</summary>
    /// <param name="tile">The tile to project.</param>
    /// <returns>The viewport pixel; it may lie outside the viewport.</returns>
    /// <exception cref="OverflowException">The tile origin is outside the 32-bit world range.</exception>
    public CanvasPixel TileToScreenPixel(TilePosition tile) =>
        WorldToPixel(
            checked((int)((long)tile.X * WorldUnits.PerTile)),
            checked((int)((long)tile.Y * WorldUnits.PerTile))
        );

    /// <summary>Maps a tile's top-left corner to fractional screen pixels.</summary>
    /// <param name="tile">The tile to project.</param>
    /// <returns>The screen position in pixels.</returns>
    public PointF TileToScreen(TilePosition tile)
    {
        var worldX = (long)tile.X * WorldUnits.PerTile;
        var worldY = (long)tile.Y * WorldUnits.PerTile;
        return Camera.WorldToScreen(checked((int)worldX), checked((int)worldY));
    }

    /// <summary>Returns whether a tile lies inside the map bounds.</summary>
    /// <param name="tile">The tile to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the authored bounds.</returns>
    public bool Contains(TilePosition tile) => Bounds.Contains(tile);

    /// <summary>Replaces the map bounds the viewport clamps to.</summary>
    /// <param name="bounds">The new bounds. An empty rectangle disables clamping.</param>
    public void SetBounds(TileRect bounds)
    {
        Bounds = bounds;
        Clamp();
    }

    /// <summary>Resizes the viewport while keeping the world origin.</summary>
    /// <param name="width">The new width in screen pixels.</param>
    /// <param name="height">The new height in screen pixels.</param>
    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Camera.ViewportWidth && height == Camera.ViewportHeight)
        {
            return;
        }

        Camera = Camera.WithViewport(width, height);
        if (IsFitted)
        {
            Fit();
        }
        else
        {
            SnapAndClamp();
        }
    }

    /// <summary>Centres the viewport on a tile.</summary>
    /// <param name="tile">The tile to centre.</param>
    public void CenterOn(TilePosition tile)
    {
        var centreX = ((long)tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
        var centreY = ((long)tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
        var viewportWidthUnits = (long)Camera.ViewportWidth * Camera.ZoomDenominator / Camera.ZoomNumerator;
        var viewportHeightUnits = (long)Camera.ViewportHeight * Camera.ZoomDenominator / Camera.ZoomNumerator;

        Camera = Camera.WithOrigin(
            new WorldPosition(
                checked((int)(centreX - (viewportWidthUnits / 2))),
                checked((int)(centreY - (viewportHeightUnits / 2)))
            )
        );
        ResetPanCarry();
        SnapAndClamp();
    }

    /// <summary>Changes the zoom step while keeping the anchored world position fixed.</summary>
    /// <param name="zoomIndex">The requested zoom step; it is clamped to the available steps.</param>
    /// <param name="anchorX">The anchor viewport pixel.</param>
    /// <param name="anchorY">The anchor viewport pixel.</param>
    /// <returns><see langword="true"/> when the zoom changed.</returns>
    public bool SetZoom(int zoomIndex, int anchorX, int anchorY)
    {
        zoomIndex = Math.Clamp(zoomIndex, 0, ZoomSteps.Length - 1);
        if (zoomIndex == ZoomIndex && !IsFitted)
        {
            return false;
        }

        // The world position under the anchor must not move. The new origin follows from solving
        // screen = (world - origin) * zoom / 32 for origin.
        var anchorWorldX = ScreenToWorldX(anchorX);
        var anchorWorldY = ScreenToWorldY(anchorY);
        long numerator = ZoomSteps[zoomIndex];
        var originX = anchorWorldX - FloorDiv((long)anchorX * WorldUnits.PerTile, numerator * TileSize);
        var originY = anchorWorldY - FloorDiv((long)anchorY * WorldUnits.PerTile, numerator * TileSize);

        ZoomIndex = zoomIndex;
        IsFitted = false;
        Camera = CreateCamera(
            checked((int)originX),
            checked((int)originY),
            ZoomIndex,
            Camera.ViewportWidth,
            Camera.ViewportHeight
        );
        ResetPanCarry();
        SnapAndClamp();
        return true;
    }

    /// <summary>Whether the whole map is shown, below the smallest zoom step.</summary>
    public bool IsFitted { get; private set; }

    /// <summary>
    /// Zooms one step about a screen point. Zooming out past the smallest step shows the whole map.
    /// </summary>
    public bool ZoomBy(int direction, int anchorX, int anchorY)
    {
        if (direction == 0)
        {
            return false;
        }

        if (IsFitted)
        {
            return direction > 0 && SetZoom(0, anchorX, anchorY);
        }

        if (direction < 0 && ZoomIndex == 0)
        {
            return !Bounds.IsEmpty
                && ((long)Bounds.Width * TileSize > ViewportWidth || (long)Bounds.Height * TileSize > ViewportHeight)
                && Fit();
        }

        return SetZoom(ZoomIndex + Math.Sign(direction), anchorX, anchorY);
    }

    /// <summary>Scales the view so that the whole map is visible.</summary>
    public bool Fit()
    {
        if (Bounds.IsEmpty)
        {
            return false;
        }

        var width = (long)Bounds.Width * WorldUnits.PerTile;
        var height = (long)Bounds.Height * WorldUnits.PerTile;
        long numerator = ViewportWidth;
        var denominator = width;
        if (ViewportHeight * width < ViewportWidth * height)
        {
            (numerator, denominator) = (ViewportHeight, height);
        }

        var divisor = Gcd(numerator, denominator);
        IsFitted = true;
        ZoomIndex = 0;
        Camera = new CameraView(
            Bounds.X * WorldUnits.PerTile,
            Bounds.Y * WorldUnits.PerTile,
            checked((int)(numerator / divisor)),
            checked((int)(denominator / divisor)),
            ViewportWidth,
            ViewportHeight
        );
        ResetPanCarry();
        return true;
    }

    /// <summary>Pans the viewport by a whole number of screen pixels.</summary>
    /// <param name="deltaX">The horizontal drag distance in screen pixels.</param>
    /// <param name="deltaY">The vertical drag distance in screen pixels.</param>
    /// <remarks>
    /// <para>
    /// A positive delta moves the content right and down, which moves the world origin left and up.
    /// The origin is an integer world unit, while one screen pixel at a rational zoom may not be an
    /// integer number of world units. The un-consumed fraction is therefore carried into the next
    /// call, so three one-pixel calls at a 3:32 zoom still advance the image by three pixels instead of
    /// three times a rounded-down distance.
    /// </para>
    /// <para>
    /// Panning clamps to the map bounds but does not snap the origin back to the coarser zoom grid;
    /// snapping would swallow the sub-step movement the carry exists to preserve.
    /// </para>
    /// </remarks>
    public void PanByScreen(int deltaX, int deltaY)
    {
        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }

        _panCarryX += (long)deltaX * Camera.ZoomDenominator;
        _panCarryY += (long)deltaY * Camera.ZoomDenominator;

        var worldDeltaX = _panCarryX / Camera.ZoomNumerator;
        var worldDeltaY = _panCarryY / Camera.ZoomNumerator;
        _panCarryX -= worldDeltaX * Camera.ZoomNumerator;
        _panCarryY -= worldDeltaY * Camera.ZoomNumerator;

        Camera = Camera.WithOrigin(
            new WorldPosition(
                checked((int)(Camera.OriginX - worldDeltaX)),
                checked((int)(Camera.OriginY - worldDeltaY))
            )
        );
        Clamp();
    }

    /// <summary>Clears the sub-pixel pan distance when the scale or centre changes.</summary>
    private void ResetPanCarry()
    {
        _panCarryX = 0;
        _panCarryY = 0;
    }

    /// <summary>Constrains the viewport to the map bounds without changing the zoom.</summary>
    public void Clamp()
    {
        if (IsFitted || Bounds.IsEmpty)
        {
            return;
        }

        var step = PixelStep();
        var viewportWidthUnits = CeilDiv((long)Camera.ViewportWidth * Camera.ZoomDenominator, Camera.ZoomNumerator);
        var viewportHeightUnits = CeilDiv((long)Camera.ViewportHeight * Camera.ZoomDenominator, Camera.ZoomNumerator);

        var minX = FloorDiv((long)Bounds.X * WorldUnits.PerTile, step) * step;
        var minY = FloorDiv((long)Bounds.Y * WorldUnits.PerTile, step) * step;
        var maxX = (FloorDiv(((long)Bounds.X + Bounds.Width) * WorldUnits.PerTile, step) * step) - viewportWidthUnits;
        var maxY = (FloorDiv(((long)Bounds.Y + Bounds.Height) * WorldUnits.PerTile, step) * step) - viewportHeightUnits;

        Camera = Camera.WithOrigin(
            new WorldPosition(
                checked((int)ClampAxis(Camera.OriginX, minX, maxX)),
                checked((int)ClampAxis(Camera.OriginY, minY, maxY))
            )
        );
    }

    /// <summary>Maps a screen pixel to the world X of its top-left corner.</summary>
    private int ScreenToWorldX(int screenX) =>
        checked(Camera.OriginX + (int)FloorDiv((long)screenX * Camera.ZoomDenominator, Camera.ZoomNumerator));

    /// <summary>Maps a screen pixel to the world Y of its top-left corner.</summary>
    private int ScreenToWorldY(int screenY) =>
        checked(Camera.OriginY + (int)FloorDiv((long)screenY * Camera.ZoomDenominator, Camera.ZoomNumerator));

    /// <summary>Maps integer world coordinates to the screen pixel that contains them.</summary>
    private CanvasPixel WorldToPixel(int worldX, int worldY) =>
        new(
            checked((int)FloorDiv((long)(worldX - Camera.OriginX) * Camera.ZoomNumerator, Camera.ZoomDenominator)),
            checked((int)FloorDiv((long)(worldY - Camera.OriginY) * Camera.ZoomNumerator, Camera.ZoomDenominator))
        );

    private static long ClampAxis(int value, long min, long max) => max < min ? min : Math.Clamp(value, min, max);

    private static long CeilDiv(long value, long divisor)
    {
        var quotient = value / divisor;
        if (value % divisor > 0)
        {
            quotient++;
        }

        return quotient;
    }

    /// <summary>Snaps the origin to the camera pixel grid and then clamps it to the map bounds.</summary>
    private void SnapAndClamp()
    {
        var step = PixelStep();
        Camera = Camera.WithOrigin(
            new WorldPosition(
                checked((int)(FloorDiv(Camera.OriginX, step) * step)),
                checked((int)(FloorDiv(Camera.OriginY, step) * step))
            )
        );
        Clamp();
    }

    /// <summary>The largest world-unit step that still maps to a whole screen pixel.</summary>
    private int PixelStep() => Camera.ZoomDenominator / (int)Gcd(Camera.ZoomNumerator, Camera.ZoomDenominator);

    // A tile size that does not divide the world units of a tile, such as 48, keeps the exact ratio.
    private CameraView CreateCamera(int originX, int originY, int zoomIndex, int viewportWidth, int viewportHeight) =>
        WorldUnits.PerTile % TileSize == 0
            ? new(originX, originY, ZoomSteps[zoomIndex], WorldUnits.PerTile / TileSize, viewportWidth, viewportHeight)
            : new(originX, originY, ZoomSteps[zoomIndex] * TileSize, WorldUnits.PerTile, viewportWidth, viewportHeight);

    private static long FloorDiv(long value, long divisor)
    {
        var quotient = value / divisor;
        if (value % divisor < 0)
        {
            quotient--;
        }

        return quotient;
    }

    private static long Gcd(long left, long right)
    {
        while (right != 0)
        {
            (left, right) = (right, left % right);
        }

        return left;
    }
}
