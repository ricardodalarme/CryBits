using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Maps;

/// <summary>What a paint tool writes into map cells.</summary>
/// <param name="PaletteIndex">An existing palette slot, or -1 to add <paramref name="Asset"/> to the palette first.</param>
/// <param name="Asset">The tileset texture the painted cells show.</param>
/// <param name="SourceX">The source X cell in the texture for a plain tile.</param>
/// <param name="SourceY">The source Y cell in the texture for a plain tile.</param>
/// <param name="Flags">The tile flags for a plain tile.</param>
/// <param name="Tileset">The tileset that owns the autotile rule, or <see langword="null"/> for a plain tile.</param>
/// <param name="Autotile">The autotile rule to resolve, or <see langword="null"/> for a plain tile.</param>
public sealed record MapPaint(
    int PaletteIndex,
    AssetId Asset,
    ushort SourceX,
    ushort SourceY,
    TileFlags Flags,
    TilesetDefinition? Tileset = null,
    AutotileDefinition? Autotile = null
)
{
    /// <summary>
    /// Whether an empty map palette gets a blank first slot so unpainted cells stay empty. The tile tools
    /// set it; the editor's brush adds its asset where the palette ends.
    /// </summary>
    public bool ReserveEmptyPaletteSlot { get; init; }
}

/// <summary>A reason a paint produced no edits.</summary>
/// <param name="Code">The stable tool error code.</param>
/// <param name="Message">What the maker reads.</param>
public sealed record MapPaintProblem(string Code, string Message);

/// <summary>The result of a tile paint: the edits in order, or the problem.</summary>
/// <param name="Edits">The edits to apply.</param>
/// <param name="Problem">Why no edits were built, or <see langword="null"/>.</param>
public sealed record MapPaintResult(ImmutableArray<WorkspaceEdit> Edits, MapPaintProblem? Problem = null);

/// <summary>
/// Builds the typed workspace edits for every map change: tiles, collision, attributes, warps, spawns,
/// NPCs, events and map rules. The editor and the content tools both call it.
/// </summary>
/// <remarks>
/// Spawns, NPC placements and warps are authored arrays in <see cref="MapDefinition"/>, while the per-tile
/// <see cref="TileAttribute"/> mirror is what the runtime reads. The helpers emit both halves with the same
/// mirror values the content compiler materializes. Autotile painting re-evaluates the neighbour masks of
/// the painted cells and of the autotile cells the paint overwrites.
/// </remarks>
public static class MapEditing
{
    /// <summary>The index-0 default cell: palette slot 0, source 0,0, and no flags.</summary>
    /// <remarks>
    /// The content model has no per-cell "absent" value: a complete layer addresses every cell and the
    /// palette entry decides whether a cell draws. This value is the canonical fully-default cell, not the
    /// erasure result: <see cref="Erase"/> resolves the first empty slot and may therefore target a
    /// different palette index. A map must reserve an empty palette slot for an erased cell to be
    /// invisible.
    /// </remarks>
    public static readonly MapTile EmptyTile = new(0, 0, 0, TileFlags.None);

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

    /// <summary>Builds a tile assignment on the layer that owns a global tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer slot to edit.</param>
    /// <param name="tile">The tile value to store.</param>
    /// <returns>The typed tile edit.</returns>
    public static WorkspaceEdit Paint(MapId mapId, TilePosition position, MapTileLayer layer, MapTile tile) =>
        new SetTileEdit(mapId, TileGeometry.ChunkOf(position), layer, TileGeometry.LocalIndex(position), tile);

    /// <summary>Builds a tile erasure on the layer that owns a global tile.</summary>
    /// <param name="definition">The map whose palette decides the empty tile.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer slot to clear.</param>
    /// <returns>
    /// The typed tile edit that stores the empty tile, or <see langword="null"/> when the palette has
    /// no <see cref="AssetId.Empty"/> slot to clear into.
    /// </returns>
    public static WorkspaceEdit? Erase(MapDefinition definition, TilePosition position, MapTileLayer layer)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return FindEmptyPaletteIndex(definition) is { } emptyIndex
            ? Paint(definition.Id, position, layer, new MapTile(checked((ushort)emptyIndex), 0, 0, TileFlags.None))
            : null;
    }

    /// <summary>Paints cells from a palette entry, tileset tile or autotile rule.</summary>
    /// <param name="map">The map to paint on.</param>
    /// <param name="tilesets">The tilesets of the game, for autotile rules and their source cells.</param>
    /// <param name="layer">The layer to paint.</param>
    /// <param name="positions">The cells to paint.</param>
    /// <param name="paint">What to write into them.</param>
    /// <returns>The edits, or the problem that stopped them.</returns>
    public static MapPaintResult PaintTiles(
        MapContent map,
        IReadOnlyList<TilesetDefinition> tilesets,
        MapTileLayer layer,
        IReadOnlyList<TilePosition> positions,
        MapPaint paint
    )
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(tilesets);
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(paint);

        var rule = ResolveRule(tilesets, paint);
        AutotilePattern? pattern = null;
        if (rule is { } found)
        {
            pattern = BuildPattern(found.Tileset, found.Rule);
            if (pattern is null)
            {
                return new MapPaintResult(
                    [],
                    new MapPaintProblem("content.map.autotile-empty", "The autotile rule has no tiles.")
                );
            }
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        var definition = map.Definition;
        int slot;
        if (paint.PaletteIndex >= 0)
        {
            slot = paint.PaletteIndex;
        }
        else
        {
            var palette = definition.AssetPalette;
            if (palette.Length == 0 && paint.ReserveEmptyPaletteSlot)
            {
                slot = 1;
                edits.Add(
                    new SetMapEdit(definition.Id, definition with { AssetPalette = [AssetId.Empty, paint.Asset] })
                );
            }
            else
            {
                slot = palette.Length;
                edits.Add(new SetMapEdit(definition.Id, definition with { AssetPalette = palette.Add(paint.Asset) }));
            }
        }

        if (slot is < 0 or > ushort.MaxValue)
        {
            return new MapPaintResult(
                [],
                new MapPaintProblem("content.map.palette-full", "The map asset palette is full.")
            );
        }

        var plain = pattern is null
            ? new MapTile((ushort)slot, paint.SourceX, paint.SourceY, paint.Flags)
            : (MapTile?)null;
        return PaintCore(map, tilesets, layer, positions, slot, plain, pattern, edits);
    }

    /// <summary>Clears a cell through the first empty palette slot, or the default cell when none exists.</summary>
    /// <param name="map">The map to clear on.</param>
    /// <param name="tilesets">The tilesets of the game, for autotile rules and their source cells.</param>
    /// <param name="layer">The layer to clear.</param>
    /// <param name="position">The cell to clear.</param>
    /// <returns>The edits, never a problem.</returns>
    public static MapPaintResult EraseTile(
        MapContent map,
        IReadOnlyList<TilesetDefinition> tilesets,
        MapTileLayer layer,
        TilePosition position
    )
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(tilesets);

        var value = FindEmptyPaletteIndex(map.Definition) is { } emptyIndex
            ? new MapTile(checked((ushort)emptyIndex), 0, 0, TileFlags.None)
            : EmptyTile;
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        return PaintCore(map, tilesets, layer, [position], value.AssetIndex, value, null, edits);
    }

    /// <summary>Finds an autotile rule of a tileset by name when its tile table and pattern cells are usable.</summary>
    /// <param name="tileset">The tileset.</param>
    /// <param name="name">The rule name.</param>
    /// <returns>The rule, or <see langword="null"/> when none matches or it has no pattern.</returns>
    public static AutotileDefinition? FindAutotile(TilesetDefinition tileset, string name)
    {
        ArgumentNullException.ThrowIfNull(tileset);
        foreach (var rule in tileset.Autotiles)
        {
            if (
                string.Equals(rule.Name, name, StringComparison.Ordinal)
                && rule.HasValidTileCount()
                && BuildPattern(tileset, rule) is not null
            )
            {
                return rule;
            }
        }

        return null;
    }

    /// <summary>Finds the palette slot an erasure should use.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <returns>The first <see cref="AssetId.Empty"/> slot, or <see langword="null"/> when none exists.</returns>
    public static int? FindEmptyPaletteIndex(MapDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var palette = definition.AssetPalette;
        for (var index = 0; index < palette.Length; index++)
        {
            if (palette[index].IsEmpty)
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>Builds a collision mask edit on one tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="blocked">Whether the tile becomes blocked.</param>
    /// <returns>The typed collision edit.</returns>
    public static WorkspaceEdit SetCollision(MapId mapId, TilePosition position, bool blocked) =>
        new SetCollisionEdit(mapId, TileGeometry.ChunkOf(position), TileGeometry.LocalIndex(position), blocked);

    /// <summary>Builds a sparse attribute edit on one tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="attribute">The attribute to store, or <see langword="null"/> to remove it.</param>
    /// <returns>The typed attribute edit.</returns>
    public static WorkspaceEdit SetAttribute(MapId mapId, TilePosition position, TileAttribute? attribute) =>
        new SetTileAttributeEdit(mapId, TileGeometry.ChunkOf(position), TileGeometry.LocalIndex(position), attribute);

    /// <summary>Marks a rectangle of tiles as bridge, stairs or neither.</summary>
    /// <param name="map">The map to mark.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="bridge">Whether a bridge crosses the tiles.</param>
    /// <param name="stairs">Whether the tiles are stairs.</param>
    /// <returns>The attribute edits that change a cell.</returns>
    public static ImmutableArray<WorkspaceEdit> SetFloor(
        MapContent map,
        int x,
        int y,
        int width,
        int height,
        bool bridge,
        bool stairs
    )
    {
        ArgumentNullException.ThrowIfNull(map);
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                var tile = new TilePosition(column, row);
                var current = ReadAttribute(map, tile) ?? TileAttribute.Empty;
                var next = current with { Bridge = bridge, Stairs = stairs };
                if (next != current)
                {
                    edits.Add(SetAttribute(map.Definition.Id, tile, next.IsEmpty ? null : next));
                }
            }
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that add a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to add.</param>
    /// <returns>The spawn edit followed by the attribute edit that mirrors it.</returns>
    public static ImmutableArray<WorkspaceEdit> AddSpawn(MapContent map, SpawnPoint spawn)
    {
        ArgumentNullException.ThrowIfNull(map);

        var attribute = ReadAttribute(map, spawn.Position) ?? TileAttribute.Empty;
        return
        [
            new AddSpawnEdit(map.Definition.Id, spawn),
            SetAttribute(map.Definition.Id, spawn.Position, attribute with { Spawn = spawn }),
        ];
    }

    /// <summary>Builds the edits that remove a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to remove.</param>
    /// <returns>The removal followed by the attribute edit that clears the mirror.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveSpawn(MapContent map, SpawnPoint spawn)
    {
        ArgumentNullException.ThrowIfNull(map);

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveSpawnEdit(map.Definition.Id, spawn.Id));

        var attribute = ReadAttribute(map, spawn.Position);
        if (attribute?.Spawn == spawn)
        {
            edits.Add(SetAttribute(map.Definition.Id, spawn.Position, WithoutSpawn(attribute)));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that add an NPC placement and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="placement">The placement to add.</param>
    /// <returns>The placement edit followed by the attribute edit that mirrors it.</returns>
    public static ImmutableArray<WorkspaceEdit> AddNpc(MapContent map, NpcPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(placement);

        var attribute = ReadAttribute(map, placement.Position) ?? TileAttribute.Empty;
        var mirror = new SpawnPoint(0, placement.Position, Direction.Down, SpawnKind.Npc);
        return
        [
            new AddNpcPlacementEdit(map.Definition.Id, placement),
            SetAttribute(map.Definition.Id, placement.Position, attribute with { Spawn = mirror }),
        ];
    }

    /// <summary>Builds the edits that remove an NPC placement and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="placement">The placement to remove.</param>
    /// <returns>The placement removal followed by the attribute edit that clears the NPC mirror.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveNpc(MapContent map, NpcPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(placement);

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveNpcPlacementEdit(map.Definition.Id, placement.Position));

        var attribute = ReadAttribute(map, placement.Position);
        if (attribute?.Spawn is { Kind: SpawnKind.Npc } mirror && mirror.Position == placement.Position)
        {
            edits.Add(SetAttribute(map.Definition.Id, placement.Position, WithoutSpawn(attribute)));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that move an NPC placement to another tile.</summary>
    /// <param name="map">The current draft the mirrors are merged into.</param>
    /// <param name="from">The tile that currently hosts the placement.</param>
    /// <param name="to">The new tile.</param>
    /// <returns>The removal edits followed by the addition edits.</returns>
    public static ImmutableArray<WorkspaceEdit> MoveNpc(MapContent map, TilePosition from, TilePosition to)
    {
        ArgumentNullException.ThrowIfNull(map);

        if (from == to)
        {
            return [];
        }

        var placement = FindNpc(map.Definition, from);
        if (placement is null)
        {
            return [];
        }

        // The exact world position belongs to the old tile and does not move with it.
        var moved = new NpcPlacement(placement.Npc, to, placement.RespawnSeconds)
        {
            NightPosition = placement.NightPosition,
            Radius = placement.Radius,
            Count = placement.Count,
            NightCount = placement.NightCount,
            Weight = placement.Weight,
            Others = placement.Others,
        };
        return RemoveNpc(map, placement).AddRange(AddNpc(map, moved));
    }

    /// <summary>Builds the edits that add a warp edge and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="warp">The warp edge to add.</param>
    /// <returns>The warp edit followed by the attribute edit that mirrors it.</returns>
    public static ImmutableArray<WorkspaceEdit> AddWarp(MapContent map, WarpEdge warp)
    {
        ArgumentNullException.ThrowIfNull(map);

        var attribute = ReadAttribute(map, warp.From) ?? TileAttribute.Empty;
        return
        [
            new AddWarpEdit(map.Definition.Id, warp),
            SetAttribute(map.Definition.Id, warp.From, attribute with { Warp = warp.Target }),
        ];
    }

    /// <summary>Builds the edits that remove the warp starting on a tile.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns>The warp removal followed by the attribute edit that clears the mirror.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveWarp(MapContent map, TilePosition from)
    {
        ArgumentNullException.ThrowIfNull(map);

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveWarpEdit(map.Definition.Id, from));

        var attribute = ReadAttribute(map, from);
        if (attribute?.Warp is not null)
        {
            edits.Add(SetAttribute(map.Definition.Id, from, attribute with { Warp = null }));
        }

        return edits.ToImmutable();
    }

    /// <summary>Returns the next free map-local spawn identifier.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <returns>The smallest identifier greater than every authored identifier, or zero.</returns>
    public static int NextSpawnId(MapDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var next = 0;
        foreach (var spawn in definition.Spawns)
        {
            if (spawn.Id >= next)
            {
                next = spawn.Id + 1;
            }
        }

        return next;
    }

    /// <summary>Whether an event placement covers a tile.</summary>
    /// <param name="placement">The placement.</param>
    /// <param name="tile">The tile.</param>
    /// <returns><see langword="true"/> when the tile is inside the placement.</returns>
    public static bool Covers(EventPlacement placement, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(placement);
        return tile.X >= placement.Position.X
            && tile.X < placement.Position.X + placement.Width
            && tile.Y >= placement.Position.Y
            && tile.Y < placement.Position.Y + placement.Height;
    }

    /// <summary>The event copies of a map that cover one tile.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <param name="tile">The tile.</param>
    /// <returns>The covering placements in authored order.</returns>
    public static ImmutableArray<EventPlacement> EventsAt(MapDefinition definition, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var found = ImmutableArray.CreateBuilder<EventPlacement>();
        foreach (var placement in definition.Events)
        {
            if (Covers(placement, tile))
            {
                found.Add(placement);
            }
        }

        return found.ToImmutable();
    }

    /// <summary>Builds the edit that places an event copy on a map.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="placement">The placement to store.</param>
    /// <returns>The placement edit.</returns>
    public static WorkspaceEdit PlaceEvent(MapId mapId, EventPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        return new SetEventPlacementEdit(mapId, placement);
    }

    /// <summary>Builds the edits that remove event copies from a map.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="placements">The placements to remove.</param>
    /// <returns>One removal edit per placement, in the given order.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveEvents(MapId mapId, IEnumerable<EventPlacement> placements)
    {
        ArgumentNullException.ThrowIfNull(placements);
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();
        foreach (var placement in placements)
        {
            edits.Add(new RemoveEventPlacementEdit(mapId, placement.Key));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds a map edit that changes who gets a copy of the map.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="rule">The copy rule.</param>
    /// <returns>The map edit.</returns>
    public static WorkspaceEdit SetMapCopy(MapId mapId, MapCopyRule rule) => new SetMapCopyEdit(mapId, rule);

    /// <summary>Builds a map edit that changes the header fields of a map.</summary>
    /// <param name="definition">The updated map definition.</param>
    /// <returns>The map edit.</returns>
    public static WorkspaceEdit SetMap(MapDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new SetMapEdit(definition.Id, definition);
    }

    /// <summary>Reads the authored attribute of a tile from the draft map.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <returns>The attribute, or <see langword="null"/> when the tile has none.</returns>
    public static TileAttribute? ReadAttribute(MapContent map, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(map);

        var coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out var chunk))
        {
            return null;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(position), out var attribute) ? attribute : null;
    }

    /// <summary>Reads a tile value from the draft map.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer to read.</param>
    /// <returns>The tile, or <see langword="null"/> when the layer has no cell there.</returns>
    public static MapTile? ReadTile(MapContent map, TilePosition position, MapTileLayer layer)
    {
        ArgumentNullException.ThrowIfNull(map);

        var coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out var chunk))
        {
            return null;
        }

        var tiles = layer == MapTileLayer.Ground ? chunk.Ground : chunk.Fringe;
        return tiles.IsEmpty ? null : tiles[TileGeometry.LocalIndex(position)];
    }

    /// <summary>Finds the NPC placement authored on a tile.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <param name="position">The tile to look up.</param>
    /// <returns>The placement, or <see langword="null"/> when the tile hosts none.</returns>
    public static NpcPlacement? FindNpc(MapDefinition definition, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(definition);

        foreach (var placement in definition.Npcs)
        {
            if (placement.Position == position)
            {
                return placement;
            }
        }

        return null;
    }

    /// <summary>Finds the spawn point authored on a tile.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <param name="position">The tile to look up.</param>
    /// <returns>The first spawn on the tile, or <see langword="null"/> when none is authored there.</returns>
    public static SpawnPoint? FindSpawn(MapDefinition definition, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(definition);

        foreach (var spawn in definition.Spawns)
        {
            if (spawn.Position == position)
            {
                return spawn;
            }
        }

        return null;
    }

    /// <summary>Finds the warp that starts on a tile.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <param name="position">The tile to look up.</param>
    /// <returns>The warp, or <see langword="null"/> when none starts there.</returns>
    public static WarpEdge? FindWarp(MapDefinition definition, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(definition);

        foreach (var warp in definition.Warps)
        {
            if (warp.From == position)
            {
                return warp;
            }
        }

        return null;
    }

    private static MapPaintResult PaintCore(
        MapContent map,
        IReadOnlyList<TilesetDefinition> tilesets,
        MapTileLayer layer,
        IReadOnlyList<TilePosition> positions,
        int slot,
        MapTile? plain,
        AutotilePattern? pattern,
        ImmutableArray<WorkspaceEdit>.Builder edits
    )
    {
        var definition = map.Definition;
        var targets = new HashSet<TilePosition>(positions);
        var planned = new Dictionary<TilePosition, MapTile>();

        // Cells of an autotile this paint replaces are re-resolved around the painted cells.
        var overwritten = new Dictionary<(Guid Tileset, string Rule, int Slot), OverwrittenRule>();
        foreach (var position in positions)
        {
            if (FindRuleForTile(map, tilesets, position, layer) is not { } old)
            {
                continue;
            }

            if (
                pattern is not null
                && old.Tileset.Id == pattern.Tileset.Id
                && string.Equals(old.Rule.Name, pattern.Rule.Name, StringComparison.Ordinal)
                && old.Slot == slot
            )
            {
                continue;
            }

            var key = (old.Tileset.Id.Value, old.Rule.Name, old.Slot);
            if (!overwritten.TryGetValue(key, out var group))
            {
                overwritten[key] = group = new OverwrittenRule(old, []);
            }

            group.Positions.Add(position);
        }

        foreach (
            var entry in overwritten
                .OrderBy(static pair => pair.Key.Tileset)
                .ThenBy(static pair => pair.Key.Rule, StringComparer.Ordinal)
                .ThenBy(static pair => pair.Key.Slot)
        )
        {
            var old = entry.Value.Match;
            if (BuildPattern(old.Tileset, old.Rule) is not { } oldPattern)
            {
                continue;
            }

            var affected = new HashSet<TilePosition>();
            foreach (var removed in entry.Value.Positions)
            {
                foreach (var (dx, dy) in NeighborOffsets)
                {
                    var neighbour = new TilePosition(removed.X + dx, removed.Y + dy);
                    if (
                        !targets.Contains(neighbour)
                        && definition.Contains(neighbour)
                        && IsRuleMember(map, neighbour, layer, oldPattern, old.Slot)
                    )
                    {
                        affected.Add(neighbour);
                    }
                }
            }

            foreach (var position in OrderByRow(affected))
            {
                var mask = AutotileRules.NeighborMask(
                    (dx, dy) =>
                    {
                        var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                        return neighbour != position
                            && !targets.Contains(neighbour)
                            && definition.Contains(neighbour)
                            && IsRuleMember(map, neighbour, layer, oldPattern, old.Slot);
                    }
                );
                if (ResolvePattern(oldPattern, mask, out var problem) is not { } resolved)
                {
                    return new MapPaintResult([], problem);
                }

                planned[position] = new MapTile(
                    checked((ushort)old.Slot),
                    checked((ushort)resolved.SourceX),
                    checked((ushort)resolved.SourceY),
                    TileFlags.Autotile
                );
            }
        }

        if (pattern is null)
        {
            foreach (var position in positions)
            {
                planned[position] = plain!.Value;
            }
        }
        else
        {
            var affected = new HashSet<TilePosition>(targets);
            foreach (var position in positions)
            {
                foreach (var (dx, dy) in NeighborOffsets)
                {
                    var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                    if (
                        !targets.Contains(neighbour)
                        && definition.Contains(neighbour)
                        && IsRuleMember(map, neighbour, layer, pattern, slot)
                    )
                    {
                        affected.Add(neighbour);
                    }
                }
            }

            bool IsTargetMember(TilePosition position) =>
                targets.Contains(position)
                || (definition.Contains(position) && IsRuleMember(map, position, layer, pattern, slot));

            foreach (var position in OrderByRow(affected))
            {
                var mask = AutotileRules.NeighborMask(
                    (dx, dy) =>
                    {
                        var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                        return neighbour != position && IsTargetMember(neighbour);
                    }
                );
                if (ResolvePattern(pattern, mask, out var problem) is not { } resolved)
                {
                    return new MapPaintResult([], problem);
                }

                planned[position] = new MapTile(
                    checked((ushort)slot),
                    checked((ushort)resolved.SourceX),
                    checked((ushort)resolved.SourceY),
                    TileFlags.Autotile
                );
            }
        }

        foreach (var position in OrderByRow(planned.Keys))
        {
            edits.Add(Paint(definition.Id, position, layer, planned[position]));
        }

        return new MapPaintResult(edits.ToImmutable());
    }

    private static (TilesetDefinition Tileset, AutotileDefinition Rule)? ResolveRule(
        IReadOnlyList<TilesetDefinition> tilesets,
        MapPaint paint
    )
    {
        if (paint.Autotile is { } rule && paint.Tileset is { } tileset)
        {
            return (tileset, rule);
        }

        if ((paint.Flags & TileFlags.Autotile) == 0)
        {
            return null;
        }

        foreach (var candidate in tilesets)
        {
            if (candidate.Texture != paint.Asset)
            {
                continue;
            }

            foreach (var autotile in candidate.Autotiles)
            {
                if (ContainsSourceCell(candidate, autotile, paint.SourceX, paint.SourceY))
                {
                    return (candidate, autotile);
                }
            }
        }

        return null;
    }

    private static AutotilePattern? BuildPattern(TilesetDefinition tileset, AutotileDefinition rule)
    {
        var tiles = new Dictionary<int, TilesetTile>();
        foreach (var tile in tileset.Tiles)
        {
            tiles.TryAdd(tile.Index, tile);
        }

        var cells = new HashSet<(int X, int Y)>();
        foreach (var index in rule.Tiles)
        {
            if (tiles.TryGetValue(index, out var tile))
            {
                cells.Add((tile.SourceX, tile.SourceY));
            }
        }

        return cells.Count == 0 ? null : new AutotilePattern(tileset, rule, tiles, cells);
    }

    private static AutotileMatch? FindRuleForTile(
        MapContent map,
        IReadOnlyList<TilesetDefinition> tilesets,
        TilePosition position,
        MapTileLayer layer
    )
    {
        if (
            ReadTile(map, position, layer) is not { } tile
            || (tile.Flags & TileFlags.Autotile) == 0
            || tile.AssetIndex >= map.Definition.AssetPalette.Length
        )
        {
            return null;
        }

        var asset = map.Definition.AssetPalette[tile.AssetIndex];
        foreach (var tileset in tilesets)
        {
            if (tileset.Texture != asset)
            {
                continue;
            }

            foreach (var rule in tileset.Autotiles)
            {
                if (ContainsSourceCell(tileset, rule, tile.SourceX, tile.SourceY))
                {
                    return new AutotileMatch(tileset, rule, tile.AssetIndex);
                }
            }
        }

        return null;
    }

    private static bool IsRuleMember(
        MapContent map,
        TilePosition position,
        MapTileLayer layer,
        AutotilePattern pattern,
        int slot
    )
    {
        if (!map.Definition.Contains(position) || ReadTile(map, position, layer) is not { } tile)
        {
            return false;
        }

        return tile.AssetIndex == slot
            && (tile.Flags & TileFlags.Autotile) != 0
            && pattern.Cells.Contains((tile.SourceX, tile.SourceY));
    }

    private static TilesetTile? ResolvePattern(AutotilePattern pattern, byte mask, out MapPaintProblem? problem)
    {
        int index;
        try
        {
            index = pattern.Rule.ResolveTileIndex(mask);
        }
        catch (InvalidOperationException exception)
        {
            problem = new MapPaintProblem("content.map.autotile-invalid", exception.Message);
            return null;
        }

        if (pattern.Tiles.TryGetValue(index, out var tile))
        {
            problem = null;
            return tile;
        }

        problem = new MapPaintProblem(
            "content.map.autotile-missing-tile",
            FormattableString.Invariant(
                $"Autotile '{pattern.Rule.Name}' references tileset tile index {index}, which the tileset does not define."
            )
        );
        return null;
    }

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

    private static List<TilePosition> OrderByRow(IEnumerable<TilePosition> positions)
    {
        var ordered = positions is ICollection<TilePosition> { Count: > 0 } collection
            ? new List<TilePosition>(collection)
            : [.. positions];
        ordered.Sort(
            static (left, right) =>
            {
                var result = left.Y.CompareTo(right.Y);
                return result != 0 ? result : left.X.CompareTo(right.X);
            }
        );
        return ordered;
    }

    private static TileAttribute? WithoutSpawn(TileAttribute attribute)
    {
        var stripped = attribute with { Spawn = null };
        return stripped.IsEmpty ? null : stripped;
    }

    private sealed record AutotilePattern(
        TilesetDefinition Tileset,
        AutotileDefinition Rule,
        Dictionary<int, TilesetTile> Tiles,
        HashSet<(int X, int Y)> Cells
    );

    private sealed record AutotileMatch(TilesetDefinition Tileset, AutotileDefinition Rule, int Slot);

    private sealed record OverwrittenRule(AutotileMatch Match, HashSet<TilePosition> Positions);
}
