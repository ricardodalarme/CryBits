using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Adds one chunk payload to a map.
/// </summary>
/// <remarks>
/// The chunk is canonicalized on apply: its stored hash is recomputed from its encoded content, and an
/// empty chunk is treated as absent instead of being added. Adding a chunk that already exists is
/// rejected; replace it by removing it first or by painting tiles.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Chunk">The chunk payload to add.</param>
public sealed record AddChunkEdit(MapId MapId, MapChunk Chunk) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, Chunk.Coord);

    /// <inheritdoc />
    internal override void Validate() => ArgumentNullException.ThrowIfNull(Chunk);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequireChunkInBounds(definition, Chunk.Coord);

        if (context.TryGetDocument(Path, out _))
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"The chunk '{Chunk.Coord.X},{Chunk.Coord.Y}' already exists.")
            );
        }

        return ChunkEditing.CanonicalizeOrAbsent(Chunk, definition.Revision);
    }
}

/// <summary>
/// Removes one chunk payload from a map.
/// </summary>
/// <remarks>
/// Removing a chunk also removes its manifest entry; an absent chunk is a rejection rather than a
/// silent no-op, so a stale editor cannot believe it deleted something it did not.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="ChunkCoord">The chunk coordinate to remove.</param>
public sealed record RemoveChunkEdit(MapId MapId, ChunkCoord ChunkCoord) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Chunk(MapId, ChunkCoord);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequireChunkInBounds(definition, ChunkCoord);

        if (!context.TryGetDocument(Path, out _))
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"The chunk '{ChunkCoord.X},{ChunkCoord.Y}' does not exist.")
            );
        }

        return null;
    }
}

/// <summary>
/// Adds one NPC placement to a map.
/// </summary>
/// <remarks>
/// Placements are keyed by their tile: two placements on the same tile are rejected because the map
/// cannot say which one owns the tile. The placement's NPC reference is validated by
/// <c>ContentValidator</c>, not by the edit.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Placement">The placement to add.</param>
public sealed record AddNpcPlacementEdit(MapId MapId, NpcPlacement Placement) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentNullException.ThrowIfNull(Placement);

        var definition = EditValidation.RequireMap(context, MapId);
        if (Placement.Npc.IsEmpty)
        {
            throw EditValidation.Reject("An NPC placement requires a non-empty NPC identity.");
        }

        EditValidation.RequirePosition(definition, Placement.Position, "The NPC placement");

        foreach (var placement in definition.Npcs)
        {
            if (placement.Position == Placement.Position)
            {
                throw EditValidation.Reject(
                    FormattableString.Invariant(
                        $"An NPC placement already exists at '{Placement.Position.X},{Placement.Position.Y}'."
                    )
                );
            }
        }

        return definition with
        {
            Npcs = MapCollections.Sort(definition.Npcs.Add(Placement)),
        };
    }
}

/// <summary>
/// Removes the NPC placement authored on one tile.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Position">The tile that hosts the placement.</param>
public sealed record RemoveNpcPlacementEdit(MapId MapId, TilePosition Position) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);

        var remaining = ImmutableArray.CreateBuilder<NpcPlacement>(definition.Npcs.Length);
        var removed = false;
        foreach (var placement in definition.Npcs)
        {
            if (placement.Position == Position)
            {
                removed = true;
                continue;
            }

            remaining.Add(placement);
        }

        if (!removed)
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"No NPC placement exists at '{Position.X},{Position.Y}'.")
            );
        }

        return definition with
        {
            Npcs = MapCollections.Sort(remaining.ToImmutable()),
        };
    }
}

/// <summary>Puts a copy of an event on a map, or moves and resizes the copy with the same key.</summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Placement">The copy.</param>
public sealed record SetEventPlacementEdit(MapId MapId, EventPlacement Placement) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentNullException.ThrowIfNull(Placement);

        var definition = EditValidation.RequireMap(context, MapId);
        if (Placement.Event.IsEmpty)
        {
            throw EditValidation.Reject("An event placement needs an event.");
        }

        EditValidation.RequirePosition(definition, Placement.Position, "The event");

        var events = definition.Events.RemoveAll(existing => existing.Key == Placement.Key);
        if (events.Length >= EventPlacement.MaxPerMap)
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} events.")
            );
        }

        return definition with
        {
            Events = events.Add(Placement),
        };
    }
}

/// <summary>Removes one event copy from a map.</summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Key">The copy.</param>
public sealed record RemoveEventPlacementEdit(MapId MapId, Guid Key) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        var events = definition.Events.RemoveAll(existing => existing.Key == Key);
        return events.Length == definition.Events.Length
            ? throw EditValidation.Reject("The map has no event with that key.")
            : definition with
            {
                Events = events,
            };
    }
}

/// <summary>
/// Adds one named spawn point to a map.
/// </summary>
/// <remarks>
/// Spawn identifiers are map-local, so a duplicate identifier is rejected. The facing and kind must be
/// defined enum values; the position must lie inside the map bounds.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Spawn">The spawn point to add.</param>
public sealed record AddSpawnEdit(MapId MapId, SpawnPoint Spawn) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        if (Spawn.Id < 0)
        {
            throw EditValidation.Reject("A spawn identifier must be non-negative.");
        }

        EditValidation.RequirePosition(definition, Spawn.Position, "The spawn point");
        RequireEnums(Spawn);

        foreach (var spawn in definition.Spawns)
        {
            if (spawn.Id == Spawn.Id)
            {
                throw EditValidation.Reject(
                    FormattableString.Invariant($"A spawn with identifier {Spawn.Id} already exists.")
                );
            }
        }

        return definition with
        {
            Spawns = MapCollections.Sort(definition.Spawns.Add(Spawn)),
        };
    }

    private static void RequireEnums(SpawnPoint spawn)
    {
        if (spawn.Facing is not (Direction.None or Direction.Up or Direction.Right or Direction.Down or Direction.Left))
        {
            throw EditValidation.Reject(FormattableString.Invariant($"'{spawn.Facing}' is not a facing direction."));
        }

        if (spawn.Kind is not (SpawnKind.Player or SpawnKind.Npc or SpawnKind.Event))
        {
            throw EditValidation.Reject(FormattableString.Invariant($"'{spawn.Kind}' is not a spawn kind."));
        }
    }
}

/// <summary>
/// Removes one named spawn point from a map.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="SpawnId">The map-local spawn identifier to remove.</param>
public sealed record RemoveSpawnEdit(MapId MapId, int SpawnId) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);

        var remaining = ImmutableArray.CreateBuilder<SpawnPoint>(definition.Spawns.Length);
        var removed = false;
        foreach (var spawn in definition.Spawns)
        {
            if (spawn.Id == SpawnId)
            {
                removed = true;
                continue;
            }

            remaining.Add(spawn);
        }

        if (!removed)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"No spawn with identifier {SpawnId} exists."));
        }

        return definition with
        {
            Spawns = MapCollections.Sort(remaining.ToImmutable()),
        };
    }
}

/// <summary>
/// Adds one directed warp edge to a map.
/// </summary>
/// <remarks>
/// A tile can trigger only one warp, so a second edge from the same tile is rejected. The destination
/// map identity must be non-empty; whether that map exists is a content-validation rule.
/// </remarks>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Warp">The warp edge to add.</param>
public sealed record AddWarpEdit(MapId MapId, WarpEdge Warp) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        EditValidation.RequirePosition(definition, Warp.From, "The warp source");

        if (Warp.Target.Map.IsEmpty)
        {
            throw EditValidation.Reject("A warp target requires a non-empty map identity.");
        }

        if (
            Warp.Target.Facing
            is not (Direction.None or Direction.Up or Direction.Right or Direction.Down or Direction.Left)
        )
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"'{Warp.Target.Facing}' is not a facing direction.")
            );
        }

        foreach (var warp in definition.Warps)
        {
            if (warp.From == Warp.From)
            {
                throw EditValidation.Reject(
                    FormattableString.Invariant($"A warp already starts at '{Warp.From.X},{Warp.From.Y}'.")
                );
            }
        }

        return definition with
        {
            Warps = MapCollections.Sort(definition.Warps.Add(Warp)),
        };
    }
}

/// <summary>
/// Removes the warp edge that starts on one tile.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="From">The tile that triggers the warp.</param>
public sealed record RemoveWarpEdit(MapId MapId, TilePosition From) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);

        var remaining = ImmutableArray.CreateBuilder<WarpEdge>(definition.Warps.Length);
        var removed = false;
        foreach (var warp in definition.Warps)
        {
            if (warp.From == From)
            {
                removed = true;
                continue;
            }

            remaining.Add(warp);
        }

        if (!removed)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"No warp starts at '{From.X},{From.Y}'."));
        }

        return definition with
        {
            Warps = MapCollections.Sort(remaining.ToImmutable()),
        };
    }
}

/// <summary>
/// Adds one rectangular area to a map.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Area">The area to add.</param>
public sealed record AddMapAreaEdit(MapId MapId, MapArea Area) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override void Validate() => ArgumentNullException.ThrowIfNull(Area);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        foreach (var area in definition.Areas)
        {
            if (area.Id == Area.Id)
            {
                throw EditValidation.Reject(
                    FormattableString.Invariant($"A map area with identifier {Area.Id} already exists.")
                );
            }
        }

        return definition with
        {
            Areas = MapCollections.Sort(definition.Areas.Add(Area)),
        };
    }
}

/// <summary>Chooses whether players can hurt each other on a map.</summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Rule">The rule of the map.</param>
public sealed record SetMapFightRuleEdit(MapId MapId, MapFightRule Rule) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current) =>
        EditValidation.RequireMap(context, MapId) with
        {
            FightRule = Rule,
        };
}

/// <summary>Chooses whether each party or player gets their own copy of a map.</summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Rule">Who gets a copy and when an empty one closes.</param>
public sealed record SetMapCopyEdit(MapId MapId, MapCopyRule Rule) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current) =>
        EditValidation.RequireMap(context, MapId) with
        {
            Copy = Rule,
        };
}

/// <summary>Sets what dying on a map costs and where it leads.</summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="Rule">What the map changes; the default follows the game's rule and the class start.</param>
public sealed record SetMapDeathRuleEdit(MapId MapId, MapDeathRule Rule) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current) =>
        EditValidation.RequireMap(context, MapId) with
        {
            Death = Rule,
        };
}

/// <summary>
/// Removes one rectangular area from a map.
/// </summary>
/// <param name="MapId">The owning map identity.</param>
/// <param name="AreaId">The map-local area identifier.</param>
public sealed record RemoveMapAreaEdit(MapId MapId, int AreaId) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Map(MapId);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        var definition = EditValidation.RequireMap(context, MapId);
        var remaining = ImmutableArray.CreateBuilder<MapArea>(definition.Areas.Length);
        var removed = false;
        foreach (var area in definition.Areas)
        {
            if (area.Id == AreaId)
            {
                removed = true;
                continue;
            }

            remaining.Add(area);
        }

        if (!removed)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"No map area with identifier {AreaId} exists."));
        }

        return definition with
        {
            Areas = MapCollections.Sort(remaining.ToImmutable()),
        };
    }
}

/// <summary>
/// Canonical ordering for the authored map collections.
/// </summary>
/// <remarks>
/// The authored arrays are not sorted by the content model, but the workspace has to be independent of
/// edit order. Adding or removing an entry resorts the array, so two drafts that hold the same set of
/// entries are the same document.
/// </remarks>
internal static class MapCollections
{
    /// <summary>Sorts NPC placements by tile and identity.</summary>
    /// <param name="placements">The placements to sort.</param>
    /// <returns>The sorted placements.</returns>
    internal static ImmutableArray<NpcPlacement> Sort(ImmutableArray<NpcPlacement> placements) =>
        placements.Sort(
            static (left, right) =>
            {
                var result = left.Position.X.CompareTo(right.Position.X);
                if (result != 0)
                {
                    return result;
                }

                result = left.Position.Y.CompareTo(right.Position.Y);
                return result != 0 ? result : left.Npc.Value.CompareTo(right.Npc.Value);
            }
        );

    /// <summary>Sorts map areas by map-local identifier.</summary>
    /// <param name="areas">The areas to sort.</param>
    /// <returns>The sorted areas.</returns>
    internal static ImmutableArray<MapArea> Sort(ImmutableArray<MapArea> areas) =>
        areas.Sort(static (left, right) => left.Id.CompareTo(right.Id));

    /// <summary>Sorts spawn points by map-local identifier.</summary>
    /// <param name="spawns">The spawns to sort.</param>
    /// <returns>The sorted spawns.</returns>
    internal static ImmutableArray<SpawnPoint> Sort(ImmutableArray<SpawnPoint> spawns) =>
        spawns.Sort(static (left, right) => left.Id.CompareTo(right.Id));

    /// <summary>Sorts warp edges by source tile.</summary>
    /// <param name="warps">The warps to sort.</param>
    /// <returns>The sorted warps.</returns>
    internal static ImmutableArray<WarpEdge> Sort(ImmutableArray<WarpEdge> warps) =>
        warps.Sort(
            static (left, right) =>
            {
                var result = left.From.X.CompareTo(right.From.X);
                return result != 0 ? result : left.From.Y.CompareTo(right.From.Y);
            }
        );
}
