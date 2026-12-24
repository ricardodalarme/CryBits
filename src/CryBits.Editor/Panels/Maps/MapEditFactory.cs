using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Maps;

/// <summary>
/// Builds the typed workspace edits a map tool stages.
/// </summary>
/// <remarks>
/// <para>
/// Every helper returns immutable <see cref="WorkspaceEdit"/> values; nothing here touches a catalog,
/// a session, or a view. That keeps the edit shapes testable in isolation and lets the module decide
/// when a gesture is one edit or a small sequence.
/// </para>
/// <para>
/// Spawns, NPC placements, and warps are authored arrays in <see cref="MapDefinition"/>, while the
/// per-tile <see cref="TileAttribute"/> mirror is what the runtime reads. The helpers therefore emit
/// both halves together, using the same mirror values the content compiler materializes. Authoring a
/// spawn without its mirror would be dead UI state that validation immediately rejects.
/// </para>
/// </remarks>
public static class MapEditFactory
{
    /// <summary>The index-0 default cell: palette slot 0, source 0,0, and no flags.</summary>
    /// <remarks>
    /// The content model has no per-cell "absent" value: a complete layer addresses every cell and the
    /// palette entry decides whether a cell draws. This value is the canonical fully-default cell, not
    /// the erasure result: <see cref="Erase"/> resolves the first <see cref="AssetId.Empty"/> slot and
    /// may therefore target a different palette index. A map must reserve an empty palette slot for an
    /// erased cell to be invisible.
    /// </remarks>
    public static readonly MapTile EmptyTile = new(0, 0, 0, TileFlags.None);

    /// <summary>Builds a tile assignment on the layer that owns a global tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer slot to edit.</param>
    /// <param name="tile">The tile value to store.</param>
    /// <returns>The typed tile edit.</returns>
    public static WorkspaceEdit Paint(
        MapId mapId,
        TilePosition position,
        MapTileLayer layer,
        MapTile tile) =>
        new SetTileEdit(
            mapId,
            TileGeometry.ChunkOf(position),
            layer,
            TileGeometry.LocalIndex(position),
            tile);

    /// <summary>Builds a tile erasure on the layer that owns a global tile.</summary>
    /// <param name="definition">The map whose palette decides the empty tile.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer slot to clear.</param>
    /// <returns>
    /// The typed tile edit that stores the empty tile, or <see langword="null"/> when the palette has
    /// no <see cref="AssetId.Empty"/> slot to clear into.
    /// </returns>
    /// <remarks>
    /// An erasure writes the default tile through the first empty palette slot. Without such a slot the
    /// default tile would draw a real asset, so the edit is refused instead of silently painting
    /// palette slot zero over the cell.
    /// </remarks>
    public static WorkspaceEdit? Erase(
        MapDefinition definition,
        TilePosition position,
        MapTileLayer layer)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (FindEmptyPaletteIndex(definition) is not { } emptyIndex)
        {
            return null;
        }

        return Paint(
            definition.Id,
            position,
            layer,
            new MapTile(checked((ushort)emptyIndex), 0, 0, TileFlags.None));
    }

    /// <summary>Finds the palette slot an erasure should use.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <returns>
    /// The first <see cref="AssetId.Empty"/> slot, or <see langword="null"/> when the palette has none.
    /// </returns>
    public static int? FindEmptyPaletteIndex(MapDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        ImmutableArray<AssetId> palette = definition.AssetPalette;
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
        new SetCollisionEdit(
            mapId,
            TileGeometry.ChunkOf(position),
            TileGeometry.LocalIndex(position),
            blocked);

    /// <summary>Builds a sparse attribute edit on one tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="attribute">The attribute to store, or <see langword="null"/> to remove it.</param>
    /// <returns>The typed attribute edit.</returns>
    public static WorkspaceEdit SetAttribute(
        MapId mapId,
        TilePosition position,
        TileAttribute? attribute) =>
        new SetTileAttributeEdit(
            mapId,
            TileGeometry.ChunkOf(position),
            TileGeometry.LocalIndex(position),
            attribute);

    /// <summary>Builds the edits that add a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to add.</param>
    /// <returns>The spawn edit followed by the attribute edit that mirrors it.</returns>
    public static ImmutableArray<WorkspaceEdit> AddSpawn(MapContent map, SpawnPoint spawn)
    {
        ArgumentNullException.ThrowIfNull(map);

        TileAttribute attribute = ReadAttribute(map, spawn.Position) ?? TileAttribute.Empty;
        return
        [
            new AddSpawnEdit(map.Definition.Id, spawn),
            SetAttribute(map.Definition.Id, spawn.Position, attribute with { Spawn = spawn }),
        ];
    }

    /// <summary>Builds the edits that remove a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to remove.</param>
    /// <returns>The spawn removal followed by the attribute edit that clears the mirror.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveSpawn(MapContent map, SpawnPoint spawn)
    {
        ArgumentNullException.ThrowIfNull(map);

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveSpawnEdit(map.Definition.Id, spawn.Id));

        TileAttribute? attribute = ReadAttribute(map, spawn.Position);
        if (attribute is not null && attribute.Spawn == spawn)
        {
            edits.Add(SetAttribute(
                map.Definition.Id,
                spawn.Position,
                WithoutSpawn(attribute)));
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

        TileAttribute attribute = ReadAttribute(map, placement.Position) ?? TileAttribute.Empty;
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

        TileAttribute? attribute = ReadAttribute(map, placement.Position);
        if (attribute?.Spawn is { Kind: SpawnKind.Npc } mirror && mirror.Position == placement.Position)
        {
            edits.Add(SetAttribute(
                map.Definition.Id,
                placement.Position,
                WithoutSpawn(attribute)));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that move an NPC placement to another tile.</summary>
    /// <param name="map">The current draft the mirrors are merged into.</param>
    /// <param name="from">The tile that currently hosts the placement.</param>
    /// <param name="to">The new tile.</param>
    /// <returns>The removal edits followed by the addition edits.</returns>
    public static ImmutableArray<WorkspaceEdit> MoveNpc(
        MapContent map,
        TilePosition from,
        TilePosition to)
    {
        ArgumentNullException.ThrowIfNull(map);

        if (from == to)
        {
            return [];
        }

        NpcPlacement? placement = FindNpc(map.Definition, from);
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

        TileAttribute attribute = ReadAttribute(map, warp.From) ?? TileAttribute.Empty;
        return
        [
            new AddWarpEdit(map.Definition.Id, warp),
            SetAttribute(map.Definition.Id, warp.From, attribute with { Warp = warp.Target }),
        ];
    }

    /// <summary>Builds the edits that remove the warp edge that starts on a tile.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="from">The tile that triggers the warp.</param>
    /// <returns>The warp removal followed by the attribute edit that clears the mirror.</returns>
    public static ImmutableArray<WorkspaceEdit> RemoveWarp(MapContent map, TilePosition from)
    {
        ArgumentNullException.ThrowIfNull(map);

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveWarpEdit(map.Definition.Id, from));

        TileAttribute? attribute = ReadAttribute(map, from);
        if (attribute?.Warp is not null)
        {
            edits.Add(SetAttribute(
                map.Definition.Id,
                from,
                attribute with { Warp = null }));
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
        foreach (SpawnPoint spawn in definition.Spawns)
        {
            if (spawn.Id >= next)
            {
                next = spawn.Id + 1;
            }
        }

        return next;
    }

    /// <summary>Reads the authored attribute of a tile from the draft.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <returns>The attribute, or <see langword="null"/> when the tile has none.</returns>
    public static TileAttribute? ReadAttribute(MapContent map, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(map);

        ChunkCoord coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out MapChunk? chunk))
        {
            return null;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(position), out TileAttribute? attribute)
            ? attribute
            : null;
    }

    /// <summary>Finds the NPC placement authored on a tile.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <param name="position">The tile to look up.</param>
    /// <returns>The placement, or <see langword="null"/> when the tile hosts none.</returns>
    public static NpcPlacement? FindNpc(MapDefinition definition, TilePosition position)
    {
        ArgumentNullException.ThrowIfNull(definition);

        foreach (NpcPlacement placement in definition.Npcs)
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

        foreach (SpawnPoint spawn in definition.Spawns)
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

        foreach (WarpEdge warp in definition.Warps)
        {
            if (warp.From == position)
            {
                return warp;
            }
        }

        return null;
    }

    /// <summary>Removes the spawn mirror while preserving the rest of the payload.</summary>
    /// <param name="attribute">The attribute to strip.</param>
    /// <returns>The stripped attribute, or <see langword="null"/> when nothing remains.</returns>
    private static TileAttribute? WithoutSpawn(TileAttribute attribute)
    {
        TileAttribute stripped = attribute with { Spawn = null };
        return stripped.IsEmpty ? null : stripped;
    }
}
