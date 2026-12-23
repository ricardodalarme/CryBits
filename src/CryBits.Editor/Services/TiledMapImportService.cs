using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Import;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;
using System.Collections.Immutable;

namespace CryBits.Editor.Services;

/// <summary>The edits and report prepared from one Tiled map import.</summary>
/// <param name="Edits">The workspace edits that add the imported map and its chunks.</param>
/// <param name="Report">The readable import report.</param>
public sealed record TiledMapImportOutcome(
    ImmutableArray<WorkspaceEdit> Edits,
    TiledImportReport Report);

/// <summary>
/// Prepares a Tiled JSON map import against the editor's current content snapshot.
/// </summary>
/// <remarks>
/// The importer matches each Tiled tileset image to an asset already imported into the game by file
/// name, so a game maker imports the PNG first and then the Tiled map that uses it. The returned
/// edits add the map definition and every non-empty chunk as one undoable workspace sequence; the
/// caller applies them through the workspace session and shows the report.
/// </remarks>
public static class TiledMapImportService
{
    /// <summary>Imports Tiled JSON text and prepares the workspace edits.</summary>
    /// <param name="snapshot">The draft snapshot the assets are resolved against.</param>
    /// <param name="images">The folder image source used to match asset file names.</param>
    /// <param name="json">The Tiled map JSON text.</param>
    /// <param name="mapId">The identity of the map to create.</param>
    /// <param name="name">The localization key of the map name.</param>
    /// <param name="zone">The zone of the map, or <see langword="null"/> for the map identity.</param>
    /// <param name="loadTileset">An optional external <c>.tsx</c> loader.</param>
    /// <returns>The edits and the readable import report.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">The document is not a usable Tiled map.</exception>
    public static TiledMapImportOutcome Prepare(
        ContentSnapshot snapshot,
        EditorAssetImageSource images,
        string json,
        MapId mapId,
        LocalizationKey name,
        ZoneId? zone = null,
        Func<string, string?>? loadTileset = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(json);

        var context = new TiledImportContext
        {
            MapId = mapId,
            Name = name,
            Zone = zone,
            ResolveImage = path => ResolveImage(snapshot, images, path),
            LoadTileset = loadTileset,
        };
        var result = TiledMapImporter.Import(json, context);
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        edits.Add(new SetMapEdit(mapId, result.Map.Definition with { Chunks = ChunkIndex.Empty }));
        foreach (var chunk in result.Map.Chunks.Values
                     .OrderBy(static chunk => chunk.Coord.X)
                     .ThenBy(static chunk => chunk.Coord.Y))
        {
            edits.Add(new AddChunkEdit(mapId, chunk));
        }

        return new TiledMapImportOutcome(edits.ToImmutable(), result.Report);
    }

    private static AssetId? ResolveImage(
        ContentSnapshot snapshot,
        EditorAssetImageSource images,
        string imagePath)
    {
        var fileName = Path.GetFileName(imagePath);
        if (fileName.Length == 0)
        {
            return null;
        }

        foreach (var asset in snapshot.Assets.Items)
        {
            if (asset.Kind != AssetKind.Texture)
            {
                continue;
            }

            var file = images.FileOf(asset.Id);
            if (file is not null &&
                string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return asset.Id;
            }
        }

        return null;
    }
}
