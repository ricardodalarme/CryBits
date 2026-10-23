using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Spatial rules: map bounds, chunk coverage, spawn and warp placement, and tile attribute payloads.
/// </summary>
/// <remarks>
/// A map with no usable bounds cannot be checked further, so it reports
/// <see cref="ValidationCodes.EmptyBounds"/> and skips the remaining spatial rules. Every other map is
/// checked against its own bounds and against the collision mask of the chunk that holds a tile, when
/// that chunk is present.
/// </remarks>
internal static class SpatialRules
{
    /// <summary>Runs the spatial rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateClassStart(context, definition);
        }

        foreach (var map in context.Maps.All)
        {
            ValidateMap(context, map);
        }
    }

    private static void ValidateClassStart(ValidationContext context, ClassDefinition definition)
    {
        if (!context.TryGetMap(definition.StartMap, out var map) || map.Definition.Bounds.IsEmpty)
        {
            return;
        }

        if (!map.Definition.Bounds.Contains(definition.StartPosition))
        {
            context.Error(
                ValidationCodes.OutOfBounds,
                FormattableString.Invariant(
                    $"The class start tile {definition.StartPosition} is outside the bounds of its starting map."),
                ValidationSources.Definition("class", definition.Id.Value));
        }
    }

    private static void ValidateMap(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var bounds = definition.Bounds;

        if (bounds.IsEmpty)
        {
            context.Error(
                ValidationCodes.EmptyBounds,
                FormattableString.Invariant(
                    $"The map bounds must have a positive width and height, but they are {bounds.Width}x{bounds.Height}."),
                ValidationSources.Map(definition.Id));
            return;
        }

        var hasChunkRange = TryGetChunkRange(bounds, out var minChunk, out var maxChunk);

        ValidateChunks(context, map, hasChunkRange, minChunk, maxChunk);
        ValidateSpawns(context, map);
        ValidateNpcPlacements(context, map);
        ValidateWarps(context, map);
        ValidateAttributes(context, map);
    }

    private static void ValidateChunks(
        ValidationContext context,
        MapContent map,
        bool hasChunkRange,
        ChunkCoord minChunk,
        ChunkCoord maxChunk)
    {
        var seen = new HashSet<ChunkCoord>();

        foreach (var entry in map.Definition.Chunks.All)
        {
            if (seen.Add(entry.Coord))
            {
                ValidateChunk(context, map.Definition.Id, entry.Coord, hasChunkRange, minChunk, maxChunk);
            }
        }

        foreach (var coord in GetSortedChunkCoordinates(map))
        {
            if (seen.Add(coord))
            {
                ValidateChunk(context, map.Definition.Id, coord, hasChunkRange, minChunk, maxChunk);
            }
        }
    }

    private static void ValidateChunk(
        ValidationContext context,
        CryBits.Core.Ids.MapId mapId,
        ChunkCoord coord,
        bool hasChunkRange,
        ChunkCoord minChunk,
        ChunkCoord maxChunk)
    {
        if (!hasChunkRange)
        {
            return;
        }

        if (coord.X < minChunk.X || coord.X > maxChunk.X || coord.Y < minChunk.Y || coord.Y > maxChunk.Y)
        {
            context.Error(
                ValidationCodes.InvalidChunk,
                FormattableString.Invariant(
                    $"The chunk {coord.X},{coord.Y} is outside the map chunk bounds {minChunk.X},{minChunk.Y} through {maxChunk.X},{maxChunk.Y}."),
                ValidationSources.Chunk(mapId, coord));
        }
    }

    private static void ValidateSpawns(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        foreach (var spawn in definition.Spawns)
        {
            var source = ValidationSources.Spawn(definition.Id, spawn.Id);

            if (!definition.Bounds.Contains(spawn.Position))
            {
                context.Error(
                    ValidationCodes.OutOfBounds,
                    FormattableString.Invariant($"The spawn tile {spawn.Position} is outside the map bounds."),
                    source);
                continue;
            }

            if (IsBlocked(map, spawn.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant($"The spawn tile {spawn.Position} is blocked."),
                    source);
            }
        }
    }

    private static void ValidateNpcPlacements(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        foreach (var placement in definition.Npcs)
        {
            var source = ValidationSources.NpcPlacement(definition.Id, placement.Position);

            if (!definition.Bounds.Contains(placement.Position))
            {
                context.Error(
                    ValidationCodes.OutOfBounds,
                    FormattableString.Invariant($"The NPC placement tile {placement.Position} is outside the map bounds."),
                    source);
                continue;
            }

            if (IsBlocked(map, placement.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant($"The NPC placement tile {placement.Position} is blocked."),
                    source);
            }
        }
    }

    private static void ValidateWarps(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        foreach (var warp in definition.Warps)
        {
            var source = ValidationSources.Warp(definition.Id, warp.From);

            if (!definition.Bounds.Contains(warp.From))
            {
                context.Error(
                    ValidationCodes.OutOfBounds,
                    FormattableString.Invariant($"The warp source tile {warp.From} is outside the map bounds."),
                    source);
            }

            if (!context.TryGetMap(warp.Target.Map, out var target) || target.Definition.Bounds.IsEmpty)
            {
                continue;
            }

            if (!target.Definition.Bounds.Contains(warp.Target.Position))
            {
                context.Error(
                    ValidationCodes.OutOfBounds,
                    FormattableString.Invariant(
                        $"The warp destination tile {warp.Target.Position} is outside the target map bounds."),
                    source);
                continue;
            }

            if (IsBlocked(target, warp.Target.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant(
                        $"The warp destination tile {warp.Target.Position} is blocked on the target map."),
                    source);
            }
        }
    }

    private static void ValidateAttributes(ValidationContext context, MapContent map)
    {
        var mapId = map.Definition.Id;

        foreach (var coord in GetSortedChunkCoordinates(map))
        {
            var chunk = map.Chunks[coord];
            foreach (var pair in chunk.SortedAttributes)
            {
                var source = ValidationSources.Chunk(mapId, coord);

                if ((uint)pair.Key >= TileGeometry.TilesPerChunk)
                {
                    context.Error(
                        ValidationCodes.InvalidAttribute,
                        FormattableString.Invariant(
                            $"The tile attribute key {pair.Key} is outside the 0 through {TileGeometry.TilesPerChunk - 1} range."),
                        source);
                    continue;
                }

                if (pair.Value.Spawn is not { } spawn || !TryGetGlobalTile(coord, pair.Key, out var tile))
                {
                    continue;
                }

                if (spawn.Position != tile)
                {
                    context.Error(
                        ValidationCodes.InvalidAttribute,
                        FormattableString.Invariant(
                            $"The attribute spawn mirror points at {spawn.Position} but the tile it is authored on is {tile}."),
                        source);
                }
            }
        }
    }

    /// <summary>Determines whether a tile blocks movement, reading the collision mask and attribute marker.</summary>
    private static bool IsBlocked(MapContent map, TilePosition position)
    {
        if (!map.TryGetChunk(ChunkCoord.FromTile(position), out var chunk))
        {
            return false;
        }

        var localX = TileGeometry.LocalX(position);
        var localY = TileGeometry.LocalY(position);

        if (chunk.Collision.IsBlocked(localX, localY))
        {
            return true;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(localX, localY), out var attribute)
            && attribute.Blocked;
    }

    /// <summary>Computes the inclusive chunk range covered by a tile rectangle.</summary>
    private static bool TryGetChunkRange(
        TileRect bounds,
        out ChunkCoord min,
        out ChunkCoord max)
    {
        min = default;
        max = default;

        if (bounds.IsEmpty)
        {
            return false;
        }

        // The exclusive edge is computed in 64-bit arithmetic so an extreme rectangle cannot throw.
        var rightEdge = (long)bounds.X + bounds.Width - 1;
        var bottomEdge = (long)bounds.Y + bounds.Height - 1;

        if (rightEdge > int.MaxValue || bottomEdge > int.MaxValue)
        {
            return false;
        }

        min = ChunkCoord.FromTile(new TilePosition(bounds.X, bounds.Y));
        max = ChunkCoord.FromTile(new TilePosition((int)rightEdge, (int)bottomEdge));
        return true;
    }

    /// <summary>Returns the payload coordinates of a map in deterministic ascending order.</summary>
    private static List<ChunkCoord> GetSortedChunkCoordinates(MapContent map)
    {
        var coords = new List<ChunkCoord>(map.Chunks.Count);
        foreach (var pair in map.Chunks)
        {
            coords.Add(pair.Key);
        }

        coords.Sort(static (left, right) => left.X != right.X
            ? left.X.CompareTo(right.X)
            : left.Y.CompareTo(right.Y));

        return coords;
    }

    /// <summary>Converts a chunk-local index to its global tile without overflowing.</summary>
    private static bool TryGetGlobalTile(ChunkCoord coord, int localIndex, out TilePosition position)
    {
        var localX = localIndex % TileGeometry.ChunkSizeInTiles;
        var localY = localIndex / TileGeometry.ChunkSizeInTiles;
        var x = ((long)coord.X * TileGeometry.ChunkSizeInTiles) + localX;
        var y = ((long)coord.Y * TileGeometry.ChunkSizeInTiles) + localY;

        if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
        {
            position = default;
            return false;
        }

        position = new TilePosition((int)x, (int)y);
        return true;
    }
}
