using System.Collections.Immutable;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// A texture atlas and the tiles cut out of it.
/// </summary>
public sealed record TilesetDefinition : Definition<TilesetDefinition>
{
    /// <summary>The asset that holds the tileset texture.</summary>
    public required AssetId Texture { get; init; }

    /// <summary>The width of one tile in pixels.</summary>
    public required int TileWidth { get; init; }

    /// <summary>The height of one tile in pixels.</summary>
    public required int TileHeight { get; init; }

    /// <summary>The tiles available in this tileset.</summary>
    public ImmutableArray<TilesetTile> Tiles { get; init; } = [];
}
