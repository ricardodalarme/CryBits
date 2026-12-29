using CryBits.Content.Maps.Tiles;

namespace CryBits.Content.Definitions.Tilesets;

/// <summary>
/// One tile source rectangle inside a tileset texture.
/// </summary>
/// <param name="Index">The stable index of the tile inside the tileset.</param>
/// <param name="SourceX">The left pixel coordinate of the source rectangle.</param>
/// <param name="SourceY">The top pixel coordinate of the source rectangle.</param>
/// <param name="Width">The width of the source rectangle in pixels.</param>
/// <param name="Height">The height of the source rectangle in pixels.</param>
/// <param name="Blocked">Whether the tile blocks movement.</param>
/// <param name="Flags">The rendering and authoring flags of the tile.</param>
public readonly record struct TilesetTile(
    int Index,
    int SourceX,
    int SourceY,
    int Width,
    int Height,
    bool Blocked,
    TileFlags Flags = default
);
