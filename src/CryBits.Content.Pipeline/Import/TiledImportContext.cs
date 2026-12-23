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
    /// Loads an external <c>.tsx</c> tileset source by path, or returns <see langword="null"/> when the
    /// importer cannot read it. External tilesets are skipped with a report entry when absent.
    /// </summary>
    public Func<string, string?>? LoadTileset { get; init; }
}
