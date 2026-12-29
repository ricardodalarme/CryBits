using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Shape validation shared by workspace edits.
/// </summary>
/// <remarks>
/// These checks cover the invariants an edit can decide on its own: the target map exists, a tile is
/// inside the map bounds, a chunk intersects the map, an index addresses a chunk-local tile, and an
/// identity is not empty. Content-level rules such as reference integrity and balance ranges belong to
/// <c>ContentValidator</c> and are deliberately not duplicated here.
/// </remarks>
internal static class EditValidation
{
    /// <summary>Builds the exception thrown when an edit is not applicable.</summary>
    /// <param name="message">The human-readable reason.</param>
    /// <returns>The exception to throw.</returns>
    internal static ArgumentException Reject(string message) => new(message);

    /// <summary>Reads the current map definition or rejects the edit.</summary>
    /// <param name="context">The current draft lookup.</param>
    /// <param name="mapId">The map identity the edit names.</param>
    /// <returns>The current map definition.</returns>
    internal static MapDefinition RequireMap(IWorkspaceEditContext context, MapId mapId)
    {
        if (mapId.IsEmpty)
        {
            throw Reject("A map edit requires a non-empty map identity.");
        }

        if (!context.TryGetDocument(DocumentPath.Map(mapId), out var value) || value is not MapDefinition definition)
        {
            throw Reject(FormattableString.Invariant($"The map '{mapId.Value:D}' does not exist in the workspace."));
        }

        return definition;
    }

    /// <summary>Reads the current map definition when it exists.</summary>
    /// <param name="context">The current draft lookup.</param>
    /// <param name="mapId">The map identity the edit names.</param>
    /// <returns>The current map definition, or <see langword="null"/> when the map is absent.</returns>
    internal static MapDefinition? FindMap(IWorkspaceEditContext context, MapId mapId) =>
        !mapId.IsEmpty
        && context.TryGetDocument(DocumentPath.Map(mapId), out var value)
        && value is MapDefinition definition
            ? definition
            : null;

    /// <summary>Validates a chunk-local tile index.</summary>
    /// <param name="localIndex">The index to validate.</param>
    internal static void RequireLocalIndex(int localIndex)
    {
        if ((uint)localIndex >= TileGeometry.TilesPerChunk)
        {
            throw Reject(
                FormattableString.Invariant(
                    $"A chunk-local tile index must be between 0 and {TileGeometry.TilesPerChunk - 1}, but it is {localIndex}."
                )
            );
        }
    }

    /// <summary>Validates that a chunk-local tile lies inside the map bounds.</summary>
    /// <param name="definition">The owning map.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="localIndex">The chunk-local tile index.</param>
    internal static void RequireTileInBounds(MapDefinition definition, ChunkCoord coord, int localIndex)
    {
        TilePosition position;
        try
        {
            position = TileGeometry.GlobalTile(coord, localIndex);
        }
        catch (OverflowException)
        {
            throw Reject("The chunk coordinate is outside the representable tile range.");
        }

        if (!definition.Contains(position))
        {
            throw Reject(
                FormattableString.Invariant(
                    $"The tile '{position.X},{position.Y}' is outside the bounds of map '{definition.Id.Value:D}'."
                )
            );
        }
    }

    /// <summary>Validates that a chunk intersects the map bounds.</summary>
    /// <param name="definition">The owning map.</param>
    /// <param name="coord">The chunk coordinate.</param>
    internal static void RequireChunkInBounds(MapDefinition definition, ChunkCoord coord)
    {
        TileRect rect;
        try
        {
            rect = coord.ToTileRect();
        }
        catch (OverflowException)
        {
            throw Reject("The chunk coordinate is outside the representable tile range.");
        }

        if (!definition.Bounds.Intersects(rect))
        {
            throw Reject(
                FormattableString.Invariant(
                    $"The chunk '{coord.X},{coord.Y}' does not intersect the bounds of map '{definition.Id.Value:D}'."
                )
            );
        }
    }

    /// <summary>Validates that an authored position lies inside the map bounds.</summary>
    /// <param name="definition">The owning map.</param>
    /// <param name="position">The authored tile.</param>
    /// <param name="what">The authored record name used in the rejection message.</param>
    internal static void RequirePosition(MapDefinition definition, TilePosition position, string what)
    {
        if (!definition.Contains(position))
        {
            throw Reject(
                FormattableString.Invariant(
                    $"{what} at '{position.X},{position.Y}' is outside the bounds of map '{definition.Id.Value:D}'."
                )
            );
        }
    }

    /// <summary>Reads the current chunk or treats an absent chunk as empty.</summary>
    /// <param name="context">The current draft lookup.</param>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="revision">The owning map revision, used for a chunk that does not exist yet.</param>
    /// <returns>The current chunk, or a synthetic empty chunk carrying the map revision.</returns>
    /// <exception cref="ArgumentException">The current document is not a map chunk.</exception>
    internal static MapChunk ReadChunk(IWorkspaceEditContext context, MapId mapId, ChunkCoord coord, int revision)
    {
        var path = DocumentPath.Chunk(mapId, coord);
        if (!context.TryGetDocument(path, out var value))
        {
            return ChunkEditing.Empty(coord, revision);
        }

        return value is MapChunk chunk
            ? chunk
            : throw Reject(FormattableString.Invariant($"The document '{path}' is not a map chunk."));
    }
}
