using CryBits.Content.Maps;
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

    private CameraView _camera;
    private TileRect _bounds;
    private int _zoomIndex;
    private bool _fitted;
    private long _panCarryX;
    private long _panCarryY;

    private int _tileSize = TilePixels;

    /// <summary>The edge of one tile in art pixels at zoom one.</summary>
    public int TileSize => _tileSize;

    /// <summary>Uses the tile size of the open game, keeping the top-left corner in place.</summary>
    public void SetTileSize(int tileSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileSize);
        if (tileSize == _tileSize)
        {
            return;
        }

        _tileSize = tileSize;
        _camera = CreateCamera(_camera.OriginX, _camera.OriginY, _zoomIndex, _camera.ViewportWidth, _camera.ViewportHeight);
        ResetPanCarry();
        SnapAndClamp();
    }

    /// <summary>Creates a viewport over a map's tile bounds.</summary>
    /// <param name="viewportWidth">The viewport width in screen pixels; it is clamped to at least one.</param>
    /// <param name="viewportHeight">The viewport height in screen pixels; it is clamped to at least one.</param>
    /// <param name="bounds">The map bounds used to clamp panning. An empty rectangle disables clamping.</param>
    public MapViewport(int viewportWidth, int viewportHeight, TileRect bounds)
    {
        _camera = CreateCamera(0, 0, 0, Math.Max(1, viewportWidth), Math.Max(1, viewportHeight));
        _bounds = bounds;
        Clamp();
    }

    /// <summary>The number of zoom steps, from one art pixel per screen pixel to twelve.</summary>
    public static int ZoomStepCount => ZoomSteps.Length;

    /// <summary>The camera view the canvas renders with.</summary>
    public CameraView Camera => _camera;

    /// <summary>The current zoom step index.</summary>
    public int ZoomIndex => _zoomIndex;

    /// <summary>The number of screen pixels one authored art pixel covers at the current step.</summary>
    public int Zoom => ZoomSteps[_zoomIndex];

    /// <summary>The viewport width in screen pixels.</summary>
    public int ViewportWidth => _camera.ViewportWidth;

    /// <summary>The viewport height in screen pixels.</summary>
    public int ViewportHeight => _camera.ViewportHeight;

    /// <summary>The map bounds panning is clamped to.</summary>
    public TileRect Bounds => _bounds;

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
        int worldX = ScreenToWorldX(screenX);
        int worldY = ScreenToWorldY(screenY);
        return new TilePosition(
            checked((int)FloorDiv(worldX, WorldUnits.PerTile)),
            checked((int)FloorDiv(worldY, WorldUnits.PerTile)));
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
            checked((int)((long)tile.Y * WorldUnits.PerTile)));

    /// <summary>Maps a tile's top-left corner to fractional screen pixels.</summary>
    /// <param name="tile">The tile to project.</param>
    /// <returns>The screen position in pixels.</returns>
    public PointF TileToScreen(TilePosition tile)
    {
        long worldX = (long)tile.X * WorldUnits.PerTile;
        long worldY = (long)tile.Y * WorldUnits.PerTile;
        return _camera.WorldToScreen(checked((int)worldX), checked((int)worldY));
    }

    /// <summary>Returns whether a tile lies inside the map bounds.</summary>
    /// <param name="tile">The tile to test.</param>
    /// <returns><see langword="true"/> when the tile is inside the authored bounds.</returns>
    public bool Contains(TilePosition tile) => _bounds.Contains(tile);

    /// <summary>Replaces the map bounds the viewport clamps to.</summary>
    /// <param name="bounds">The new bounds. An empty rectangle disables clamping.</param>
    public void SetBounds(TileRect bounds)
    {
        _bounds = bounds;
        Clamp();
    }

    /// <summary>Resizes the viewport while keeping the world origin.</summary>
    /// <param name="width">The new width in screen pixels.</param>
    /// <param name="height">The new height in screen pixels.</param>
    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == _camera.ViewportWidth && height == _camera.ViewportHeight)
        {
            return;
        }

        _camera = _camera.WithViewport(width, height);
        if (_fitted)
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
        long centreX = ((long)tile.X * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
        long centreY = ((long)tile.Y * WorldUnits.PerTile) + (WorldUnits.PerTile / 2);
        long viewportWidthUnits = (long)_camera.ViewportWidth * _camera.ZoomDenominator / _camera.ZoomNumerator;
        long viewportHeightUnits = (long)_camera.ViewportHeight * _camera.ZoomDenominator / _camera.ZoomNumerator;

        _camera = _camera.WithOrigin(new WorldPosition(
            checked((int)(centreX - (viewportWidthUnits / 2))),
            checked((int)(centreY - (viewportHeightUnits / 2)))));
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
        if (zoomIndex == _zoomIndex && !_fitted)
        {
            return false;
        }

        // The world position under the anchor must not move. The new origin follows from solving
        // screen = (world - origin) * zoom / 32 for origin.
        int anchorWorldX = ScreenToWorldX(anchorX);
        int anchorWorldY = ScreenToWorldY(anchorY);
        long numerator = ZoomSteps[zoomIndex];
        long originX = (long)anchorWorldX - FloorDiv((long)anchorX * WorldUnits.PerTile, numerator * _tileSize);
        long originY = (long)anchorWorldY - FloorDiv((long)anchorY * WorldUnits.PerTile, numerator * _tileSize);

        _zoomIndex = zoomIndex;
        _fitted = false;
        _camera = CreateCamera(
            checked((int)originX),
            checked((int)originY),
            _zoomIndex,
            _camera.ViewportWidth,
            _camera.ViewportHeight);
        ResetPanCarry();
        SnapAndClamp();
        return true;
    }

    /// <summary>Whether the whole map is shown, below the smallest zoom step.</summary>
    public bool IsFitted => _fitted;

    /// <summary>
    /// Zooms one step about a screen point. Zooming out past the smallest step shows the whole map.
    /// </summary>
    public bool ZoomBy(int direction, int anchorX, int anchorY)
    {
        if (direction == 0)
        {
            return false;
        }

        if (_fitted)
        {
            return direction > 0 && SetZoom(0, anchorX, anchorY);
        }

        if (direction < 0 && _zoomIndex == 0)
        {
            return !_bounds.IsEmpty &&
                   ((long)_bounds.Width * _tileSize > ViewportWidth || (long)_bounds.Height * _tileSize > ViewportHeight) &&
                   Fit();
        }

        return SetZoom(_zoomIndex + Math.Sign(direction), anchorX, anchorY);
    }

    /// <summary>Scales the view so that the whole map is visible.</summary>
    public bool Fit()
    {
        if (_bounds.IsEmpty)
        {
            return false;
        }

        long width = (long)_bounds.Width * WorldUnits.PerTile;
        long height = (long)_bounds.Height * WorldUnits.PerTile;
        long numerator = ViewportWidth;
        long denominator = width;
        if ((long)ViewportHeight * width < (long)ViewportWidth * height)
        {
            (numerator, denominator) = (ViewportHeight, height);
        }

        var divisor = Gcd(numerator, denominator);
        _fitted = true;
        _zoomIndex = 0;
        _camera = new CameraView(
            _bounds.X * WorldUnits.PerTile,
            _bounds.Y * WorldUnits.PerTile,
            checked((int)(numerator / divisor)),
            checked((int)(denominator / divisor)),
            ViewportWidth,
            ViewportHeight);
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

        _panCarryX += (long)deltaX * _camera.ZoomDenominator;
        _panCarryY += (long)deltaY * _camera.ZoomDenominator;

        long worldDeltaX = _panCarryX / _camera.ZoomNumerator;
        long worldDeltaY = _panCarryY / _camera.ZoomNumerator;
        _panCarryX -= worldDeltaX * _camera.ZoomNumerator;
        _panCarryY -= worldDeltaY * _camera.ZoomNumerator;

        _camera = _camera.WithOrigin(new WorldPosition(
            checked((int)(_camera.OriginX - worldDeltaX)),
            checked((int)(_camera.OriginY - worldDeltaY))));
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
        if (_fitted || _bounds.IsEmpty)
        {
            return;
        }

        int step = PixelStep();
        long viewportWidthUnits = CeilDiv(
            (long)_camera.ViewportWidth * _camera.ZoomDenominator,
            _camera.ZoomNumerator);
        long viewportHeightUnits = CeilDiv(
            (long)_camera.ViewportHeight * _camera.ZoomDenominator,
            _camera.ZoomNumerator);

        long minX = FloorDiv((long)_bounds.X * WorldUnits.PerTile, step) * step;
        long minY = FloorDiv((long)_bounds.Y * WorldUnits.PerTile, step) * step;
        long maxX = (FloorDiv(((long)_bounds.X + _bounds.Width) * WorldUnits.PerTile, step) * step) - viewportWidthUnits;
        long maxY = (FloorDiv(((long)_bounds.Y + _bounds.Height) * WorldUnits.PerTile, step) * step) - viewportHeightUnits;

        _camera = _camera.WithOrigin(new WorldPosition(
            checked((int)ClampAxis(_camera.OriginX, minX, maxX)),
            checked((int)ClampAxis(_camera.OriginY, minY, maxY))));
    }

    /// <summary>Maps a screen pixel to the world X of its top-left corner.</summary>
    private int ScreenToWorldX(int screenX) =>
        checked(_camera.OriginX + (int)FloorDiv(
            (long)screenX * _camera.ZoomDenominator,
            _camera.ZoomNumerator));

    /// <summary>Maps a screen pixel to the world Y of its top-left corner.</summary>
    private int ScreenToWorldY(int screenY) =>
        checked(_camera.OriginY + (int)FloorDiv(
            (long)screenY * _camera.ZoomDenominator,
            _camera.ZoomNumerator));

    /// <summary>Maps integer world coordinates to the screen pixel that contains them.</summary>
    private CanvasPixel WorldToPixel(int worldX, int worldY) =>
        new(
            checked((int)FloorDiv((long)(worldX - _camera.OriginX) * _camera.ZoomNumerator, _camera.ZoomDenominator)),
            checked((int)FloorDiv((long)(worldY - _camera.OriginY) * _camera.ZoomNumerator, _camera.ZoomDenominator)));

    private static long ClampAxis(int value, long min, long max) =>
        max < min ? min : Math.Clamp(value, min, max);

    private static long CeilDiv(long value, long divisor)
    {
        long quotient = value / divisor;
        if (value % divisor > 0)
        {
            quotient++;
        }

        return quotient;
    }

    /// <summary>Snaps the origin to the camera pixel grid and then clamps it to the map bounds.</summary>
    private void SnapAndClamp()
    {
        int step = PixelStep();
        _camera = _camera.WithOrigin(new WorldPosition(
            checked((int)(FloorDiv(_camera.OriginX, step) * step)),
            checked((int)(FloorDiv(_camera.OriginY, step) * step))));
        Clamp();
    }

    /// <summary>The largest world-unit step that still maps to a whole screen pixel.</summary>
    private int PixelStep() =>
        _camera.ZoomDenominator / (int)Gcd(_camera.ZoomNumerator, _camera.ZoomDenominator);

    // A tile size that does not divide the world units of a tile, such as 48, keeps the exact ratio.
    private CameraView CreateCamera(
        int originX,
        int originY,
        int zoomIndex,
        int viewportWidth,
        int viewportHeight) =>
        WorldUnits.PerTile % _tileSize == 0
            ? new(originX, originY, ZoomSteps[zoomIndex], WorldUnits.PerTile / _tileSize, viewportWidth, viewportHeight)
            : new(originX, originY, ZoomSteps[zoomIndex] * _tileSize, WorldUnits.PerTile, viewportWidth, viewportHeight);

    private static long FloorDiv(long value, long divisor)
    {
        long quotient = value / divisor;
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
