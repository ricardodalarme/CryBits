using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Spatial rules: map bounds, chunk coverage, spawn and warp placement, and tile attribute payloads.
/// </summary>
/// <remarks>
/// A map with no usable bounds cannot be checked further, so it reports
/// <see cref="ValidationCodes.EmptyBounds"/> and skips the remaining spatial rules. Bounds whose
/// exclusive edge leaves the 32-bit tile range report <see cref="ValidationCodes.InvalidBounds"/>
/// instead of silently disabling the chunk-bounds check. Every other map is checked against its own
/// bounds and against the collision mask of the chunk that holds a tile, when that chunk is present.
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

        var source = ValidationSources.Definition("class", definition.Id.Value);

        if (!map.Definition.Copy.IsShared)
        {
            context.Error(
                ValidationCodes.StartOnCopiedMap,
                "The class starts on a map that each party or player gets a copy of. Start on a shared map and lead into the copy with a warp.",
                source
            );
        }

        if (!map.Definition.Bounds.Contains(definition.StartPosition))
        {
            context.Error(
                ValidationCodes.OutOfBounds,
                FormattableString.Invariant(
                    $"The class start tile {definition.StartPosition} is outside the bounds of its starting map."
                ),
                source
            );
            return;
        }

        if (IsBlocked(map, definition.StartPosition))
        {
            context.Error(
                ValidationCodes.BlockedTile,
                FormattableString.Invariant(
                    $"The class start tile {definition.StartPosition} is blocked on its starting map."
                ),
                source
            );
        }
    }

    private static void ValidateMap(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var source = ValidationSources.Map(definition.Id);

        if (!map.TryValidateManifest(out var manifestError))
        {
            context.Error(ValidationCodes.InvalidManifest, manifestError, source);
        }

        var bounds = definition.Bounds;

        if (bounds.IsEmpty)
        {
            context.Error(
                ValidationCodes.EmptyBounds,
                FormattableString.Invariant(
                    $"The map bounds must have a positive width and height, but they are {bounds.Width}x{bounds.Height}."
                ),
                source
            );
            return;
        }

        var hasChunkRange = TryGetChunkRange(bounds, out var minChunk, out var maxChunk);

        if (!hasChunkRange)
        {
            context.Error(
                ValidationCodes.InvalidBounds,
                FormattableString.Invariant(
                    $"The map bounds {bounds.X},{bounds.Y} {bounds.Width}x{bounds.Height} extend past the 32-bit chunk grid, so the chunk bounds cannot be checked."
                ),
                source
            );
        }

        ValidateRanges(context, definition, source);
        ValidateChunks(context, map, hasChunkRange, minChunk, maxChunk);
        ValidateSpawns(context, map);
        ValidateNpcPlacements(context, map);
        ValidateWarps(context, map);
        ValidateRespawn(context, map);
        ValidateAreas(context, map);
        ValidateAttributes(context, map);
        ValidateFloors(context, map);
        ValidateMirrors(context, map);
    }

    // Warnings, not errors: a map is painted tile by tile, and half a bridge still plays.
    private static void ValidateFloors(ValidationContext context, MapContent map)
    {
        var bridges = new HashSet<TilePosition>();
        var stairs = new HashSet<TilePosition>();
        foreach (var chunk in map.Chunks.Values)
        {
            var origin = chunk.Coord.ToTileRect();
            foreach (var (index, attribute) in chunk.SortedAttributes)
            {
                var tile = new TilePosition(
                    origin.X + (index % ChunkCoord.SizeInTiles),
                    origin.Y + (index / ChunkCoord.SizeInTiles)
                );
                if (attribute.Stairs)
                {
                    stairs.Add(tile);
                }
                else if (attribute.Bridge)
                {
                    bridges.Add(tile);
                }
            }
        }

        if (bridges.Count == 0 && stairs.Count == 0)
        {
            return;
        }

        var source = ValidationSources.Map(map.Definition.Id);
        foreach (var tile in stairs.OrderBy(static tile => tile.Y).ThenBy(static tile => tile.X))
        {
            if (!Around(tile).Any(bridges.Contains))
            {
                context.Warning(
                    ValidationCodes.StairsToNowhere,
                    FormattableString.Invariant(
                        $"The stairs at {tile.X},{tile.Y} touch no bridge tile, so they lead nowhere."
                    ),
                    source
                );
            }
        }

        // One warning for each bridge, at its first tile.
        var reached = new HashSet<TilePosition>();
        foreach (var start in bridges.OrderBy(static tile => tile.Y).ThenBy(static tile => tile.X))
        {
            if (!reached.Add(start))
            {
                continue;
            }

            var open = new Stack<TilePosition>([start]);
            var climbable = false;
            while (open.TryPop(out var tile))
            {
                foreach (var next in Around(tile))
                {
                    climbable |= stairs.Contains(next);
                    if (bridges.Contains(next) && reached.Add(next))
                    {
                        open.Push(next);
                    }
                }
            }

            if (!climbable)
            {
                context.Warning(
                    ValidationCodes.BridgeWithoutStairs,
                    FormattableString.Invariant(
                        $"No stairs touch the bridge at {start.X},{start.Y}, so nobody can walk onto it."
                    ),
                    source
                );
            }
        }

        static TilePosition[] Around(TilePosition tile) =>
            [new(tile.X - 1, tile.Y), new(tile.X + 1, tile.Y), new(tile.X, tile.Y - 1), new(tile.X, tile.Y + 1)];
    }

    private static void ValidateRanges(ValidationContext context, MapDefinition map, string source)
    {
        Require(
            map.Environment.Darkness is >= 0 and <= MapEnvironment.MaxDarkness,
            "The darkness is 0 (daylight) to 100 (black)."
        );
        Require(map.Environment.WeatherChance is >= 0 and <= 100, "The weather chance is 0 to 100 percent.");
        Require(map.Environment.FogOpacity is >= 0 and <= 100, "The fog thickness is 0 to 100 percent.");
        Require(
            map.Copy.ResetSeconds is null or (>= 0 and <= MapCopyRule.MaxResetSeconds),
            "The wait before an empty copy closes is 0 to 86400 seconds."
        );
        Require(
            map.Death.ExperiencePercent is null or (>= 0 and <= 100),
            "The experience a death takes is 0 to 100 percent."
        );

        void Require(bool holds, string message)
        {
            if (!holds)
            {
                context.Error(ValidationCodes.InvalidDefinition, message, source);
            }
        }
    }

    private static void ValidateChunks(
        ValidationContext context,
        MapContent map,
        bool hasChunkRange,
        ChunkCoord minChunk,
        ChunkCoord maxChunk
    )
    {
        var seen = new HashSet<ChunkCoord>();

        foreach (var entry in map.Definition.Chunks.All)
        {
            if (seen.Add(entry.Coord))
            {
                ValidateChunk(context, map.Definition.Id, entry.Coord, hasChunkRange, minChunk, maxChunk);
            }
        }

        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
        {
            if (seen.Add(coord))
            {
                ValidateChunk(context, map.Definition.Id, coord, hasChunkRange, minChunk, maxChunk);
            }
        }
    }

    private static void ValidateChunk(
        ValidationContext context,
        Core.Ids.MapId mapId,
        ChunkCoord coord,
        bool hasChunkRange,
        ChunkCoord minChunk,
        ChunkCoord maxChunk
    )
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
                    $"The chunk {coord.X},{coord.Y} is outside the map chunk bounds {minChunk.X},{minChunk.Y} through {maxChunk.X},{maxChunk.Y}."
                ),
                ValidationSources.Chunk(mapId, coord)
            );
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
                    source
                );
                continue;
            }

            if (IsBlocked(map, spawn.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant($"The spawn tile {spawn.Position} is blocked."),
                    source
                );
            }
        }
    }

    private static void ValidateNpcPlacements(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        foreach (var placement in definition.Npcs)
        {
            var source = ValidationSources.NpcPlacement(definition.Id, placement.Position);
            if (placement.NightPosition is { } night && (!definition.Bounds.Contains(night) || IsBlocked(map, night)))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The night tile {night} of an NPC placement is blocked or off the map."
                    ),
                    source
                );
            }

            if (
                placement.Radius is < 0 or > NpcPlacement.MaxRadius
                || placement.Count is < 0 or > NpcPlacement.MaxCount
                || placement.NightCount is < 0 or > NpcPlacement.MaxCount
                || placement.Slots < 1
                || placement.Weight is < 1 or > NpcPlacement.MaxWeight
                || placement.Others.Any(static other => other.Weight is < 1 or > NpcPlacement.MaxWeight)
            )
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant(
                        $"The NPC placement at {placement.Position} needs a radius of 0 to {NpcPlacement.MaxRadius}, counts of 0 to {NpcPlacement.MaxCount} with at least one NPC, and weights of 1 to {NpcPlacement.MaxWeight}."
                    ),
                    source
                );
            }

            if (!definition.Bounds.Contains(placement.Position))
            {
                context.Error(
                    ValidationCodes.OutOfBounds,
                    FormattableString.Invariant(
                        $"The NPC placement tile {placement.Position} is outside the map bounds."
                    ),
                    source
                );
                continue;
            }

            if (IsBlocked(map, placement.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant($"The NPC placement tile {placement.Position} is blocked."),
                    source
                );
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
                    source
                );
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
                        $"The warp destination tile {warp.Target.Position} is outside the target map bounds."
                    ),
                    source
                );
                continue;
            }

            if (IsBlocked(target, warp.Target.Position))
            {
                context.Error(
                    ValidationCodes.BlockedTile,
                    FormattableString.Invariant(
                        $"The warp destination tile {warp.Target.Position} is blocked on the target map."
                    ),
                    source
                );
            }
        }
    }

    private static void ValidateRespawn(ValidationContext context, MapContent map)
    {
        if (
            map.Definition.Death.Respawn is not { } respawn
            || !context.TryGetMap(respawn.Map, out var target)
            || target.Definition.Bounds.IsEmpty
        )
        {
            return;
        }

        var source = ValidationSources.Map(map.Definition.Id);
        if (!target.Definition.Bounds.Contains(respawn.Position))
        {
            context.Error(
                ValidationCodes.OutOfBounds,
                FormattableString.Invariant($"The respawn tile {respawn.Position} is outside the target map bounds."),
                source
            );
        }
        else if (IsBlocked(target, respawn.Position))
        {
            context.Error(
                ValidationCodes.BlockedTile,
                FormattableString.Invariant($"The respawn tile {respawn.Position} is blocked on the target map."),
                source
            );
        }
    }

    private static void ValidateAreas(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;
        var ids = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var area in definition.Areas)
        {
            var source = ValidationSources.Map(definition.Id);
            if (!ids.Add(area.Id))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The map area identifier {area.Id} is used more than once."),
                    source
                );
            }

            if (area.Name is { } name && !names.Add(name))
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The map area name '{name}' is used more than once."),
                    source
                );
            }

            if (area.Kind == MapAreaKind.Event && area.Trigger is null)
            {
                context.Error(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"The event area {area.Id} needs a trigger name."),
                    source
                );
            }

            if (area.Kind == MapAreaKind.Warp)
            {
                if (area.Warp is not { } warp || warp.Map.IsEmpty)
                {
                    context.Error(
                        ValidationCodes.InvalidDefinition,
                        FormattableString.Invariant($"The warp area {area.Id} needs a non-empty target map."),
                        source
                    );
                    continue;
                }

                if (!context.TryGetMap(warp.Map, out var target) || target.Definition.Bounds.IsEmpty)
                {
                    continue;
                }

                if (!target.Definition.Bounds.Contains(warp.Position))
                {
                    context.Error(
                        ValidationCodes.OutOfBounds,
                        FormattableString.Invariant(
                            $"The warp area {area.Id} targets tile {warp.Position}, which is outside the target map bounds."
                        ),
                        source
                    );
                }
            }
        }
    }

    private static void ValidateAttributes(ValidationContext context, MapContent map)
    {
        var mapId = map.Definition.Id;

        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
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
                            $"The tile attribute key {pair.Key} is outside the 0 through {TileGeometry.TilesPerChunk - 1} range."
                        ),
                        source
                    );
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
                            $"The attribute spawn mirror points at {spawn.Position} but the tile it is authored on is {tile}."
                        ),
                        source
                    );
                }
            }
        }
    }

    /// <summary>
    /// Compares the per-tile spawn and warp mirrors with the authored definition collections.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="TileAttribute.Spawn"/> and <see cref="TileAttribute.Warp"/> are derived data that the
    /// content compiler materializes from <see cref="MapDefinition.Spawns"/>,
    /// <see cref="MapDefinition.Npcs"/>, and <see cref="MapDefinition.Warps"/>. The authored arrays
    /// stay authoritative, so a mirror that names no authored record and an authored record that has
    /// no mirror are both reported as <see cref="ValidationCodes.InvalidAttribute"/>.
    /// </para>
    /// <para>
    /// An absent chunk payload cannot carry a mirror, so an authored record in an absent chunk is
    /// skipped rather than reported; the authored collection is still the source of truth there.
    /// </para>
    /// </remarks>
    private static void ValidateMirrors(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;

        var spawnsByTile = new Dictionary<TilePosition, List<SpawnPoint>>();
        foreach (var spawn in definition.Spawns)
        {
            if (!spawnsByTile.TryGetValue(spawn.Position, out var list))
            {
                list = [];
                spawnsByTile.Add(spawn.Position, list);
            }

            list.Add(spawn);
        }

        var npcTiles = new HashSet<TilePosition>();
        foreach (var placement in definition.Npcs)
        {
            npcTiles.Add(placement.Position);
        }

        var warpsByTile = new Dictionary<TilePosition, WarpTarget>();
        foreach (var warp in definition.Warps)
        {
            warpsByTile[warp.From] = warp.Target;
        }

        ValidateMirrorAttributes(context, map, spawnsByTile, npcTiles, warpsByTile);
        ValidateAuthoredMirrors(context, map);
    }

    private static void ValidateMirrorAttributes(
        ValidationContext context,
        MapContent map,
        Dictionary<TilePosition, List<SpawnPoint>> spawnsByTile,
        HashSet<TilePosition> npcTiles,
        Dictionary<TilePosition, WarpTarget> warpsByTile
    )
    {
        foreach (var coord in MapIteration.SortedChunkCoordinates(map))
        {
            var chunk = map.Chunks[coord];
            var source = ValidationSources.Chunk(map.Definition.Id, coord);

            foreach (var pair in chunk.SortedAttributes)
            {
                if ((uint)pair.Key >= TileGeometry.TilesPerChunk || !TryGetGlobalTile(coord, pair.Key, out var tile))
                {
                    continue;
                }

                if (pair.Value.Spawn is { } spawn && spawn.Position == tile)
                {
                    if (spawn.Kind == SpawnKind.Npc)
                    {
                        if (!npcTiles.Contains(tile))
                        {
                            context.Error(
                                ValidationCodes.InvalidAttribute,
                                FormattableString.Invariant(
                                    $"The spawn mirror at {tile} names no authored NPC placement."
                                ),
                                source
                            );
                        }
                    }
                    else if (!spawnsByTile.TryGetValue(tile, out var authored) || !authored.Contains(spawn))
                    {
                        context.Error(
                            ValidationCodes.InvalidAttribute,
                            FormattableString.Invariant(
                                $"The spawn mirror at {tile} does not match any authored spawn point."
                            ),
                            source
                        );
                    }
                }

                if (pair.Value.Warp is { } warp && (!warpsByTile.TryGetValue(tile, out var target) || target != warp))
                {
                    context.Error(
                        ValidationCodes.InvalidAttribute,
                        FormattableString.Invariant(
                            $"The warp mirror at {tile} does not match any authored warp edge."
                        ),
                        source
                    );
                }
            }
        }
    }

    private static void ValidateAuthoredMirrors(ValidationContext context, MapContent map)
    {
        var definition = map.Definition;

        foreach (var spawn in definition.Spawns)
        {
            if (!map.TryGetChunk(ChunkCoord.FromTile(spawn.Position), out var chunk))
            {
                continue;
            }

            if (
                !chunk.TryGetAttribute(TileGeometry.LocalIndex(spawn.Position), out var attribute)
                || attribute.Spawn != spawn
            )
            {
                context.Error(
                    ValidationCodes.InvalidAttribute,
                    FormattableString.Invariant(
                        $"The authored spawn point {spawn.Id} at {spawn.Position} has no matching tile attribute spawn mirror."
                    ),
                    ValidationSources.Spawn(definition.Id, spawn.Id)
                );
            }
        }

        foreach (var placement in definition.Npcs)
        {
            if (!map.TryGetChunk(ChunkCoord.FromTile(placement.Position), out var chunk))
            {
                continue;
            }

            if (
                !chunk.TryGetAttribute(TileGeometry.LocalIndex(placement.Position), out var attribute)
                || attribute.Spawn is not { } mirror
                || mirror.Kind != SpawnKind.Npc
                || mirror.Position != placement.Position
            )
            {
                context.Error(
                    ValidationCodes.InvalidAttribute,
                    FormattableString.Invariant(
                        $"The authored NPC placement at {placement.Position} has no matching tile attribute spawn mirror."
                    ),
                    ValidationSources.NpcPlacement(definition.Id, placement.Position)
                );
            }
        }

        foreach (var warp in definition.Warps)
        {
            if (!map.TryGetChunk(ChunkCoord.FromTile(warp.From), out var chunk))
            {
                continue;
            }

            if (
                !chunk.TryGetAttribute(TileGeometry.LocalIndex(warp.From), out var attribute)
                || attribute.Warp != warp.Target
            )
            {
                context.Error(
                    ValidationCodes.InvalidAttribute,
                    FormattableString.Invariant(
                        $"The authored warp from {warp.From} has no matching tile attribute warp mirror."
                    ),
                    ValidationSources.Warp(definition.Id, warp.From)
                );
            }
        }
    }

    /// <summary>Determines whether a tile blocks movement, reading the collision mask and attribute marker.</summary>
    internal static bool IsBlocked(MapContent map, TilePosition position)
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

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(localX, localY), out var attribute) && attribute.Blocked;
    }

    /// <summary>Computes the inclusive chunk range covered by a tile rectangle.</summary>
    private static bool TryGetChunkRange(TileRect bounds, out ChunkCoord min, out ChunkCoord max)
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
