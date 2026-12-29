using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// The structure-of-arrays values of one tile in a <see cref="TileLayer"/>.
/// </summary>
/// <remarks>
/// <para>
/// The tile stores an index into the owning map's asset palette rather than an asset identity, so a
/// palette is shared by every chunk and both layers of the map. Source coordinates select the
/// rectangle inside that asset and are expressed in pixels.
/// </para>
/// <para>
/// <see cref="SourceX"/> and <see cref="SourceY"/> are the static source rectangle of the tile in the
/// asset. When <see cref="TileFlags.Animated"/> is set, the animation frames and their timing come
/// from the referenced asset's <c>AssetDescriptor.Frames</c> (ADR-027); schema v1 has no per-tile frame
/// sequence, and the tile's source rectangle identifies the sheet cell (the base offset) rather than a
/// frame index.
/// </para>
/// </remarks>
/// <param name="AssetIndex">The index into the owning map's asset palette.</param>
/// <param name="SourceX">The horizontal source offset in pixels inside the asset.</param>
/// <param name="SourceY">The vertical source offset in pixels inside the asset.</param>
/// <param name="Flags">The rendering and authoring flags of the tile.</param>
public readonly record struct MapTile(ushort AssetIndex, ushort SourceX, ushort SourceY, TileFlags Flags);
