using CryBits.Rendering.Assets;
using CryBits.Rendering.Map;
using CryBits.Rendering.Skia;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Editors.Rendering;

/// <summary>
/// The editor-side input a <see cref="MapCanvasControl"/> needs.
/// </summary>
/// <remarks>
/// The control owns pointer and wheel handling; the source owns what a gesture means. Keeping the two
/// apart lets the module decide whether a click paints, selects, or places a spawn without teaching
/// the canvas about content editing.
/// </remarks>
public interface IMapCanvasSource
{
    /// <summary>The renderer that owns the uploaded images of the active revision.</summary>
    SkiaMapRenderer Renderer { get; }

    /// <summary>Raised when the frame, camera, or map content changed and the canvas must repaint.</summary>
    event EventHandler? FrameInvalidated;

    /// <summary>Builds the frame for a viewport size.</summary>
    /// <param name="width">The viewport width in screen pixels.</param>
    /// <param name="height">The viewport height in screen pixels.</param>
    /// <returns>The frame, or <see langword="null"/> when no map is open.</returns>
    MapCanvasFrame? BuildFrame(int width, int height);

    /// <summary>Selects the tile under a viewport pixel.</summary>
    /// <param name="screenX">The horizontal viewport pixel.</param>
    /// <param name="screenY">The vertical viewport pixel.</param>
    void SelectTile(int screenX, int screenY);

    /// <summary>Applies the active tool under a viewport pixel.</summary>
    /// <param name="screenX">The horizontal viewport pixel.</param>
    /// <param name="screenY">The vertical viewport pixel.</param>
    /// <param name="beginStroke">Whether this press starts a new stroke.</param>
    /// <returns><see langword="true"/> when the tool produced a staged edit.</returns>
    bool ApplyToolAt(int screenX, int screenY, bool beginStroke);

    /// <summary>Pan the viewport by a whole number of screen pixels.</summary>
    /// <param name="deltaX">The horizontal drag distance.</param>
    /// <param name="deltaY">The vertical drag distance.</param>
    void PanByScreen(int deltaX, int deltaY);

    /// <summary>Zoom one step around a viewport pixel.</summary>
    /// <param name="screenX">The anchor horizontal pixel.</param>
    /// <param name="screenY">The anchor vertical pixel.</param>
    /// <param name="direction">A positive value zooms in; a negative value zooms out.</param>
    void ZoomAt(int screenX, int screenY, int direction);
}

/// <summary>
/// The asset image source an editor canvas uses before asset payloads are imported.
/// </summary>
/// <remarks>
/// Asset import and upload belong to W9-C, so the editor currently has no decoded pixels to upload.
/// The source therefore reports every asset as absent and the renderer skips its sprites; the draw
/// lists, culling, camera, and tooling are fully exercised without pretending an asset exists. A host
/// that later owns decoded payloads supplies its own <see cref="IAssetImageSource"/>.
/// </remarks>
public sealed class EditorAssetImageSource : IAssetImageSource
{
    /// <summary>The shared source that reports every asset as unavailable.</summary>
    public static EditorAssetImageSource Empty { get; } = new();

    /// <inheritdoc />
    public bool TryGet(CryBits.Core.Ids.AssetId id, [NotNullWhen(true)] out AssetImage? image)
    {
        _ = id;
        image = null;
        return false;
    }
}
