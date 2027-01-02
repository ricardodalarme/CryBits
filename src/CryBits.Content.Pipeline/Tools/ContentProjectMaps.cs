using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Maps;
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

/// <summary>Reads, creates, edits and removes maps in a <see cref="ContentProject"/>.</summary>
internal sealed class ContentProjectMaps
{
    private const int LargestMapSide = 1024;
    private readonly ContentProject _project;
    private readonly ContentVocabulary _effects;

    public ContentProjectMaps(ContentProject project, ContentVocabulary effects)
    {
        _project = project;
        _effects = effects;
    }

    public IReadOnlyList<MapSummary> List()
    {
        var snapshot = _project.Snapshot;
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

    public string ReadJson(MapId mapId)
    {
        var map = RequireMap(mapId);
        return Encoding.UTF8.GetString(MapFile.Write(map, _effects));
    }

    public ContentMapChange Create(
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

        var snapshot = _project.Snapshot;
        var mapId = id ?? ContentToolIds.Derive(FormattableString.Invariant($"{_project.Root}:map:{name}"));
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
            Layers = MapLayer.Defaults,
            AssetPalette = palette,
            Revision = 1,
        };
        var edits = new List<WorkspaceEdit>
        {
            new SetLocalizationEdit(snapshot.Localization.FallbackLocale, nameKey, name),
            new SetMapEdit(definition.Id, definition),
        };
        var result = _project.ApplyEdits(edits);
        return new ContentMapChange(definition.Id, result);
    }

    public ContentEditResult Delete(MapId mapId)
    {
        RequireMap(mapId);
        return _project.ApplyEdits([new SetMapEdit(mapId, null)]);
    }

    public ContentEditResult PaintArea(
        MapId mapId,
        int x,
        int y,
        int width,
        int height,
        string? layerName,
        Guid tilesetId,
        int? tile = null,
        string? autotile = null
    )
    {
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

        var snapshot = _project.Snapshot;
        var map = RequireMap(mapId);
        var definition = map.Definition;
        var layer = string.IsNullOrWhiteSpace(layerName)
            ? definition.Layers.First(static candidate => candidate.Kind == MapLayerKind.Ground)
            : RequireLayer(definition, layerName);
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

        var palette = definition.AssetPalette;
        var slot = IndexOfAsset(palette, tileset.Texture);
        if (slot < 0 && palette.Length >= MapDefinition.MaxAssetPaletteLength)
        {
            throw new ContentToolException("content.map.palette-full", "The map asset palette is full.");
        }

        AutotileDefinition? rule = null;
        ushort sourceX = 0;
        ushort sourceY = 0;
        var flags = TileFlags.None;
        if (hasAutotile)
        {
            rule = MapEditing.FindAutotile(tileset, autotile!)
                ?? throw new ContentToolException(
                    "content.map.autotile-not-found",
                    FormattableString.Invariant(
                        $"Tileset '{tilesetId:D}' has no autotile named '{autotile}'. Autotiles: {(tileset.Autotiles.IsDefaultOrEmpty ? "(none)" : string.Join(", ", tileset.Autotiles.Select(static rule => rule.Name)))}."
                    )
                );
            flags = TileFlags.Autotile;
        }
        else if (tile is { } tileIndex)
        {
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

            (sourceX, sourceY, flags) = ((ushort)source.SourceX, (ushort)source.SourceY, source.Flags);
        }
        else
        {
            throw new ContentToolException("content.map.paint-choice", "A tile index is required.");
        }

        var positions = new List<TilePosition>(checked(width * height));
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                positions.Add(new TilePosition(x + column, y + row));
            }
        }

        var paint = new MapPaint(slot, tileset.Texture, sourceX, sourceY, flags, rule is null ? null : tileset, rule);
        var painted = MapEditing.PaintTiles(map, snapshot.Definitions.Tilesets.Items, layer.Id, positions, paint);
        if (painted.Problem is { } problem)
        {
            throw new ContentToolException(problem.Code, problem.Message);
        }

        return _project.ApplyEdits([.. painted.Edits]);
    }

    public ContentEditResult AddLayer(MapId mapId, string name, MapLayerKind kind)
    {
        var definition = RequireMap(mapId).Definition;
        var layer = MapLayerEditing.New(definition, kind, name ?? throw new ArgumentNullException(nameof(name)));
        return SetLayers(MapLayerEditing.Add(definition, layer));
    }

    public ContentEditResult ChangeLayer(
        MapId mapId,
        string layerName,
        string? newName = null,
        MapLayerKind? kind = null,
        bool? moveUp = null
    )
    {
        var definition = RequireMap(mapId).Definition;
        var layer = RequireLayer(definition, layerName);
        if (!MapLayerEditing.TryUpdate(definition, layer.Id, newName, kind, moveUp, out var updated, out var problem))
        {
            throw new ContentToolException("content.layer.invalid", problem);
        }

        return updated.Layers.SequenceEqual(definition.Layers)
            ? new ContentEditResult(false, [], _project.Validate())
            : SetLayers(updated);
    }

    public ContentEditResult RemoveLayer(MapId mapId, string layerName)
    {
        var map = RequireMap(mapId);
        var layer = RequireLayer(map.Definition, layerName);
        return MapLayerEditing.RemovalProblem(map.Definition, layer.Id) is { } problem
            ? throw new ContentToolException("content.layer.invalid", problem)
            : _project.ApplyEdits([.. MapLayerEditing.Remove(map, layer.Id)]);
    }

    private ContentEditResult SetLayers(MapDefinition definition) =>
        MapLayer.Problem(definition.Layers) is { } problem
            ? throw new ContentToolException("content.layer.invalid", problem)
            : _project.ApplyEdits([MapEditing.SetMap(definition)]);

    private static MapLayer RequireLayer(MapDefinition definition, string name) =>
        definition.Layers.FirstOrDefault(layer =>
            string.Equals(layer.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)
        )
        ?? throw new ContentToolException(
            "content.layer.not-found",
            $"The map has no layer named '{name}'. Layers, bottom to top: {string.Join(", ", definition.DrawOrder().Select(static layer => layer.Name))}."
        );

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

        var edits = MapEditing.SetFloor(map, x, y, width, height, bridge, stairs);
        return edits.IsEmpty ? new ContentEditResult(false, [], _project.Validate()) : _project.ApplyEdits([.. edits]);
    }

    public ContentEditResult PlaceEvent(MapId mapId, Guid eventId, int x, int y, int width = 1, int height = 1)
    {
        var map = RequireMap(mapId);
        if (!_project.Snapshot.Definitions.Events.TryGet(new ContentId<EventDefinition>(eventId), out _))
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
        return _project.ApplyEdits([MapEditing.PlaceEvent(mapId, placement)]);
    }

    public ContentEditResult RemoveEvent(MapId mapId, int x, int y)
    {
        var placements = MapEditing.EventsAt(RequireMap(mapId).Definition, new TilePosition(x, y));
        return placements.IsEmpty
            ? throw new ContentToolException(
                "content.event.not-found",
                FormattableString.Invariant($"No event covers {x},{y}.")
            )
            : _project.ApplyEdits([.. MapEditing.RemoveEvents(mapId, placements)]);
    }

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
        var snapshot = _project.Snapshot;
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

        if (MapEditing.FindNpc(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"An NPC placement already exists at {x},{y}.")
            );
        }

        if (MapEditing.FindSpawn(map.Definition, position) is not null)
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
                worldX is { } wx && worldY is { } wy ? new WorldPosition(wx, wy) : null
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

        return _project.ApplyEdits(MapEditing.AddNpc(map, placement));
    }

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

        if (MapEditing.FindSpawn(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"A spawn already exists at {x},{y}.")
            );
        }

        if (MapEditing.FindNpc(map.Definition, position) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"An NPC placement already hosts {x},{y}.")
            );
        }

        var id = spawnId ?? MapEditing.NextSpawnId(map.Definition);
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
        return _project.ApplyEdits(MapEditing.AddSpawn(map, spawn));
    }

    public ContentEditResult SetCopies(MapId mapId, MapCopies copies, int? resetSeconds = null)
    {
        if (!Enum.IsDefined(copies) || resetSeconds is < 0 or > MapCopyRule.MaxResetSeconds)
        {
            throw new ContentToolException(
                "content.map.copies",
                "Use shared, party or player, and a wait of 0 to 86400 seconds."
            );
        }

        _ = RequireMap(mapId);
        return _project.ApplyEdits([MapEditing.SetMapCopy(mapId, new MapCopyRule(copies, resetSeconds))]);
    }

    public ContentEditResult SetMinimap(MapId mapId, bool enabled, AssetId? picture = null, bool fog = true)
    {
        var map = RequireMap(mapId);
        var updated = map.Definition with { Minimap = new MapMinimap(enabled, picture, fog) };
        return _project.ApplyEdits([MapEditing.SetMap(updated)]);
    }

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

        var snapshot = _project.Snapshot;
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

        if (MapEditing.FindWarp(map.Definition, from) is not null)
        {
            throw new ContentToolException(
                "content.map.tile-occupied",
                FormattableString.Invariant($"A warp already starts at {x},{y}.")
            );
        }

        var warp = new WarpEdge(from, new WarpTarget(targetMapId, destination, facing));
        return _project.ApplyEdits(MapEditing.AddWarp(map, warp));
    }

    public ContentEditResult RemoveNpc(MapId mapId, int x, int y)
    {
        var map = RequireMap(mapId);
        var position = new TilePosition(x, y);
        var placement = MapEditing.FindNpc(map.Definition, position)
            ?? throw new ContentToolException(
                "content.map.npc-not-found",
                FormattableString.Invariant($"No NPC placement exists at {x},{y}.")
            );
        return _project.ApplyEdits(MapEditing.RemoveNpc(map, placement));
    }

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

        return _project.ApplyEdits(MapEditing.RemoveSpawn(map, found));
    }

    public ContentEditResult RemoveWarp(MapId mapId, int x, int y)
    {
        var map = RequireMap(mapId);
        var position = new TilePosition(x, y);
        if (MapEditing.FindWarp(map.Definition, position) is null)
        {
            throw new ContentToolException(
                "content.map.warp-not-found",
                FormattableString.Invariant($"No warp starts at {x},{y}.")
            );
        }

        return _project.ApplyEdits(MapEditing.RemoveWarp(map, position));
    }

    private MapContent RequireMap(MapId mapId)
    {
        if (mapId.IsEmpty || !_project.Snapshot.Maps.TryGet(mapId, out var map))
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
}
