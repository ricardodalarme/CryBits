using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Assigns one tile of a chunk layer.
/// </summary>
/// <remarks>
/// Painting a tile on an absent chunk creates the chunk implicitly. A tile that resolves to the
/// default tile in an otherwise empty chunk leaves the chunk empty, so the draft does not keep a dense
/// zero chunk. Consecutive strokes on the same layer and adjacent local indices can be coalesced into
/// one undo entry through the workspace.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="ChunkCoord">The chunk coordinate.</param>
/// <param name="Layer">The layer to edit, one of the map's layers.</param>
/// <param name="LocalIndex">The chunk-local tile index, from 0 through 1023.</param>
/// <param name="Value">The tile value to store.</param>
public sealed record SetTileEdit(MapId MapId, ChunkCoord ChunkCoord, MapLayerId Layer, int LocalIndex, MapTile Value)
    : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, ChunkCoord);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequireLocalIndex(LocalIndex);
        EditValidation.RequireTileInBounds(definition, ChunkCoord, LocalIndex);
        if (definition.FindLayer(Layer) is null)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"The map has no layer {Layer}."));
        }

        var chunk = EditValidation.ReadChunk(context, MapId, ChunkCoord, definition.Revision);
        return ChunkEditing.CanonicalizeOrAbsent(
            ChunkEditing.WithTile(chunk, Layer, LocalIndex, Value),
            definition.Revision
        );
    }
}

/// <summary>
/// Drops the tiles one layer holds in a chunk, which a deleted layer takes with it.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="ChunkCoord">The chunk coordinate.</param>
/// <param name="Layer">The layer whose tiles are dropped.</param>
public sealed record RemoveChunkLayerEdit(MapId MapId, ChunkCoord ChunkCoord, MapLayerId Layer) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, ChunkCoord);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        var chunk = EditValidation.ReadChunk(context, MapId, ChunkCoord, definition.Revision);
        return ChunkEditing.CanonicalizeOrAbsent(ChunkEditing.WithoutLayer(chunk, Layer), definition.Revision);
    }
}

/// <summary>
/// Blocks or clears one tile in a chunk's collision mask.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="ChunkCoord">The chunk coordinate.</param>
/// <param name="LocalIndex">The chunk-local tile index, from 0 through 1023.</param>
/// <param name="Blocked"><see langword="true"/> to block the tile; <see langword="false"/> to clear it.</param>
public sealed record SetCollisionEdit(MapId MapId, ChunkCoord ChunkCoord, int LocalIndex, bool Blocked) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, ChunkCoord);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequireLocalIndex(LocalIndex);
        EditValidation.RequireTileInBounds(definition, ChunkCoord, LocalIndex);

        var chunk = EditValidation.ReadChunk(context, MapId, ChunkCoord, definition.Revision);
        return ChunkEditing.CanonicalizeOrAbsent(
            ChunkEditing.WithCollision(chunk, LocalIndex, Blocked),
            definition.Revision
        );
    }
}

/// <summary>
/// Assigns or removes the sparse attribute of one tile.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="ChunkCoord">The chunk coordinate.</param>
/// <param name="LocalIndex">The chunk-local tile index, from 0 through 1023.</param>
/// <param name="Value">
/// The attribute to store, or <see langword="null"/> to remove it. <see cref="TileAttribute.Empty"/> is
/// normalized to removal because an authored tile without a payload is the absence of an entry.
/// </param>
public sealed record SetTileAttributeEdit(MapId MapId, ChunkCoord ChunkCoord, int LocalIndex, TileAttribute? Value)
    : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, ChunkCoord);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequireLocalIndex(LocalIndex);
        EditValidation.RequireTileInBounds(definition, ChunkCoord, LocalIndex);

        var chunk = EditValidation.ReadChunk(context, MapId, ChunkCoord, definition.Revision);
        return ChunkEditing.CanonicalizeOrAbsent(
            ChunkEditing.WithAttribute(chunk, LocalIndex, Value),
            definition.Revision
        );
    }
}
