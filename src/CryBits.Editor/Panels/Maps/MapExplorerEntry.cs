using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Maps;

/// <summary>One row of the Map Explorer list.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="Name">The localized map name the list shows.</param>
public sealed record MapExplorerEntry(MapId Id, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
