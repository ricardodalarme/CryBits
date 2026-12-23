using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Import;

/// <summary>
/// The context that turns one Tiled JSON map into content the game can use.
/// </summary>
/// <remarks>
/// Tiled references tileset images by path, while game content references assets by identity. The
/// caller supplies <see cref="ResolveImage"/> so an importer in the editor can map the image path to
/// the asset it has just imported, and a test can map it to a fixture asset.
/// </remarks>
public sealed class TiledImportContext
{
    /// <summary>The identity of the imported map.</summary>
    public required MapId MapId { get; init; }

    /// <summary>The localization key of the imported map name.</summary>
    public required LocalizationKey Name { get; init; }

    /// <summary>The zone of the imported map, or the map identity when absent.</summary>
    public ZoneId? Zone { get; init; }

    /// <summary>The environment of the imported map.</summary>
    public MapEnvironment Environment { get; init; } = MapEnvironment.Default;

    /// <summary>The content revision of the imported map.</summary>
    public int Revision { get; init; } = 1;

    /// <summary>Resolves a Tiled tileset image path to a game asset identity.</summary>
    public required Func<string, AssetId?> ResolveImage { get; init; }

    /// <summary>
    /// Loads an external <c>.tsx</c> or JSON tileset source by path, or returns <see langword="null"/>
    /// when the importer cannot read it. External tilesets are skipped with a report entry when absent.
    /// </summary>
    /// <remarks>
    /// The importer passes a map-relative path that has been checked to stay inside the map directory.
    /// Implementations must still resolve it inside that directory and must not read arbitrary files.
    /// </remarks>
    public Func<string, string?>? LoadTileset { get; init; }

    /// <summary>
    /// Creates a loader that reads an external tileset only from the directory of a map file.
    /// </summary>
    /// <param name="mapPath">The path of the map file that references the tileset.</param>
    /// <returns>A loader that returns the tileset text, or <see langword="null"/> when the path escapes the map directory or cannot be read.</returns>
    /// <exception cref="ArgumentException"><paramref name="mapPath"/> is empty or whitespace.</exception>
    public static Func<string, string?> CreateMapDirectoryLoader(string mapPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapPath);
        var directory = Path.GetDirectoryName(Path.GetFullPath(mapPath)) ?? Directory.GetCurrentDirectory();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        return source =>
        {
            if (!TiledMapImporter.IsSafeSourcePath(source))
            {
                return null;
            }

            try
            {
                var full = Path.GetFullPath(Path.Combine(root, source));
                var comparison = OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, comparison) || !File.Exists(full))
                {
                    return null;
                }

                return File.ReadAllText(full);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
        };
    }

    /// <summary>Creates a copy of this context with a different external tileset loader.</summary>
    /// <param name="loadTileset">The loader to use.</param>
    /// <returns>The copied context.</returns>
    internal TiledImportContext WithLoader(Func<string, string?> loadTileset) =>
        new()
        {
            MapId = MapId,
            Name = Name,
            Zone = Zone,
            Environment = Environment,
            Revision = Revision,
            ResolveImage = ResolveImage,
            LoadTileset = loadTileset,
        };
}
