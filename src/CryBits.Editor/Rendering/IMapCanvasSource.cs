using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using CryBits.Core.Ids;
using CryBits.Editor.Skia;
using CryBits.Rendering.Assets;
using SkiaSharp;

namespace CryBits.Editor.Rendering;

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

    /// <summary>Takes the tile under a screen point as the brush: a right click that did not drag.</summary>
    void PickTile(int screenX, int screenY) { }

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

/// <summary>Reads the images of the open game folder for the map canvas and the tile picker.</summary>
public sealed class EditorAssetImageSource : IAssetImageSource
{
    private Dictionary<AssetId, string> _files = [];
    private Dictionary<AssetId, string> _names = [];

    /// <summary>A source with no images, for a workspace that is not a folder.</summary>
    public static EditorAssetImageSource Empty { get; } = new();

    /// <summary>The image file of an asset, or <see langword="null"/>.</summary>
    public string? FileOf(AssetId id) => _files.GetValueOrDefault(id);

    /// <summary>The file name of any asset, sounds and music included, or <see langword="null"/>.</summary>
    public string? NameOf(AssetId id) => _names.GetValueOrDefault(id);

    /// <summary>Reads <c>assets.json</c> of a game folder. <see langword="null"/> forgets the last one.</summary>
    public void Open(string? folder)
    {
        var files = new Dictionary<AssetId, string>();
        var names = new Dictionary<AssetId, string>();
        var manifest = folder is null ? null : Path.Combine(folder, "assets.json");
        if (manifest is not null && File.Exists(manifest))
        {
            using var document = JsonDocument.Parse(
                File.ReadAllText(manifest),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }
            );
            foreach (var asset in document.RootElement.GetProperty("assets").EnumerateArray())
            {
                var file = asset.GetProperty("path").GetString()!;
                names[new AssetId(asset.GetProperty("id").GetGuid())] = Path.GetFileName(file);
                if (Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
                {
                    files[new AssetId(asset.GetProperty("id").GetGuid())] = Path.Combine(folder!, "assets", file);
                }
            }
        }

        _files = files;
        _names = names;
    }

    /// <inheritdoc />
    public bool TryGet(AssetId id, [NotNullWhen(true)] out AssetImage? image)
    {
        image = null;
        if (FileOf(id) is not { } file || !File.Exists(file))
        {
            return false;
        }

        using var decoded = SKBitmap.Decode(file);
        if (decoded is null)
        {
            return false;
        }

        var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var source = SKImage.FromBitmap(decoded);
        using var converted = new SKBitmap(info);
        if (!source.ReadPixels(info, converted.GetPixels(), info.RowBytes, 0, 0))
        {
            return false;
        }

        image = new AssetImage(info.Width, info.Height, AssetImageFormat.Rgba8888, converted.GetPixelSpan());
        return true;
    }
}
