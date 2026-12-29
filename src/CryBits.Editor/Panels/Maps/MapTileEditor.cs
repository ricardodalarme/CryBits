using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Maps;

/// <summary>Changes the tiles of the open map: painting, erasing, autotile edges, collision and attributes.</summary>
public sealed class MapTileEditor
{
    private readonly MapDraft _draft;
    private readonly MapBrush _brush;
    private readonly Func<MapTileLayer> _layer;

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

        var paint = new MapPaint(
            entry.Index,
            entry.Asset,
            checked((ushort)_brush.SourceX),
            checked((ushort)_brush.SourceY),
            _brush.Flags,
            entry.Autotile is null ? null : entry.Tileset,
            entry.Autotile
        );
        var painted = MapEditing.PaintTiles(_draft.Map, _draft.Definitions.Tilesets.Items, _layer(), [tile], paint);
        return Stage(painted, continueStroke);
    }

    /// <summary>Erases the active layer tile.</summary>
    /// <param name="tile">The global tile to erase.</param>
    /// <param name="continueStroke">Whether the edit continues an adjacent tile stroke.</param>
    /// <returns><see langword="true"/> when an edit was staged.</returns>
    public bool Erase(TilePosition tile, bool continueStroke)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        var erased = MapEditing.EraseTile(_draft.Map, _draft.Definitions.Tilesets.Items, _layer(), tile);
        return Stage(erased, continueStroke);
    }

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
