using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Maps.Thumbnails;

namespace CryBits.Editor.Panels.Maps;

/// <summary>One row of the Map Explorer list.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="Name">The localized map name the list shows.</param>
/// <param name="IsDirty">Whether the map has changes that are not saved.</param>
/// <param name="HasError">Whether the editor found an error on the map.</param>
/// <param name="Map">The map, for its picture.</param>
/// <param name="Thumbnails">Where the picture comes from.</param>
public sealed record MapExplorerEntry(
    MapId Id,
    string Name,
    bool IsDirty = false,
    bool HasError = false,
    MapContent? Map = null,
    MapThumbnails? Thumbnails = null
)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
