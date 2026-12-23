using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>Builds the typed workspace edits for map tools.</summary>
/// <remarks>
/// Spawns, NPC placements, and warps are authored arrays in the map definition, while a per-tile
/// <see cref="TileAttribute"/> mirror is what the runtime reads. These helpers emit both halves and
/// mirror the values the content compiler materializes, so tool edits and editor edits agree.
/// </remarks>
internal static class MapToolEdits
{
    /// <summary>Builds a tile assignment using the chunk and local index of a global tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer slot to edit.</param>
    /// <param name="value">The tile value to store.</param>
    /// <returns>The typed tile edit.</returns>
    internal static WorkspaceEdit Paint(
        MapId mapId,
        TilePosition position,
        MapTileLayer layer,
        MapTile value) =>
        new SetTileEdit(
            mapId,
            TileGeometry.ChunkOf(position),
            layer,
            TileGeometry.LocalIndex(position),
            value);

    /// <summary>Builds a sparse attribute edit on one tile.</summary>
    /// <param name="mapId">The owning map identity.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="attribute">The attribute to store, or <see langword="null"/> to remove it.</param>
    /// <returns>The typed attribute edit.</returns>
    internal static WorkspaceEdit SetAttribute(MapId mapId, TilePosition position, TileAttribute? attribute) =>
        new SetTileAttributeEdit(
            mapId,
            TileGeometry.ChunkOf(position),
            TileGeometry.LocalIndex(position),
            attribute);

    /// <summary>Reads the authored attribute of a tile from the current draft map.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <returns>The attribute, or <see langword="null"/> when the tile has none.</returns>
    internal static TileAttribute? ReadAttribute(MapContent map, TilePosition position)
    {
        var coord = TileGeometry.ChunkOf(position);
        if (!map.TryGetChunk(coord, out var chunk))
        {
            return null;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(position), out var attribute)
            ? attribute
            : null;
    }

    /// <summary>Reads a tile value from the current draft map.</summary>
    /// <param name="map">The draft map.</param>
    /// <param name="position">The global tile position.</param>
    /// <param name="layer">The layer to read.</param>
    /// <returns>The tile, or <see langword="null"/> when the layer has no cell there.</returns>
    internal static MapTile? ReadTile(MapContent map, TilePosition position, MapTileLayer layer)
    {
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
    internal static NpcPlacement? FindNpc(MapDefinition definition, TilePosition position)
    {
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
    internal static SpawnPoint? FindSpawn(MapDefinition definition, TilePosition position)
    {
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
    internal static WarpEdge? FindWarp(MapDefinition definition, TilePosition position)
    {
        foreach (var warp in definition.Warps)
        {
            if (warp.From == position)
            {
                return warp;
            }
        }

        return null;
    }

    /// <summary>Returns the next free map-local spawn identifier.</summary>
    /// <param name="definition">The map to inspect.</param>
    /// <returns>The smallest identifier greater than every authored identifier, or zero.</returns>
    internal static int NextSpawnId(MapDefinition definition)
    {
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

    /// <summary>Builds the edits that add a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to add.</param>
    /// <returns>The spawn edit followed by the attribute edit that mirrors it.</returns>
    internal static ImmutableArray<WorkspaceEdit> AddSpawn(MapContent map, SpawnPoint spawn)
    {
        var attribute = ReadAttribute(map, spawn.Position) ?? TileAttribute.Empty;
        return
        [
            new AddSpawnEdit(map.Definition.Id, spawn),
            SetAttribute(map.Definition.Id, spawn.Position, attribute with { Spawn = spawn }),
        ];
    }

    /// <summary>Builds the edits that add an NPC placement and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="placement">The placement to add.</param>
    /// <returns>The placement edit followed by the attribute edit that mirrors it.</returns>
    internal static ImmutableArray<WorkspaceEdit> AddNpc(MapContent map, NpcPlacement placement)
    {
        var attribute = ReadAttribute(map, placement.Position) ?? TileAttribute.Empty;
        var mirror = new SpawnPoint(0, placement.Position, Direction.Down, SpawnKind.Npc);
        return
        [
            new AddNpcPlacementEdit(map.Definition.Id, placement),
            SetAttribute(map.Definition.Id, placement.Position, attribute with { Spawn = mirror }),
        ];
    }

    /// <summary>Builds the edits that add a warp edge and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="warp">The warp edge to add.</param>
    /// <returns>The warp edit followed by the attribute edit that mirrors it.</returns>
    internal static ImmutableArray<WorkspaceEdit> AddWarp(MapContent map, WarpEdge warp)
    {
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
    internal static ImmutableArray<WorkspaceEdit> RemoveWarp(MapContent map, TilePosition from)
    {
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveWarpEdit(map.Definition.Id, from));
        var attribute = ReadAttribute(map, from);
        if (attribute?.Warp is not null)
        {
            edits.Add(SetAttribute(map.Definition.Id, from, attribute with { Warp = null }));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that remove an NPC placement and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="placement">The placement to remove.</param>
    /// <returns>The removal followed by the attribute edit that clears the mirror.</returns>
    internal static ImmutableArray<WorkspaceEdit> RemoveNpc(MapContent map, NpcPlacement placement)
    {
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveNpcPlacementEdit(map.Definition.Id, placement.Position));
        var attribute = ReadAttribute(map, placement.Position);
        if (attribute?.Spawn is { Kind: SpawnKind.Npc } mirror && mirror.Position == placement.Position)
        {
            var stripped = attribute with { Spawn = null };
            edits.Add(SetAttribute(map.Definition.Id, placement.Position, stripped.IsEmpty ? null : stripped));
        }

        return edits.ToImmutable();
    }

    /// <summary>Builds the edits that remove a named spawn and its tile mirror.</summary>
    /// <param name="map">The current draft the mirror is merged into.</param>
    /// <param name="spawn">The spawn point to remove.</param>
    /// <returns>The removal followed by the attribute edit that clears the mirror.</returns>
    internal static ImmutableArray<WorkspaceEdit> RemoveSpawn(MapContent map, SpawnPoint spawn)
    {
        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>(2);
        edits.Add(new RemoveSpawnEdit(map.Definition.Id, spawn.Id));
        var attribute = ReadAttribute(map, spawn.Position);
        if (attribute?.Spawn == spawn)
        {
            var stripped = attribute with { Spawn = null };
            edits.Add(SetAttribute(map.Definition.Id, spawn.Position, stripped.IsEmpty ? null : stripped));
        }

        return edits.ToImmutable();
    }
}
