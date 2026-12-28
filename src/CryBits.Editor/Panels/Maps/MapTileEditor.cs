using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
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

        return _draft.Apply(MapEditFactory.SetCollision(_draft.Map.Definition.Id, tile, blocked), coalesce: false);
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

        return _draft.Apply(MapEditFactory.SetAttribute(_draft.Map.Definition.Id, tile, attribute), coalesce: false);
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

        if (ResolveAutotile(entry) is { } autotile)
        {
            return PaintAutotile(tile, entry, autotile, continueStroke);
        }

        var definition = _draft.Map.Definition;
        var slot = entry.Index >= 0 ? entry.Index : definition.AssetPalette.Length;
        var paint = MapEditFactory.Paint(
            definition.Id,
            tile,
            _layer(),
            new MapTile(
                checked((ushort)slot),
                checked((ushort)_brush.SourceX),
                checked((ushort)_brush.SourceY),
                _brush.Flags
            )
        );

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(10);
        if (entry.Index < 0)
        {
            // The first tile of a tileset also lists its image in the map.
            edits.Add(
                new SetMapEdit(
                    definition.Id,
                    definition with
                    {
                        AssetPalette = definition.AssetPalette.Add(entry.Asset),
                    }
                )
            );
        }

        AddOverwrittenAutotileEdits(edits, definition, tile, FindAutotileForTile(definition, tile), newCells: null);
        edits.Add(paint);

        return edits.Count == 1
            ? _draft.Apply(paint, continueStroke)
            : _draft.ApplySequence(edits.ToImmutable(), continueStroke);
    }

    /// <summary>Resolves the autotile rule a palette entry paints, or <see langword="null"/> for a plain tile.</summary>
    private (TilesetDefinition Tileset, AutotileDefinition Autotile)? ResolveAutotile(MapPaletteEntry entry)
    {
        if (entry.Autotile is { } explicitRule && entry.Tileset is { } explicitTileset)
        {
            return (explicitTileset, explicitRule);
        }

        if ((_brush.Flags & TileFlags.Autotile) == 0)
        {
            return null;
        }

        foreach (var tileset in _draft.Definitions.Tilesets.Items)
        {
            if (tileset.Texture != entry.Asset)
            {
                continue;
            }

            foreach (var autotile in tileset.Autotiles)
            {
                if (ContainsSourceCell(tileset, autotile, _brush.SourceX, _brush.SourceY))
                {
                    return (tileset, autotile);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Paints an autotile cell and re-evaluates every adjacent cell of the same autotile so the new
    /// edges and inner corners match the neighbours.
    /// </summary>
    private bool PaintAutotile(
        TilePosition tile,
        MapPaletteEntry entry,
        (TilesetDefinition Tileset, AutotileDefinition Autotile) rule,
        bool continueStroke
    )
    {
        if (_draft.Map is null)
        {
            return false;
        }

        var definition = _draft.Map.Definition;
        if (!definition.Contains(tile))
        {
            return false;
        }

        var (tileset, autotile) = rule;
        if (!TryBuildPattern(tileset, autotile, out var patternTiles, out var patternCells))
        {
            _draft.Report("The autotile rule has no tiles.");
            return false;
        }

        var slot = entry.Index >= 0 ? entry.Index : definition.AssetPalette.Length;
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        if (entry.Index < 0)
        {
            edits.Add(
                new SetMapEdit(
                    definition.Id,
                    definition with
                    {
                        AssetPalette = definition.AssetPalette.Add(entry.Asset),
                    }
                )
            );
        }

        bool IsMember(TilePosition position)
        {
            if (position == tile)
            {
                return true;
            }

            return IsAutotileMember(definition, position, slot, patternCells);
        }

        var affected = new List<TilePosition>(9) { tile };
        foreach ((var dx, var dy) in NeighborOffsets)
        {
            var neighbour = new TilePosition(tile.X + dx, tile.Y + dy);
            if (neighbour != tile && definition.Contains(neighbour) && IsMember(neighbour))
            {
                affected.Add(neighbour);
            }
        }

        var oldRule = FindAutotileForTile(definition, tile);
        var sameRule =
            oldRule is { } existing
            && existing.Slot == slot
            && existing.Tileset.Id == tileset.Id
            && existing.Autotile == autotile;
        if (!sameRule)
        {
            AddOverwrittenAutotileEdits(edits, definition, tile, oldRule, affected);
        }

        AddAutotileEdits(edits, definition, affected, slot, autotile, patternTiles, IsMember);
        return _draft.ApplySequence(edits.ToImmutable(), continueStroke);
    }

    /// <summary>
    /// Re-evaluates the cells of an autotile rule that loses a cell to another tile or autotile, so the
    /// remaining edges stay correct.
    /// </summary>
    private void AddOverwrittenAutotileEdits(
        ImmutableArray<WorkspaceEdit>.Builder edits,
        MapDefinition definition,
        TilePosition tile,
        (TilesetDefinition Tileset, AutotileDefinition Autotile, int Slot)? oldRule,
        IReadOnlyCollection<TilePosition>? newCells
    )
    {
        if (oldRule is not { } rule)
        {
            return;
        }

        var (tileset, autotile, oldSlot) = rule;
        if (!TryBuildPattern(tileset, autotile, out var oldPatternTiles, out var oldPatternCells))
        {
            return;
        }

        var replaced = new HashSet<TilePosition> { tile };
        if (newCells is not null)
        {
            foreach (var cell in newCells)
            {
                replaced.Add(cell);
            }
        }

        bool WasOldMember(TilePosition position) =>
            !replaced.Contains(position) && IsAutotileMember(definition, position, oldSlot, oldPatternCells);

        var changed = new HashSet<TilePosition> { tile };
        if (newCells is not null)
        {
            foreach (var cell in newCells)
            {
                if (cell != tile && IsAutotileMember(definition, cell, oldSlot, oldPatternCells))
                {
                    changed.Add(cell);
                }
            }
        }

        var affected = new HashSet<TilePosition>();
        foreach (var cell in changed)
        {
            foreach ((var dx, var dy) in NeighborOffsets)
            {
                var neighbour = new TilePosition(cell.X + dx, cell.Y + dy);
                if (definition.Contains(neighbour) && WasOldMember(neighbour))
                {
                    affected.Add(neighbour);
                }
            }
        }

        if (affected.Count == 0)
        {
            return;
        }

        var ordered = affected.OrderBy(static position => position.Y).ThenBy(static position => position.X).ToList();
        AddAutotileEdits(edits, definition, ordered, oldSlot, autotile, oldPatternTiles, WasOldMember);
    }

    private void AddAutotileEdits(
        ImmutableArray<WorkspaceEdit>.Builder edits,
        MapDefinition definition,
        List<TilePosition> positions,
        int slot,
        AutotileDefinition autotile,
        Dictionary<int, TilesetTile> patternTiles,
        Func<TilePosition, bool> isMember
    )
    {
        foreach (var position in positions)
        {
            var mask = AutotileRules.NeighborMask(
                (dx, dy) =>
                {
                    var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                    return neighbour != position && isMember(neighbour);
                }
            );
            var tileIndex = autotile.ResolveTileIndex(mask);
            if (!patternTiles.TryGetValue(tileIndex, out var resolved))
            {
                continue;
            }

            var value = new MapTile(
                checked((ushort)slot),
                checked((ushort)resolved.SourceX),
                checked((ushort)resolved.SourceY),
                TileFlags.Autotile
            );
            edits.Add(MapEditFactory.Paint(definition.Id, position, _layer(), value));
        }
    }

    private static bool TryBuildPattern(
        TilesetDefinition tileset,
        AutotileDefinition autotile,
        out Dictionary<int, TilesetTile> patternTiles,
        out HashSet<(int X, int Y)> patternCells
    )
    {
        patternTiles = [];
        patternCells = [];
        foreach (var pattern in tileset.Tiles)
        {
            patternTiles.TryAdd(pattern.Index, pattern);
        }

        foreach (var index in autotile.Tiles)
        {
            if (patternTiles.TryGetValue(index, out var pattern))
            {
                patternCells.Add((pattern.SourceX, pattern.SourceY));
            }
        }

        return patternCells.Count > 0;
    }

    private bool IsAutotileMember(
        MapDefinition definition,
        TilePosition position,
        int slot,
        HashSet<(int X, int Y)> patternCells
    )
    {
        if (!definition.Contains(position) || ReadTile(_draft.Map!, position, _layer()) is not { } current)
        {
            return false;
        }

        return current.AssetIndex == slot
            && (current.Flags & TileFlags.Autotile) != 0
            && patternCells.Contains((current.SourceX, current.SourceY));
    }

    private (TilesetDefinition Tileset, AutotileDefinition Autotile, int Slot)? FindAutotileForTile(
        MapDefinition definition,
        TilePosition position
    )
    {
        if (
            ReadTile(_draft.Map!, position, _layer()) is not { } tile
            || (tile.Flags & TileFlags.Autotile) == 0
            || tile.AssetIndex >= definition.AssetPalette.Length
        )
        {
            return null;
        }

        var asset = definition.AssetPalette[tile.AssetIndex];
        foreach (var tileset in _draft.Definitions.Tilesets.Items)
        {
            if (tileset.Texture != asset)
            {
                continue;
            }

            foreach (var autotile in tileset.Autotiles)
            {
                if (ContainsSourceCell(tileset, autotile, tile.SourceX, tile.SourceY))
                {
                    return (tileset, autotile, tile.AssetIndex);
                }
            }
        }

        return null;
    }

    /// <summary>The eight neighbour offsets in <see cref="AutotileNeighbors"/> order.</summary>
    private static readonly (int X, int Y)[] NeighborOffsets =
    [
        (0, -1),
        (1, -1),
        (1, 0),
        (1, 1),
        (0, 1),
        (-1, 1),
        (-1, 0),
        (-1, -1),
    ];

    private static bool ContainsSourceCell(
        TilesetDefinition tileset,
        AutotileDefinition autotile,
        int sourceX,
        int sourceY
    )
    {
        foreach (var tile in tileset.Tiles)
        {
            if (tile.SourceX != sourceX || tile.SourceY != sourceY)
            {
                continue;
            }

            foreach (var index in autotile.Tiles)
            {
                if (index == tile.Index)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static MapTile? ReadTile(MapContent map, TilePosition position, MapTileLayer layer)
    {
        var coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out var chunk))
        {
            return null;
        }

        var tiles = layer == MapTileLayer.Ground ? chunk.Ground : chunk.Fringe;
        if (tiles.IsEmpty)
        {
            return null;
        }

        return tiles[TileGeometry.LocalIndex(position)];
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

        // Without an empty palette slot, the unauthored cell is palette 0, cell 0,0.
        var edit = MapEditFactory.Erase(_draft.Map.Definition, tile, _layer())
            ?? MapEditFactory.Paint(_draft.Map.Definition.Id, tile, _layer(), MapEditFactory.EmptyTile);
        var definition = _draft.Map.Definition;
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(10);
        edits.Add(edit);
        AddOverwrittenAutotileEdits(edits, definition, tile, FindAutotileForTile(definition, tile), newCells: null);
        return edits.Count > 1
            ? _draft.ApplySequence(edits.ToImmutable(), continueStroke)
            : _draft.Apply(edit, continueStroke);
    }

    internal bool ToggleCollision(TilePosition tile)
    {
        if (_draft.Map is null)
        {
            return false;
        }

        var blocked = MapSelection.Read(_draft.Map, tile, _layer()).Blocked;
        return _draft.Apply(MapEditFactory.SetCollision(_draft.Map.Definition.Id, tile, !blocked), coalesce: false);
    }
}
