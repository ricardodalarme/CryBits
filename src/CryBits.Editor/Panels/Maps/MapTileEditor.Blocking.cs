using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

// Painting a tile the tileset marks as blocked blocks the cell; taking it away unblocks it. Collision the
// author set by hand on other cells and tiles is left alone.
public sealed partial class MapTileEditor
{
    private HashSet<TilePosition> BlockedByTiles(IEnumerable<TilePosition> cells) => [.. cells.Where(HasBlockingTile)];

    private bool HasBlockingTile(TilePosition cell)
    {
        if (_draft.Map is not { } map || !map.Chunks.TryGetValue(ChunkCoord.FromTile(cell), out var chunk))
        {
            return false;
        }

        var index = TileGeometry.LocalIndex(cell);
        return Blocks(chunk.Ground) || Blocks(chunk.Fringe);

        bool Blocks(TileLayer layer)
        {
            if (layer.IsEmpty)
            {
                return false;
            }

            var tile = layer[index];
            var palette = map.Definition.AssetPalette;
            return tile.AssetIndex < palette.Length
                && _draft.Definitions.Tilesets.Items.Any(tileset =>
                    tileset.Texture == palette[tile.AssetIndex]
                    && tileset.Tiles.Any(candidate =>
                        candidate.Blocked && candidate.SourceX == tile.SourceX && candidate.SourceY == tile.SourceY
                    )
                );
        }
    }

    private bool ApplyBlocking(IEnumerable<TilePosition> cells, HashSet<TilePosition> before, bool applied)
    {
        var changed = false;
        foreach (var cell in cells)
        {
            var blocks = HasBlockingTile(cell);
            if ((blocks || before.Contains(cell)) && IsBlocked(cell) != blocks)
            {
                changed |= _draft.Apply(
                    MapEditing.SetCollision(_draft.Map!.Definition.Id, cell, blocks),
                    applied || changed
                );
            }
        }

        return changed;
    }

    private bool IsBlocked(TilePosition cell) =>
        _draft.Map!.Chunks.TryGetValue(ChunkCoord.FromTile(cell), out var chunk)
        && chunk.Collision.IsBlocked(
            TileGeometry.LocalIndex(cell) % ChunkCoord.SizeInTiles,
            TileGeometry.LocalIndex(cell) / ChunkCoord.SizeInTiles
        );
}
