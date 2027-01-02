using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Adds a map, replaces its properties, or removes it.
/// </summary>
/// <remarks>
/// Tiles, collision and attributes live in chunk documents and are not touched: a replaced definition
/// keeps the chunks of the map, and a removed map drops them with it.
/// </remarks>
/// <param name="MapId">The map identity.</param>
/// <param name="Definition">The new definition, or <see langword="null"/> to remove the map.</param>
public sealed record SetMapEdit(MapId MapId, MapDefinition? Definition) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        if (MapId.IsEmpty)
        {
            throw EditValidation.Reject("A map edit requires a non-empty map identity.");
        }

        if (Definition is null)
        {
            EditValidation.RequireMap(context, MapId);
        }
        else if (Definition.Id != MapId)
        {
            throw EditValidation.Reject("The map definition carries another identity.");
        }
        else if (Definition.Bounds.Width <= 0 || Definition.Bounds.Height <= 0)
        {
            throw EditValidation.Reject("A map needs a width and a height of at least one tile.");
        }
        else if (MapLayer.Problem(Definition.Layers) is { } problem)
        {
            throw EditValidation.Reject(problem);
        }
        else if (Definition.AssetPalette is not [{ IsEmpty: true }, ..])
        {
            throw EditValidation.Reject("Slot 0 of a map palette is the empty, see-through cell.");
        }

        return Definition;
    }
}
