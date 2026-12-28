using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>A list row for one map.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="NameKey">The display-name localization key.</param>
/// <param name="NameText">The resolved display text in the fallback locale.</param>
/// <param name="Width">The map width in tiles.</param>
/// <param name="Height">The map height in tiles.</param>
/// <param name="Npcs">The number of NPC placements.</param>
/// <param name="Spawns">The number of named spawn points.</param>
/// <param name="Warps">The number of warp edges.</param>
public sealed record MapSummary(
    MapId Id,
    string NameKey,
    string NameText,
    int Width,
    int Height,
    int Npcs,
    int Spawns,
    int Warps
);

/// <summary>The identity and outcome of creating or changing one map.</summary>
/// <param name="Id">The map identity.</param>
/// <param name="Result">The save and validation outcome.</param>
public sealed record ContentMapChange(MapId Id, ContentEditResult Result);

public sealed partial class ContentProject
{
    private const int LargestMapSide = 1024;

    /// <summary>Lists the maps of the draft.</summary>
    /// <returns>The maps in identity order.</returns>
    public IReadOnlyList<MapSummary> ListMaps()
    {
        var snapshot = Snapshot;
        var rows = new List<MapSummary>(snapshot.Maps.Count);
        foreach (var map in snapshot.Maps.Items)
        {
            var definition = map.Definition;
            rows.Add(
                new MapSummary(
                    definition.Id,
                    definition.Name.Value,
                    snapshot.Localization.Get(definition.Name),
                    definition.Bounds.Width,
                    definition.Bounds.Height,
                    definition.Npcs.Length,
                    definition.Spawns.Length,
                    definition.Warps.Length
                )
            );
        }

        rows.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        return rows;
    }

    /// <summary>Reads one map in the authoring JSON shape, including its chunks.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <returns>The map JSON text.</returns>
    /// <exception cref="ContentToolException">The map does not exist.</exception>
    public string ReadMapJson(MapId mapId)
    {
        var map = RequireMap(mapId);
        return Encoding.UTF8.GetString(MapFile.Write(map, _effects));
    }

    /// <summary>Creates an empty map and its display-name localization entry.</summary>
    /// <param name="displayName">The map display name.</param>
    /// <param name="width">The width in tiles, from 1 to 1024.</param>
    /// <param name="height">The height in tiles, from 1 to 1024.</param>
    /// <param name="id">An optional map identity; otherwise one is derived from the project and name.</param>
    /// <param name="zoneId">An optional zone identity; otherwise the map identity is its zone.</param>
    /// <param name="tilesetId">An optional tileset whose texture seeds the map palette.</param>
    /// <returns>The map identity and save outcome.</returns>
    /// <exception cref="ContentToolException">The arguments are invalid or the map already exists.</exception>
    public ContentMapChange CreateMap(
        string displayName,
        int width,
        int height,
        Guid? id = null,
        Guid? zoneId = null,
        Guid? tilesetId = null
    )
    {
        var name = RequireDisplayName(displayName, "map");
        RequireMapSize(width, height);
        if (id == Guid.Empty)
        {
            throw new ContentToolException("content.id.invalid", "The map identity must not be empty.");
        }

        if (zoneId == Guid.Empty)
        {
            throw new ContentToolException("content.id.invalid", "The zone identity must not be empty.");
        }

        var snapshot = Snapshot;
        var mapId = id ?? ContentToolIds.Derive(FormattableString.Invariant($"{Root}:map:{name}"));
        if (snapshot.Maps.TryGet(new MapId(mapId), out _))
        {
            throw new ContentToolException(
                "content.map.exists",
                FormattableString.Invariant($"A map with id '{mapId:D}' already exists.")
            );
        }

        var palette = ImmutableArray.Create(AssetId.Empty);
        if (tilesetId is { } tilesetValue)
        {
            if (tilesetValue == Guid.Empty)
            {
                throw new ContentToolException("content.id.invalid", "The tileset identity must not be empty.");
            }

            if (!snapshot.Definitions.Tilesets.TryGet(new ContentId<TilesetDefinition>(tilesetValue), out var tileset))
            {
                throw new ContentToolException(
                    "content.tileset.not-found",
                    FormattableString.Invariant($"No tileset definition with id '{tilesetValue:D}' exists.")
                );
            }

            palette = palette.Add(tileset.Texture);
        }

        var nameKey = UniqueNameKey("map", name, snapshot.Localization);
        var definition = new MapDefinition
        {
            Id = new MapId(mapId),
            Zone = new ZoneId(zoneId ?? mapId),
            Name = nameKey,
            Bounds = new TileRect(0, 0, width, height),
            Environment = MapEnvironment.Default,
            AssetPalette = palette,
            Revision = 1,
        };
        var edits = new List<WorkspaceEdit>
        {
            new SetLocalizationEdit(snapshot.Localization.FallbackLocale, nameKey, name),
            new SetMapEdit(definition.Id, definition),
        };
        var result = ApplyEdits(edits);
        return new ContentMapChange(definition.Id, result);
    }

    /// <summary>Deletes one map and all its chunks.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map does not exist.</exception>
    public ContentEditResult DeleteMap(MapId mapId)
    {
        RequireMap(mapId);
        return ApplyEdits([new SetMapEdit(mapId, null)]);
    }

    /// <summary>Paints a rectangle of tiles with one tileset tile or an autotile rule.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="layer">The tile layer to paint.</param>
    /// <param name="tilesetId">The tileset definition identity.</param>
    /// <param name="tile">The tileset tile index to paint, or <see langword="null"/> for autotile painting.</param>
    /// <param name="autotile">The autotile rule name to paint, or <see langword="null"/> for one tile.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The area, map, tileset, tile, or autotile is invalid.</exception>
    public ContentEditResult PaintArea(
        MapId mapId,
        int x,
        int y,
        int width,
        int height,
        MapTileLayer layer,
        Guid tilesetId,
        int? tile = null,
        string? autotile = null
    )
    {
        if (layer is not (MapTileLayer.Ground or MapTileLayer.Fringe))
        {
            throw new ContentToolException(
                "content.layer.invalid",
                $"'{layer}' is not a map tile layer; use ground or fringe."
            );
        }

        if (width <= 0 || height <= 0)
        {
            throw new ContentToolException(
                "content.map.area-invalid",
                FormattableString.Invariant($"The paint area must be at least 1x1, but it is {width}x{height}.")
            );
        }

        var hasTile = tile.HasValue;
        var hasAutotile = !string.IsNullOrWhiteSpace(autotile);
        if (hasTile == hasAutotile)
        {
            throw new ContentToolException(
                "content.map.paint-choice",
                "Give exactly one of 'tile' (a tileset tile index) or 'autotile' (a rule name)."
            );
        }

        var snapshot = Snapshot;
        var map = RequireMap(mapId);
        var definition = map.Definition;
        if (
            (long)x + width > definition.Bounds.Right
            || (long)y + height > definition.Bounds.Bottom
            || x < definition.Bounds.X
            || y < definition.Bounds.Y
        )
        {
            throw new ContentToolException(
                "content.map.area-outside",
                FormattableString.Invariant(
                    $"The paint area {width}x{height} at {x},{y} leaves the map bounds {definition.Bounds.Width}x{definition.Bounds.Height}."
                )
            );
        }

        if (!snapshot.Definitions.Tilesets.TryGet(new ContentId<TilesetDefinition>(tilesetId), out var tileset))
        {
            throw new ContentToolException(
                "content.tileset.not-found",
                FormattableString.Invariant($"No tileset definition with id '{tilesetId:D}' exists.")
            );
        }

        var edits = new List<WorkspaceEdit>();
        var palette = definition.AssetPalette;
        if (palette.Length > 0 && !IsBlankPaletteSlot(palette[0]))
        {
            throw new ContentToolException(
                "content.map.palette-invalid",
                "The map asset palette slot 0 must be blank so unpainted cells stay empty."
            );
        }

        var slot = IndexOfAsset(palette, tileset.Texture);
        if (slot < 0)
        {
            if (palette.Length >= MapDefinition.MaxAssetPaletteLength)
            {
                throw new ContentToolException("content.map.palette-full", "The map asset palette is full.");
            }

            if (palette.Length == 0)
            {
                palette = [AssetId.Empty];
                slot = 1;
            }
            else
            {
                slot = palette.Length;
            }

            edits.Add(new SetMapEdit(mapId, definition with { AssetPalette = palette.Add(tileset.Texture) }));
        }

        var rules = BuildRules(snapshot.Definitions.Tilesets.Items);
        var planned = new Dictionary<TilePosition, MapTile>();
        var area = new HashSet<TilePosition>();
        var ordered = new List<TilePosition>(checked(width * height));
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var position = new TilePosition(x + column, y + row);
                area.Add(position);
                ordered.Add(position);
            }
        }

        var targetRule = hasAutotile ? FindRule(rules, tileset, autotile!) : null;
        if (hasAutotile && targetRule is null)
        {
            var names = string.Join(", ", tileset.Autotiles.Select(static rule => rule.Name));
            throw new ContentToolException(
                "content.map.autotile-not-found",
                FormattableString.Invariant(
                    $"Tileset '{tilesetId:D}' has no autotile named '{autotile}'. Autotiles: {(names.Length == 0 ? "(none)" : names)}."
                )
            );
        }

        // Re-evaluate cells of autotile rules overwritten by this paint so their edges stay correct.
        var overwritten = new Dictionary<(AutotileRuleView Rule, int Slot), HashSet<TilePosition>>();
        foreach (var position in ordered)
        {
            var current = MapToolEdits.ReadTile(map, position, layer);
            if (FindRuleOfTile(rules, definition, current) is not { } old)
            {
                continue;
            }

            if (targetRule is not null && ReferenceEquals(old.Rule, targetRule) && old.Slot == slot)
            {
                continue;
            }

            var key = (old.Rule, old.Slot);
            if (!overwritten.TryGetValue(key, out var removed))
            {
                removed = [];
                overwritten.Add(key, removed);
            }

            removed.Add(position);
        }

        var affectedOld = new SortedSet<TilePosition>();
        var orderedOverwritten = overwritten
            .OrderBy(static entry => entry.Key.Rule.Tileset.Id.Value)
            .ThenBy(static entry => entry.Key.Rule.Rule.Name, StringComparer.Ordinal)
            .ThenBy(static entry => entry.Key.Slot)
            .ToArray();
        foreach (var (key, removed) in orderedOverwritten)
        {
            var oldRule = key.Rule;
            var oldSlot = key.Slot;
            foreach (var position in removed)
            {
                foreach (var (dx, dy) in NeighborOffsets)
                {
                    var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                    if (
                        !area.Contains(neighbour)
                        && definition.Contains(neighbour)
                        && IsRuleMember(map, definition, neighbour, layer, oldRule, oldSlot)
                    )
                    {
                        affectedOld.Add(neighbour);
                    }
                }
            }

            foreach (var position in affectedOld)
            {
                if (!IsRuleMember(map, definition, position, layer, oldRule, oldSlot))
                {
                    continue;
                }

                var mask = AutotileRules.NeighborMask(
                    (dx, dy) =>
                    {
                        var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                        return neighbour != position
                            && !area.Contains(neighbour)
                            && definition.Contains(neighbour)
                            && IsRuleMember(map, definition, neighbour, layer, oldRule, oldSlot);
                    }
                );
                var resolved = ResolvePattern(oldRule, mask);
                planned[position] = new MapTile(
                    checked((ushort)oldSlot),
                    checked((ushort)resolved.SourceX),
                    checked((ushort)resolved.SourceY),
                    TileFlags.Autotile
                );
            }

            affectedOld.Clear();
        }

        if (targetRule is null)
        {
            if (tile is not { } tileIndex)
            {
                throw new ContentToolException("content.map.paint-choice", "A tile index is required.");
            }

            TilesetTile? chosen = null;
            foreach (var candidate in tileset.Tiles)
            {
                if (candidate.Index == tileIndex)
                {
                    chosen = candidate;
                    break;
                }
            }

            if (chosen is not { } source)
            {
                throw new ContentToolException(
                    "content.tileset.tile-not-found",
                    FormattableString.Invariant($"Tileset '{tilesetId:D}' has no tile with index {tileIndex}.")
                );
            }

            if (source.SourceX is < 0 or > ushort.MaxValue || source.SourceY is < 0 or > ushort.MaxValue)
            {
                throw new ContentToolException(
                    "content.tileset.tile-invalid",
                    "The tileset tile source coordinates must fit an unsigned 16-bit value."
                );
            }

            var value = new MapTile(
                checked((ushort)slot),
                checked((ushort)source.SourceX),
                checked((ushort)source.SourceY),
                source.Flags
            );
            foreach (var position in ordered)
            {
                planned[position] = value;
            }
        }
        else
        {
            bool IsTargetMember(TilePosition position) =>
                area.Contains(position)
                || (definition.Contains(position) && IsRuleMember(map, definition, position, layer, targetRule, slot));

            var affectedTarget = new HashSet<TilePosition>(area);
            foreach (var position in ordered)
            {
                foreach (var (dx, dy) in NeighborOffsets)
                {
                    var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                    if (
                        definition.Contains(neighbour)
                        && IsRuleMember(map, definition, neighbour, layer, targetRule, slot)
                    )
                    {
                        affectedTarget.Add(neighbour);
                    }
                }
            }

            var orderedTarget = affectedTarget.ToArray();
            Array.Sort(orderedTarget, static (left, right) =>
            {
                var result = left.Y.CompareTo(right.Y);
                return result != 0 ? result : left.X.CompareTo(right.X);
            });
            foreach (var position in orderedTarget)
            {
                var mask = AutotileRules.NeighborMask(
                    (dx, dy) =>
                    {
                        var neighbour = new TilePosition(position.X + dx, position.Y + dy);
                        return neighbour != position && IsTargetMember(neighbour);
                    }
                );
                var resolved = ResolvePattern(targetRule, mask);
                planned[position] = new MapTile(
                    checked((ushort)slot),
                    checked((ushort)resolved.SourceX),
                    checked((ushort)resolved.SourceY),
                    TileFlags.Autotile
                );
            }
        }

        var positions = planned.Keys.ToArray();
        Array.Sort(positions, static (left, right) =>
        {
            var result = left.Y.CompareTo(right.Y);
            return result != 0 ? result : left.X.CompareTo(right.X);
        });
        foreach (var position in positions)
        {
            var value = planned[position];
            var current = MapToolEdits.ReadTile(map, position, layer);
            if (current == value)
            {
                continue;
            }

            edits.Add(MapToolEdits.Paint(mapId, position, layer, value));
        }

        return edits.Count == 0 ? new ContentEditResult(false, [], ValidateContent()) : ApplyEdits(edits);
    }

    /// <summary>Marks the tiles of a rectangle as bridge, stairs or neither.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The left tile X coordinate.</param>
    /// <param name="y">The top tile Y coordinate.</param>
    /// <param name="width">The rectangle width in tiles.</param>
    /// <param name="height">The rectangle height in tiles.</param>
    /// <param name="bridge">Whether a bridge crosses the tiles.</param>
    /// <param name="stairs">Whether the tiles are stairs.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The area or map is invalid, or both marks are asked for.</exception>
    public ContentEditResult PaintFloor(MapId mapId, int x, int y, int width, int height, bool bridge, bool stairs)
    {
        var map = RequireMap(mapId);
        var bounds = map.Definition.Bounds;
        if (
            width <= 0
            || height <= 0
            || x < bounds.X
            || y < bounds.Y
            || (long)x + width > bounds.Right
            || (long)y + height > bounds.Bottom
        )
        {
            throw new ContentToolException(
                "content.map.area-outside",
                FormattableString.Invariant($"The area {width}x{height} at {x},{y} is empty or leaves the map bounds.")
            );
        }

        if (bridge && stairs)
        {
            throw new ContentToolException("content.map.paint-choice", "A tile is a bridge or stairs, not both.");
        }

        var edits = new List<WorkspaceEdit>();
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                var tile = new TilePosition(column, row);
                var current = MapToolEdits.ReadAttribute(map, tile) ?? TileAttribute.Empty;
                var next = current with { Bridge = bridge, Stairs = stairs };
                if (next != current)
                {
                    edits.Add(MapToolEdits.SetAttribute(mapId, tile, next.IsEmpty ? null : next));
                }
            }
        }

        return edits.Count == 0 ? new ContentEditResult(false, [], ValidateContent()) : ApplyEdits(edits);
    }

    /// <summary>Puts a copy of an event on a map.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="eventId">The event definition identity.</param>
    /// <param name="x">The left tile.</param>
    /// <param name="y">The top tile.</param>
    /// <param name="width">How many tiles across.</param>
    /// <param name="height">How many tiles down.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map, event or size is invalid.</exception>
    public ContentEditResult PlaceEvent(MapId mapId, Guid eventId, int x, int y, int width = 1, int height = 1)
    {
        var map = RequireMap(mapId);
        if (!Snapshot.Definitions.Events.TryGet(new ContentId<EventDefinition>(eventId), out _))
        {
            throw new ContentToolException(
                "content.event.not-found",
                FormattableString.Invariant($"No event with id '{eventId:D}' exists.")
            );
        }

        if (
            width is < 1 or > EventPlacement.MaxTiles
            || height is < 1 or > EventPlacement.MaxTiles
            || !map.Definition.Bounds.Contains(new TilePosition(x, y))
        )
        {
            throw new ContentToolException(
                "content.event.position",
                FormattableString.Invariant(
                    $"An event needs a tile inside the map and 1 to {EventPlacement.MaxTiles} tiles a side."
                )
            );
        }

        var placement = new EventPlacement(
            Guid.CreateVersion7(),
            new ContentId<EventDefinition>(eventId),
            new TilePosition(x, y),
            width,
            height
        );
        return ApplyEdits([new SetEventPlacementEdit(mapId, placement)]);
    }

    /// <summary>Removes the event copies that cover a tile.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X.</param>
    /// <param name="y">The tile Y.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No event covers the tile.</exception>
    public ContentEditResult RemoveEvent(MapId mapId, int x, int y)
    {
        ImmutableArray<WorkspaceEdit> edits =
        [
            .. RequireMap(mapId)
                .Definition.Events.Where(placement =>
                    x >= placement.Position.X
                    && x < placement.Position.X + placement.Width
                    && y >= placement.Position.Y
                    && y < placement.Position.Y + placement.Height
                )
                .Select(placement => (WorkspaceEdit)new RemoveEventPlacementEdit(mapId, placement.Key)),
        ];
        return edits.IsEmpty
            ? throw new ContentToolException(
                "content.event.not-found",
                FormattableString.Invariant($"No event covers {x},{y}.")
            )
            : ApplyEdits(edits);
    }

    /// <summary>Places an NPC definition on a free map tile and writes its tile mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="npcId">The NPC definition identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="respawnSeconds">A non-negative respawn override, or <see langword="null"/> to inherit.</param>
    /// <param name="worldX">The exact world X position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <param name="worldY">The exact world Y position inside the tile, or <see langword="null"/> for the tile center.</param>
    /// <param name="radius">How many tiles around the tile the NPCs appear in.</param>
    /// <param name="count">How many are kept alive by day.</param>
    /// <param name="nightCount">How many are kept alive by night, or <see langword="null"/> for as many as by day.</param>
    /// <param name="also">Other kinds that appear there too, each an NPC id with an optional <c>:weight</c>.</param>
    /// <param name="nightX">The tile X the NPC walks to at night.</param>
    /// <param name="nightY">The tile Y the NPC walks to at night.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map, NPC, or tile is invalid or already occupied.</exception>
    public ContentEditResult PlaceNpc(
        MapId mapId,
        Guid npcId,
        int x,
        int y,
        int? respawnSeconds = null,
        int? worldX = null,
        int? worldY = null,
        int radius = 0,
        int count = 1,
        int? nightCount = null,
        IReadOnlyList<string>? also = null,
        int? nightX = null,
        int? nightY = null
    )
    {
        var snapshot = Snapshot;
        var map = RequireMap(mapId);
        if (!snapshot.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(npcId), out _))
        {
            throw new ContentToolException(
                "content.npc.not-found",
                FormattableString.Invariant($"No NPC definition with id '{npcId:D}' exists.")
            );
        }

        var position = new TilePosition(x, y);
        if (!map.Definition.Bounds.Contains(position))
        {
            throw new ContentToolException(
                "content.map.position-outside",
                FormattableString.Invariant($"The tile {x},{y} is outside the map bounds.")
            );
        }

        if (MapToolEdits.FindNpc(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"An NPC placement already exists at {x},{y}.")
            );
        }

        if (MapToolEdits.FindSpawn(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"A spawn already exists at {x},{y}.")
            );
        }

        if (worldX is null != worldY is null)
        {
            throw new ContentToolException(
                "content.map.world-position",
                "Give both worldX and worldY, or neither to use the tile center."
            );
        }

        var others = new List<SpawnChoice>();
        foreach (var entry in also ?? [])
        {
            var parts = entry.Split(':', 2);
            var weight = 1;
            if (
                !Guid.TryParse(parts[0], out var other)
                || !snapshot.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(other), out _)
                || (parts.Length == 2 && !int.TryParse(parts[1], out weight))
            )
            {
                throw new ContentToolException(
                    "content.npc.not-found",
                    FormattableString.Invariant($"'{entry}' is not an existing NPC id with an optional :weight.")
                );
            }

            others.Add(new SpawnChoice(new ContentId<NpcDefinition>(other), weight));
        }

        NpcPlacement placement;
        try
        {
            placement = new NpcPlacement(
                new ContentId<NpcDefinition>(npcId),
                position,
                respawnSeconds ?? NpcPlacement.InheritedRespawnSeconds,
                worldX is { } wx && worldY is { } wy ? new CryBits.Core.Math.WorldPosition(wx, wy) : null
            )
            {
                NightPosition = nightX is { } atX && nightY is { } atY ? new TilePosition(atX, atY) : null,
                Radius = radius,
                Count = count,
                NightCount = nightCount,
                Others = [.. others],
            };
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new ContentToolException("content.map.respawn-invalid", exception.Message, exception);
        }

        return ApplyEdits(MapToolEdits.AddNpc(map, placement));
    }

    /// <summary>Places a player or event spawn on a free map tile and writes its tile mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <param name="kind">The spawn kind; use <see cref="SpawnKind.Player"/> or <see cref="SpawnKind.Event"/>.</param>
    /// <param name="facing">The starting facing direction.</param>
    /// <param name="spawnId">An optional map-local spawn id; otherwise the next free id is assigned.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The map or tile is invalid, occupied, or the spawn kind is not allowed.</exception>
    public ContentEditResult PlaceSpawn(
        MapId mapId,
        int x,
        int y,
        SpawnKind kind = SpawnKind.Player,
        Direction facing = Direction.Down,
        int? spawnId = null
    )
    {
        if (kind is not (SpawnKind.Player or SpawnKind.Event))
        {
            throw new ContentToolException(
                "content.map.spawn-kind",
                "A spawn tool places a player or event spawn; use place_npc for an NPC placement."
            );
        }

        if (!Enum.IsDefined(facing))
        {
            throw new ContentToolException("content.map.facing", $"'{facing}' is not a facing direction.");
        }

        var map = RequireMap(mapId);
        var position = new TilePosition(x, y);
        if (!map.Definition.Bounds.Contains(position))
        {
            throw new ContentToolException(
                "content.map.position-outside",
                FormattableString.Invariant($"The tile {x},{y} is outside the map bounds.")
            );
        }

        if (MapToolEdits.FindSpawn(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"A spawn already exists at {x},{y}.")
            );
        }

        if (MapToolEdits.FindNpc(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"An NPC placement already hosts {x},{y}.")
            );
        }

        var id = spawnId ?? MapToolEdits.NextSpawnId(map.Definition);
        if (id < 0)
        {
            throw new ContentToolException("content.map.spawn-id", "A spawn identifier must be non-negative.");
        }

        if (spawnId is not null && map.Definition.Spawns.Any(spawn => spawn.Id == id))
        {
            throw new ContentToolException(
                "content.map.spawn-exists",
                FormattableString.Invariant($"A spawn with identifier {id} already exists.")
            );
        }

        var spawn = new SpawnPoint(id, position, facing, kind);
        return ApplyEdits(MapToolEdits.AddSpawn(map, spawn));
    }

    /// <summary>Chooses whether each party or player gets their own copy of a map.</summary>
    /// <param name="mapId">The map.</param>
    /// <param name="copies">Who gets a copy.</param>
    /// <param name="resetSeconds">The wait before an empty copy closes; <see langword="null"/> for one minute.</param>
    /// <returns>The edit result.</returns>
    public ContentEditResult SetMapCopies(MapId mapId, MapCopies copies, int? resetSeconds = null)
    {
        if (!Enum.IsDefined(copies) || resetSeconds is < 0 or > MapCopyRule.MaxResetSeconds)
        {
            throw new ContentToolException(
                "content.map.copies",
                "Use shared, party or player, and a wait of 0 to 86400 seconds."
            );
        }

        _ = RequireMap(mapId);
        return ApplyEdits([new SetMapCopyEdit(mapId, new MapCopyRule(copies, resetSeconds))]);
    }

    /// <summary>Sets whether a map shows the corner minimap, and optionally an image to draw instead of its tiles.</summary>
    /// <param name="mapId">The map.</param>
    /// <param name="enabled">Whether the minimap is shown on this map.</param>
    /// <param name="picture">An optional texture asset drawn instead of the map's tiles.</param>
    /// <param name="fog">Whether places a character has not been to are covered.</param>
    /// <returns>The edit result.</returns>
    public ContentEditResult SetMapMinimap(MapId mapId, bool enabled, AssetId? picture = null, bool fog = true)
    {
        var map = RequireMap(mapId);
        var updated = map.Definition with { Minimap = new MapMinimap(enabled, picture, fog) };
        return ApplyEdits([new SetMapEdit(mapId, updated)]);
    }

    /// <summary>Adds a directed warp from one map tile to a tile on another map.</summary>
    /// <param name="mapId">The source map identity.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <param name="targetMapId">The destination map identity.</param>
    /// <param name="targetX">The destination tile X coordinate.</param>
    /// <param name="targetY">The destination tile Y coordinate.</param>
    /// <param name="facing">The facing applied after the warp.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">A map, tile, or warp is invalid or already authored.</exception>
    public ContentEditResult PlaceWarp(
        MapId mapId,
        int x,
        int y,
        MapId targetMapId,
        int targetX,
        int targetY,
        Direction facing = Direction.Down
    )
    {
        if (!Enum.IsDefined(facing))
        {
            throw new ContentToolException("content.map.facing", $"'{facing}' is not a facing direction.");
        }

        var snapshot = Snapshot;
        var map = RequireMap(mapId);
        if (!snapshot.Maps.TryGet(targetMapId, out var targetMap))
        {
            throw new ContentToolException(
                "content.map.not-found",
                FormattableString.Invariant($"No map with id '{targetMapId.Value:D}' exists.")
            );
        }

        var from = new TilePosition(x, y);
        if (!map.Definition.Bounds.Contains(from))
        {
            throw new ContentToolException(
                "content.map.position-outside",
                FormattableString.Invariant($"The warp source tile {x},{y} is outside the map bounds.")
            );
        }

        var destination = new TilePosition(targetX, targetY);
        if (!targetMap.Definition.Bounds.Contains(destination))
        {
            throw new ContentToolException(
                "content.map.position-outside",
                FormattableString.Invariant(
                    $"The warp destination tile {targetX},{targetY} is outside target map '{targetMapId.Value:D}' bounds."
                )
            );
        }

        if (MapToolEdits.FindWarp(map.Definition, from) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"A warp already starts at {x},{y}.")
            );
        }

        var warp = new WarpEdge(from, new WarpTarget(targetMapId, destination, facing));
        return ApplyEdits(MapToolEdits.AddWarp(map, warp));
    }

    /// <summary>Removes the NPC placement on one tile and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The tile X coordinate.</param>
    /// <param name="y">The tile Y coordinate.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No NPC placement exists on that tile.</exception>
    public ContentEditResult RemoveNpc(MapId mapId, int x, int y)
    {
        var map = RequireMap(mapId);
        var position = new TilePosition(x, y);
        var placement = MapToolEdits.FindNpc(map.Definition, position)
            ?? throw new ContentToolException(
                "content.map.npc-not-found",
                FormattableString.Invariant($"No NPC placement exists at {x},{y}.")
            );
        return ApplyEdits(MapToolEdits.RemoveNpc(map, placement));
    }

    /// <summary>Removes a named spawn point and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="spawnId">The map-local spawn identifier.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No spawn with that identifier exists.</exception>
    public ContentEditResult RemoveSpawn(MapId mapId, int spawnId)
    {
        var map = RequireMap(mapId);
        SpawnPoint? spawn = null;
        foreach (var candidate in map.Definition.Spawns)
        {
            if (candidate.Id == spawnId)
            {
                spawn = candidate;
                break;
            }
        }

        if (spawn is not { } found)
        {
            throw new ContentToolException(
                "content.map.spawn-not-found",
                FormattableString.Invariant($"No spawn with identifier {spawnId} exists.")
            );
        }

        return ApplyEdits(MapToolEdits.RemoveSpawn(map, found));
    }

    /// <summary>Removes the warp starting on one tile and clears its mirror.</summary>
    /// <param name="mapId">The map identity.</param>
    /// <param name="x">The source tile X coordinate.</param>
    /// <param name="y">The source tile Y coordinate.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">No warp starts on that tile.</exception>
    public ContentEditResult RemoveWarp(MapId mapId, int x, int y)
    {
        var map = RequireMap(mapId);
        var position = new TilePosition(x, y);
        if (MapToolEdits.FindWarp(map.Definition, position) is null)
        {
            throw new ContentToolException(
                "content.map.warp-not-found",
                FormattableString.Invariant($"No warp starts at {x},{y}.")
            );
        }

        return ApplyEdits(MapToolEdits.RemoveWarp(map, position));
    }

    private MapContent RequireMap(MapId mapId)
    {
        if (mapId.IsEmpty || !Snapshot.Maps.TryGet(mapId, out var map))
        {
            throw new ContentToolException(
                "content.map.not-found",
                FormattableString.Invariant($"No map with id '{mapId.Value:D}' exists. Use list_maps to see the ids.")
            );
        }

        return map;
    }

    private static string RequireDisplayName(string? displayName, string what)
    {
        var name = displayName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ContentToolException("content.name.invalid", $"A {what} requires a non-empty display name.");
        }

        if (name.Length > 120)
        {
            throw new ContentToolException(
                "content.name.invalid",
                $"The {what} display name must be at most 120 characters."
            );
        }

        foreach (var character in name)
        {
            if (char.IsControl(character))
            {
                throw new ContentToolException(
                    "content.name.invalid",
                    $"The {what} display name must not contain control characters."
                );
            }
        }

        return name;
    }

    private static void RequireMapSize(int width, int height)
    {
        if (width is < 1 or > LargestMapSide || height is < 1 or > LargestMapSide)
        {
            throw new ContentToolException(
                "content.map.size-invalid",
                FormattableString.Invariant(
                    $"A map is 1 to {LargestMapSide} tiles wide and tall, but the size is {width}x{height}."
                )
            );
        }
    }

    private static LocalizationKey UniqueNameKey(string prefix, string displayName, LocalizationSet localization)
    {
        var slug = Slug(displayName, prefix);
        var key = new LocalizationKey(FormattableString.Invariant($"{prefix}.{slug}.name"));
        for (var number = 2; Exists(localization, key); number++)
        {
            key = new LocalizationKey(FormattableString.Invariant($"{prefix}.{slug}-{number}.name"));
        }

        return key;
    }

    private static bool Exists(LocalizationSet localization, LocalizationKey key)
    {
        foreach (var locale in localization.Locales.Values)
        {
            if (locale.Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    private static string Slug(string value, string fallback)
    {
        var builder = new StringBuilder();
        foreach (var letter in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(letter))
            {
                builder.Append(letter);
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }

            if (builder.Length == 32)
            {
                break;
            }
        }

        var slug = builder.ToString().Trim('-');
        return slug.Length == 0 ? fallback : slug;
    }

    private static bool IsBlankPaletteSlot(AssetId asset) => asset.IsEmpty || asset == BlankTileAsset.Id;

    private static int IndexOfAsset(ImmutableArray<AssetId> palette, AssetId asset)
    {
        for (var index = 0; index < palette.Length; index++)
        {
            if (palette[index] == asset)
            {
                return index;
            }
        }

        return -1;
    }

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

    private sealed record AutotileRuleView(
        TilesetDefinition Tileset,
        AutotileDefinition Rule,
        Dictionary<int, TilesetTile> PatternTiles,
        HashSet<(int X, int Y)> PatternCells
    );

    private static List<AutotileRuleView> BuildRules(IEnumerable<TilesetDefinition> tilesets)
    {
        var views = new List<AutotileRuleView>();
        foreach (var tileset in tilesets)
        {
            if (tileset.Autotiles.IsDefaultOrEmpty)
            {
                continue;
            }

            var patternTiles = new Dictionary<int, TilesetTile>();
            foreach (var tile in tileset.Tiles)
            {
                patternTiles.TryAdd(tile.Index, tile);
            }

            foreach (var rule in tileset.Autotiles)
            {
                if (!rule.HasValidTileCount())
                {
                    continue;
                }

                var cells = new HashSet<(int X, int Y)>();
                foreach (var index in rule.Tiles)
                {
                    if (patternTiles.TryGetValue(index, out var tile))
                    {
                        cells.Add((tile.SourceX, tile.SourceY));
                    }
                }

                if (cells.Count > 0)
                {
                    views.Add(new AutotileRuleView(tileset, rule, patternTiles, cells));
                }
            }
        }

        return views;
    }

    private static AutotileRuleView? FindRule(List<AutotileRuleView> rules, TilesetDefinition tileset, string name)
    {
        foreach (var view in rules)
        {
            if (view.Tileset.Id == tileset.Id && string.Equals(view.Rule.Name, name, StringComparison.Ordinal))
            {
                return view;
            }
        }

        return null;
    }

    private static (AutotileRuleView Rule, int Slot)? FindRuleOfTile(
        List<AutotileRuleView> rules,
        MapDefinition definition,
        MapTile? tile
    )
    {
        if (
            tile is not { } value
            || (value.Flags & TileFlags.Autotile) == 0
            || value.AssetIndex >= definition.AssetPalette.Length
        )
        {
            return null;
        }

        var asset = definition.AssetPalette[value.AssetIndex];
        foreach (var view in rules)
        {
            if (view.Tileset.Texture != asset)
            {
                continue;
            }

            if (view.PatternCells.Contains((value.SourceX, value.SourceY)))
            {
                return (view, value.AssetIndex);
            }
        }

        return null;
    }

    private static bool IsRuleMember(
        MapContent map,
        MapDefinition definition,
        TilePosition position,
        MapTileLayer layer,
        AutotileRuleView rule,
        int slot
    )
    {
        if (!definition.Contains(position))
        {
            return false;
        }

        var tile = MapToolEdits.ReadTile(map, position, layer);
        return tile is { } value
            && value.AssetIndex == slot
            && (value.Flags & TileFlags.Autotile) != 0
            && rule.PatternCells.Contains((value.SourceX, value.SourceY));
    }

    private static TilesetTile ResolvePattern(AutotileRuleView rule, byte mask)
    {
        int index;
        try
        {
            index = rule.Rule.ResolveTileIndex(mask);
        }
        catch (InvalidOperationException exception)
        {
            throw new ContentToolException("content.map.autotile-invalid", exception.Message, exception);
        }

        return rule.PatternTiles.TryGetValue(index, out var tile)
            ? tile
            : throw new ContentToolException(
                "content.map.autotile-missing-tile",
                FormattableString.Invariant(
                    $"Autotile '{rule.Rule.Name}' references tileset tile index {index}, which the tileset does not define."
                )
            );
    }
}
