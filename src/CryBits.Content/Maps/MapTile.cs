namespace CryBits.Content.Maps;

/// <summary>
/// The structure-of-arrays values of one tile in a <see cref="TileLayer"/>.
/// </summary>
/// <remarks>
/// The tile stores an index into the owning map's asset palette rather than an asset identity, so a
/// palette is shared by every chunk and both layers of the map. Source coordinates select the
/// rectangle inside that asset and are expressed in pixels.
/// </remarks>
/// <param name="AssetIndex">The index into the owning map's asset palette.</param>
/// <param name="SourceX">The horizontal source offset in pixels inside the asset.</param>
/// <param name="SourceY">The vertical source offset in pixels inside the asset.</param>
/// <param name="Flags">The rendering and authoring flags of the tile.</param>
public readonly record struct MapTile(ushort AssetIndex, byte SourceX, byte SourceY, TileFlags Flags);
