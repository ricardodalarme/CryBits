using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// A texture atlas and the tiles cut out of it.
/// </summary>
[Definition("tileset", List = "tilesets", Title = "Tilesets", OwnScreen = true)]
public sealed record TilesetDefinition : Definition<TilesetDefinition>
{
    private readonly ImmutableArray<TilesetTile> _tiles = [];
    private readonly ImmutableArray<AutotileDefinition> _autotiles = [];

    /// <summary>The asset that holds the tileset texture.</summary>
    public required AssetId Texture { get; init; }

    /// <summary>The width of one tile in pixels.</summary>
    public required int TileWidth { get; init; }

    /// <summary>The height of one tile in pixels.</summary>
    public required int TileHeight { get; init; }

    /// <summary>The tiles available in this tileset.</summary>
    public ImmutableArray<TilesetTile> Tiles
    {
        get => _tiles;
        init => _tiles = ContentArrays.Normalize(value);
    }

    /// <summary>The autotile rules that resolve neighbour masks to tiles of this tileset.</summary>
    public ImmutableArray<AutotileDefinition> Autotiles
    {
        get => _autotiles;
        init => _autotiles = ContentArrays.Normalize(value);
    }

    /// <summary>Returns <see langword="true"/> when two tiles share the same <see cref="TilesetTile.Index"/>.</summary>
    /// <returns><see langword="true"/> when the tile indices are not unique.</returns>
    /// <remarks>
    /// A tile index addresses a tile in maps, so duplicates are invalid content. Content validation
    /// (W2-D) must reject a tileset whose indices collide; this helper keeps the rule testable.
    /// </remarks>
    public bool HasDuplicateTileIndices()
    {
        if (Tiles.Length < 2)
        {
            return false;
        }

        var seen = new HashSet<int>(Tiles.Length);
        foreach (var tile in Tiles)
        {
            if (!seen.Add(tile.Index))
            {
                return true;
            }
        }

        return false;
    }
}
