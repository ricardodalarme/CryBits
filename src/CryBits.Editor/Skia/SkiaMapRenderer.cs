using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Sprites;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Skia;

/// <summary>
/// Draws the shared map/scene draw lists into a Skia canvas.
/// </summary>
/// <remarks>
/// <para>
/// The renderer consumes the same <see cref="DrawList"/> the MonoGame backend consumes, so the editors
/// and the game agree on layer order, culling, and sprite geometry. It applies the camera transform to
/// every primitive itself, which makes the scissor a genuine screen-space clip and keeps the canvas in
/// viewport coordinates for the whole frame.
/// </para>
/// <para>
/// The map chunk lists arrive from <see cref="CryBits.Rendering.Map.MapSceneBuilder"/>, so the editor's
/// zoom and pan redraw cached tile commands instead of rebuilding geometry. Nothing here rasterizes on
/// the CPU or copies a surface back to managed memory.
/// </para>
/// <para>
/// <c>bounds</c> is the local viewport rectangle: it must start at <c>(0, 0)</c> and its size must
/// equal the camera viewport. The Avalonia draw operation passes local bounds because the Skia lease
/// canvas is already transformed into the operation's coordinate space; a caller that owns a larger
/// canvas translates it before calling rather than passing a non-zero origin here.
/// </para>
/// <para>
/// <see cref="Draw(SceneFrame, ISkiaCanvas, RectI)"/> activates the frame's content revision when the
/// image cache is on a different one, so a frame from a newer catalog cannot resolve its asset
/// identities against the previous revision's images.
/// </para>
/// </remarks>
public sealed class SkiaMapRenderer
{
    private readonly ISkiaImageCache _images;
    private readonly FontAtlasCatalog _fonts;

    /// <summary>Creates a renderer over the images and fonts of the active revision.</summary>
    /// <param name="images">The uploaded images of the active content revision.</param>
    /// <param name="fonts">The baked font atlases of the active content revision.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="images"/> or <paramref name="fonts"/> is <see langword="null"/>.
    /// </exception>
    public SkiaMapRenderer(ISkiaImageCache images, FontAtlasCatalog fonts)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(fonts);

        _images = images;
        _fonts = fonts;
    }

    /// <summary>Activates a content revision, dropping every image from the previous one.</summary>
    /// <param name="revision">The revision the following frames draw.</param>
    public void Activate(ContentRevision revision) => _images.Activate(revision);

    /// <summary>Draws one composed frame into a viewport rectangle.</summary>
    /// <param name="frame">The frame to draw.</param>
    /// <param name="canvas">The destination canvas.</param>
    /// <param name="bounds">The viewport rectangle in canvas pixels.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="frame"/> or <paramref name="canvas"/> is <see langword="null"/>.
    /// </exception>
    public void Draw(SceneFrame frame, ISkiaCanvas canvas, RectI bounds)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(canvas);
        ValidateBounds(frame.Camera, bounds);

        if (_images.Revision != frame.Revision)
        {
            _images.Activate(frame.Revision);
        }

        Draw(frame.DrawList, frame.Camera, canvas, bounds);
    }

    /// <summary>Draws a draw list into a viewport rectangle.</summary>
    /// <param name="drawList">The commands to draw.</param>
    /// <param name="camera">The world-to-screen transform.</param>
    /// <param name="canvas">The destination canvas.</param>
    /// <param name="bounds">The local viewport rectangle, starting at <c>(0, 0)</c>, in canvas pixels.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="drawList"/> or <paramref name="canvas"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="bounds"/> does not start at the origin or does not match the camera viewport.
    /// </exception>
    public void Draw(DrawList drawList, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        ArgumentNullException.ThrowIfNull(drawList);
        ArgumentNullException.ThrowIfNull(canvas);
        ValidateBounds(camera, bounds);

        canvas.Save();
        var scissorApplied = false;

        try
        {
            canvas.ClipRect(bounds);

            foreach (var command in drawList.Items)
            {
                switch (command)
                {
                    case SetCamera setCamera:
                        ValidateViewport(setCamera.Camera, bounds);
                        camera = setCamera.Camera;
                        break;
                    case SetScissor setScissor:
                        if (scissorApplied)
                        {
                            canvas.Restore();
                            scissorApplied = false;
                        }

                        if (setScissor.Rect is { } rect)
                        {
                            canvas.Save();
                            canvas.ClipRect(rect.Intersect(bounds));
                            scissorApplied = true;
                        }

                        break;
                    case DrawSprite sprite:
                        DrawSpriteCommand(sprite, camera, canvas, bounds);
                        break;
                    case DrawQuad quad:
                        DrawQuadCommand(quad, camera, canvas, bounds);
                        break;
                    case DrawText text:
                        DrawTextCommand(text, camera, canvas, bounds);
                        break;
                    case DrawNineSlice slice:
                        DrawNineSliceCommand(slice, camera, canvas, bounds);
                        break;
                    default:
                        throw new NotSupportedException(
                            FormattableString.Invariant($"Unsupported draw command '{command.GetType().Name}'.")
                        );
                }
            }
        }
        finally
        {
            if (scissorApplied)
            {
                canvas.Restore();
            }

            canvas.Restore();
        }
    }

    /// <summary>Validates the local viewport rectangle against the camera.</summary>
    /// <param name="camera">The camera the frame was built for.</param>
    /// <param name="bounds">The local viewport rectangle.</param>
    /// <exception cref="ArgumentException">The bounds are not local or do not match the viewport.</exception>
    private static void ValidateBounds(CameraView camera, RectI bounds)
    {
        if (bounds.X != 0 || bounds.Y != 0)
        {
            throw new ArgumentException(
                "Skia bounds must be the local viewport starting at (0, 0); translate the canvas instead of passing a non-zero origin.",
                nameof(bounds)
            );
        }

        ValidateViewport(camera, bounds);
    }

    /// <summary>Validates that a camera projects into the fixed canvas viewport.</summary>
    /// <param name="camera">The camera in force.</param>
    /// <param name="bounds">The local viewport rectangle.</param>
    /// <exception cref="ArgumentException">The camera viewport does not match the bounds.</exception>
    private static void ValidateViewport(CameraView camera, RectI bounds)
    {
        if (bounds.Width != camera.ViewportWidth || bounds.Height != camera.ViewportHeight)
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The Skia viewport is {bounds.Width}x{bounds.Height}, but the camera viewport is {camera.ViewportWidth}x{camera.ViewportHeight}; they must match."
                ),
                nameof(bounds)
            );
        }
    }

    private void DrawSpriteCommand(DrawSprite sprite, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (sprite.Destination.IsEmpty)
        {
            return;
        }

        var image = _images.Get(sprite.Asset);
        if (image is null)
        {
            return;
        }

        var destination = camera.WorldToScreen(sprite.Destination);
        if (!Reach(destination, sprite.Rotation).Intersects(bounds.ToRectF()))
        {
            return;
        }

        canvas.DrawImage(image, destination, sprite.Source, sprite.Tint, sprite.Flip, sprite.Additive, sprite.Rotation);
    }

    // A turned sprite can cover more than its destination says: at most a square as wide as its diagonal.
    private static RectF Reach(RectF destination, int rotation)
    {
        if (rotation == 0)
        {
            return destination;
        }

        var side = MathF.Sqrt((destination.Width * destination.Width) + (destination.Height * destination.Height));
        return new RectF(
            destination.X + ((destination.Width - side) / 2),
            destination.Y + ((destination.Height - side) / 2),
            side,
            side
        );
    }

    private static void DrawQuadCommand(DrawQuad quad, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (quad.Destination.IsEmpty)
        {
            return;
        }

        var destination = camera.WorldToScreen(quad.Destination);
        if (!destination.Intersects(bounds.ToRectF()))
        {
            return;
        }

        canvas.DrawRect(destination, quad.Color, quad.Additive);
    }

    private void DrawTextCommand(DrawText text, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (!_fonts.TryGet(text.Font, out var atlas))
        {
            return;
        }

        foreach (
            var glyph in TextLayout.Layout(
                atlas,
                text.Text,
                text.Position,
                text.Color,
                text.Layer,
                text.YSort,
                text.Align
            )
        )
        {
            DrawSpriteCommand(glyph, camera, canvas, bounds);
        }
    }

    private void DrawNineSliceCommand(DrawNineSlice slice, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        var image = _images.Get(slice.Asset);
        if (image is null)
        {
            return;
        }

        foreach (
            var part in NineSlice.Expand(
                slice.Asset,
                slice.Destination,
                slice.Border,
                slice.Tint,
                slice.Layer,
                slice.YSort,
                image.Width,
                image.Height
            )
        )
        {
            DrawSpriteCommand(part, camera, canvas, bounds);
        }
    }
}
