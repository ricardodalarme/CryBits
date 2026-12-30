using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Changes the tiles of the open map: painting, erasing, autotile edges, collision and attributes.</summary>
public sealed partial class MapTileEditor
{
    private readonly MapDraft _draft;
    private readonly MapBrush _brush;
    private readonly Func<MapTileLayer> _layer;
    private TilePosition _anchor;

    internal MapTileEditor(MapDraft draft, MapBrush brush, Func<MapTileLayer> layer)
    {
        _draft = draft;
        _brush = brush;
        _layer = layer;
    }

    /// <summary>Sets the collision mask of a tile.</summary>
    /// <param name="tile">The global tile.</param>
    /// <param name="blocked">Whether the tile becomes blocked.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool SetCollision(TilePosition tile, bool blocked)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        return _draft.Apply(MapEditing.SetCollision(_draft.Map.Definition.Id, tile, blocked), coalesce: false);
    }

    /// <summary>Sets the sparse attribute of a tile.</summary>
    /// <param name="tile">The global tile.</param>
    /// <param name="attribute">The attribute to store, or <see langword="null"/> to remove it.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool SetAttribute(TilePosition tile, TileAttribute? attribute)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        return _draft.Apply(MapEditing.SetAttribute(_draft.Map.Definition.Id, tile, attribute), coalesce: false);
    }

    /// <summary>Paints the active palette tile on the active layer.</summary>
    /// <param name="tile">The global tile to paint.</param>
    /// <param name="continueStroke">Whether the edit continues an adjacent tile stroke.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Paint(TilePosition tile, bool continueStroke)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        if (_brush.Entry is not { } entry)
        {
            _draft.Report("Create a tileset first, then paint with it.");
            return false;
        }

        // A stroke lays the stamp on one grid, so dragging repeats it without seams.
        if (!continueStroke)
        {
            _anchor = tile;
        }

        var stamped = entry.Autotile is null;
        var width = stamped ? _brush.StampWidth : 1;
        var height = stamped ? _brush.StampHeight : 1;
        var covered = Block(tile, width, height).ToArray();
        var before = BlockedByTiles(covered);
        var cells = covered
            .GroupBy(cell => (X: Wrap(cell.X - _anchor.X, width), Y: Wrap(cell.Y - _anchor.Y, height)))
            .ToArray();
        var (sourceX, sourceY, size) = (_brush.SourceX, _brush.SourceY, _brush.TileSize);
        var applied = false;
        foreach (var group in cells)
        {
            var paint = new MapPaint(
                entry.Index,
                entry.Asset,
                checked((ushort)(sourceX + (group.Key.X * size))),
                checked((ushort)(sourceY + (group.Key.Y * size))),
                _brush.Flags,
                stamped ? null : entry.Tileset,
                entry.Autotile
            );
            var painted = MapEditing.PaintTiles(
                _draft.Map,
                _draft.Definitions.Tilesets.Items,
                _layer(),
                [.. group],
                paint
            );
            applied |= Stage(painted, continueStroke || applied);
        }

        return ApplyBlocking(covered, before, continueStroke || applied) || applied;
    }

    /// <summary>Erases what the brush covers on the active layer.</summary>
    /// <param name="tile">The top left tile to erase.</param>
    /// <param name="continueStroke">Whether the edit continues an adjacent tile stroke.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Erase(TilePosition tile, bool continueStroke)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        var covered = Block(tile, 1, 1).ToArray();
        var before = BlockedByTiles(covered);
        var applied = false;
        foreach (var cell in covered)
        {
            var erased = MapEditing.EraseTile(_draft.Map, _draft.Definitions.Tilesets.Items, _layer(), cell);
            applied |= Stage(erased, continueStroke || applied);
        }

        return ApplyBlocking(covered, before, continueStroke || applied) || applied;
    }

    // The tiles one click covers that lie on the map, with the clicked tile at the top left.
    private IEnumerable<TilePosition> Block(TilePosition tile, int width, int height) =>
        from y in Enumerable.Range(tile.Y, height * _brush.Size)
        from x in Enumerable.Range(tile.X, width * _brush.Size)
        let cell = new TilePosition(x, y)
        where _draft.Map!.Definition.Contains(cell)
        select cell;

    private static int Wrap(int value, int length) => ((value % length) + length) % length;

    internal bool ToggleCollision(TilePosition tile)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        var blocked = MapSelection.Read(_draft.Map, tile, _layer()).Blocked;
        return _draft.Apply(MapEditing.SetCollision(_draft.Map.Definition.Id, tile, !blocked), coalesce: false);
    }

    private bool Stage(MapPaintResult painted, bool continueStroke)
    {
        if (painted.Problem is { } problem)
        {
            _draft.Report(problem.Message);
            return false;
        }

        return painted.Edits.Length == 1
            ? _draft.Apply(painted.Edits[0], continueStroke)
            : _draft.ApplySequence(painted.Edits, continueStroke);
    }
}
