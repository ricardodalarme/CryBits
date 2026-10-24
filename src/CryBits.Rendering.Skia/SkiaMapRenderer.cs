using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Sprites;
using CryBits.Rendering.Text;

namespace CryBits.Rendering.Skia;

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

        Draw(frame.DrawList, frame.Camera, canvas, bounds);
    }

    /// <summary>Draws a draw list into a viewport rectangle.</summary>
    /// <param name="drawList">The commands to draw.</param>
    /// <param name="camera">The world-to-screen transform.</param>
    /// <param name="canvas">The destination canvas.</param>
    /// <param name="bounds">The viewport rectangle in canvas pixels.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="drawList"/> or <paramref name="canvas"/> is <see langword="null"/>.
    /// </exception>
    public void Draw(DrawList drawList, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        ArgumentNullException.ThrowIfNull(drawList);
        ArgumentNullException.ThrowIfNull(canvas);

        canvas.Save();
        var scissorApplied = false;

        try
        {
            canvas.ClipRect(bounds);

            foreach (DrawCommand command in drawList.Items)
            {
                switch (command)
                {
                    case SetCamera setCamera:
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
                            FormattableString.Invariant($"Unsupported draw command '{command.GetType().Name}'."));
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

    private void DrawSpriteCommand(DrawSprite sprite, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (sprite.Destination.IsEmpty)
        {
            return;
        }

        ISkiaImageHandle? image = _images.Get(sprite.Asset);
        if (image is null)
        {
            return;
        }

        RectF destination = camera.WorldToScreen(sprite.Destination);
        if (!destination.Intersects(bounds.ToRectF()))
        {
            return;
        }

        canvas.DrawImage(image, destination, sprite.Source, sprite.Tint, sprite.Flip);
    }

    private void DrawQuadCommand(DrawQuad quad, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (quad.Destination.IsEmpty)
        {
            return;
        }

        RectF destination = camera.WorldToScreen(quad.Destination);
        if (!destination.Intersects(bounds.ToRectF()))
        {
            return;
        }

        canvas.DrawRect(destination, quad.Color);
    }

    private void DrawTextCommand(DrawText text, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        if (!_fonts.TryGet(text.Font, out FontAtlas? atlas))
        {
            return;
        }

        foreach (DrawSprite glyph in TextLayout.Layout(
            atlas,
            text.Text,
            text.Position,
            text.Color,
            text.Layer,
            text.YSort,
            text.Align))
        {
            DrawSpriteCommand(glyph, camera, canvas, bounds);
        }
    }

    private void DrawNineSliceCommand(DrawNineSlice slice, CameraView camera, ISkiaCanvas canvas, RectI bounds)
    {
        ISkiaImageHandle? image = _images.Get(slice.Asset);
        if (image is null)
        {
            return;
        }

        foreach (DrawSprite part in NineSlice.Expand(
            slice.Asset,
            slice.Destination,
            slice.Border,
            slice.Tint,
            slice.Layer,
            slice.YSort,
            image.Width,
            image.Height))
        {
            DrawSpriteCommand(part, camera, canvas, bounds);
        }
    }
}
