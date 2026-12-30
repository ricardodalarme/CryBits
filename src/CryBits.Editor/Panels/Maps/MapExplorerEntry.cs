using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Maps;

/// <summary>One row of the Map Explorer list.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="Name">The localized map name the list shows.</param>
/// <param name="IsDirty">Whether the map has changes that are not saved.</param>
/// <param name="HasError">Whether the editor found an error on the map.</param>
public sealed record MapExplorerEntry(MapId Id, string Name, bool IsDirty = false, bool HasError = false)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
