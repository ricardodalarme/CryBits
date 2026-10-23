using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Builds the stable <see cref="CryBits.Core.Diagnostics.Diagnostic.Source"/> strings used by
/// content diagnostics.
/// </summary>
/// <remarks>
/// Sources are plain invariant text so they sort deterministically and read well in editor output.
/// A source names the narrowest thing a fix touches: a definition, an asset, a map, a chunk, a
/// spawn, a warp, or a rule group.
/// </remarks>
internal static class ValidationSources
{
    /// <summary>Formats the source of a definition.</summary>
    /// <param name="kind">The definition kind, such as <c>item</c> or <c>npc</c>.</param>
    /// <param name="id">The definition identity.</param>
    internal static string Definition(string kind, Guid id) =>
        FormattableString.Invariant($"{kind}/{id:D}");

    /// <summary>Formats the source of a map.</summary>
    /// <param name="id">The map identity.</param>
    internal static string Map(MapId id) => FormattableString.Invariant($"map/{id.Value:D}");

    /// <summary>Formats the source of an asset.</summary>
    /// <param name="id">The asset identity.</param>
    internal static string Asset(AssetId id) => FormattableString.Invariant($"asset/{id.Value:D}");

    /// <summary>Formats the source of a chunk.</summary>
    /// <param name="map">The owning map.</param>
    /// <param name="coord">The chunk coordinate.</param>
    internal static string Chunk(MapId map, ChunkCoord coord) =>
        FormattableString.Invariant($"map/{map.Value:D}/chunk/{coord.X},{coord.Y}");

    /// <summary>Formats the source of a named spawn point.</summary>
    /// <param name="map">The owning map.</param>
    /// <param name="spawnId">The map-local spawn identifier.</param>
    internal static string Spawn(MapId map, int spawnId) =>
        FormattableString.Invariant($"map/{map.Value:D}/spawn/{spawnId}");

    /// <summary>Formats the source of an NPC placement.</summary>
    /// <param name="map">The owning map.</param>
    /// <param name="position">The placement tile.</param>
    internal static string NpcPlacement(MapId map, TilePosition position) =>
        FormattableString.Invariant($"map/{map.Value:D}/npc/{position.X},{position.Y}");

    /// <summary>Formats the source of a warp edge.</summary>
    /// <param name="map">The owning map.</param>
    /// <param name="from">The tile that triggers the warp.</param>
    internal static string Warp(MapId map, TilePosition from) =>
        FormattableString.Invariant($"map/{map.Value:D}/warp/{from.X},{from.Y}");

    /// <summary>Formats the source of a game rule group.</summary>
    /// <param name="group">The group name, such as <c>movement</c> or <c>progression</c>.</param>
    internal static string Rules(string group) => FormattableString.Invariant($"rules/{group}");
}
