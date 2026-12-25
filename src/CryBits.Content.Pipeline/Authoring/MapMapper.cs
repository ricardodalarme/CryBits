using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// Maps a map authoring document to the immutable map definition plus its authored chunks.
/// </summary>
/// <remarks>
/// The definition's chunk manifest is filled by the map compiler after it encodes and hashes each
/// chunk, so this mapper always leaves <see cref="MapDefinition.Chunks"/> empty. The authoring chunk
/// DTOs travel with the draft because they are not part of the content model.
/// </remarks>
internal static class MapMapper
{
    /// <summary>A map definition and the authoring chunks that populate it.</summary>
    /// <param name="Definition">The mapped definition with an empty chunk manifest.</param>
    /// <param name="Chunks">The authored chunk DTOs in document order.</param>
    /// <param name="RelativePath">The root-relative document path.</param>
    internal sealed record MapDraft(
        MapDefinition Definition,
        ImmutableArray<ChunkDto> Chunks,
        string RelativePath);

    /// <summary>Maps one map document.</summary>
    /// <param name="relativePath">The root-relative document path.</param>
    /// <param name="document">The parsed document.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The draft, or <see langword="null"/> when the document has no usable identity.</returns>
    internal static MapDraft? Map(
        string relativePath,
        MapDocumentDto document,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var source = CompileSources.Document(relativePath);
        var id = AuthoringValues.RequiredGuid(diagnostics, document.Id, source, "id");
        if (id == Guid.Empty)
        {
            return null;
        }

        var definition = new MapDefinition
        {
            Id = new MapId(id),
            // One map is one zone (ADR-073) unless the map names another.
            Zone = new ZoneId(string.IsNullOrWhiteSpace(document.Zone)
                ? id
                : AuthoringValues.RequiredGuid(diagnostics, document.Zone, source, "zone")),
            Name = new LocalizationKey(AuthoringValues.Text(diagnostics, document.Name, source, "name")),
            Bounds = MapBounds(diagnostics, document.Bounds, source),
            FightRule = FightRule(diagnostics, document.FightRule, source),
            Copy = Copy(diagnostics, document.Copies, source),
            Death = Death(diagnostics, document.Death, source),
            Minimap = Minimap(diagnostics, document.Minimap, source),
            Environment = MapEnvironment(diagnostics, document.Environment, source),
            AssetPalette = MapPalette(diagnostics, document.AssetPalette, source),
            Spawns = MapSpawns(diagnostics, document.Spawns, source),
            Npcs = MapNpcs(diagnostics, document.Npcs, source),
            Events = MapEvents(diagnostics, document.Events, source),
            Warps = MapWarps(diagnostics, document.Warps, source),
            Areas = MapAreas(diagnostics, document.Areas, source),
            Revision = AuthoringValues.Int(diagnostics, document.Revision, source, "revision"),
        };

        var chunks = document.Chunks is { Count: > 0 } chunkDtos
            ? ImmutableArray.CreateRange(chunkDtos)
            : [];

        return new MapDraft(definition, chunks, relativePath);
    }

    private static MapCopyRule Copy(CompileDiagnosticBag diagnostics, MapCopiesDto? dto, string source)
    {
        if (dto is null)
        {
            return default;
        }

        var copySource = CompileSources.Entry(source, "copies");
        var kind = MapCopies.Shared;
        if (!string.IsNullOrWhiteSpace(dto.Kind)
            && (!Enum.TryParse(dto.Kind, ignoreCase: true, out kind) || !Enum.IsDefined(kind)))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The kind of copy '{dto.Kind}' is not known."),
                CompileSources.Entry(copySource, "kind"),
                "Use shared, party or player.");
            kind = MapCopies.Shared;
        }

        var seconds = dto.ResetSeconds;
        if (seconds is < 0 or > MapCopyRule.MaxResetSeconds)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The wait before an empty copy closes is 0 to 86400 seconds.",
                CompileSources.Entry(copySource, "resetSeconds"),
                "Type 0 to 86400, or remove it to wait one minute.");
            seconds = null;
        }

        return new MapCopyRule(kind, seconds);
    }

    private static MapDeathRule Death(CompileDiagnosticBag diagnostics, MapDeathDto? dto, string source)
    {
        if (dto is null)
        {
            return default;
        }

        var deathSource = CompileSources.Entry(source, "death");
        if (dto.ExperiencePercent is < 0 or > 100)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The experience a death takes on this map is 0 to 100 percent.",
                CompileSources.Entry(deathSource, "experiencePercent"),
                "Type 0 to 100, or remove it to follow the game's rule.");
        }

        WarpTarget? respawn = dto.Respawn is { } target
            ? new WarpTarget(
                new MapId(AuthoringValues.RequiredGuid(diagnostics, target.Map, deathSource, "respawn.map")),
                MapPosition(diagnostics, target.Position, deathSource, "respawn.position"),
                AuthoringValues.Enum<Direction>(diagnostics, target.Facing, deathSource, "respawn.facing"))
            : null;
        return new MapDeathRule(dto.ExperiencePercent, respawn);
    }

    private static MapMinimap Minimap(CompileDiagnosticBag diagnostics, MapMinimapDto? dto, string source)
    {
        if (dto is null)
        {
            return default;
        }

        var picture = AuthoringValues.OptionalGuid(diagnostics, dto.Picture, source, "minimap.picture");
        return new MapMinimap(
            dto.Enabled ?? true,
            picture is { } id ? new AssetId(id) : null,
            dto.Fog ?? true);
    }

    private static MapFightRule FightRule(CompileDiagnosticBag diagnostics, string? text, string source)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return MapFightRule.Game;
        }

        if (Enum.TryParse<MapFightRule>(text, ignoreCase: true, out var rule) && Enum.IsDefined(rule))
        {
            return rule;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"The map fight rule '{text}' is not known."),
            CompileSources.Entry(source, "fightRule"),
            "Use game, safe or free.");
        return MapFightRule.Game;
    }

    /// <summary>Maps the optional asset palette of a map.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="palette">The authored palette.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <returns>The palette, preserving index positions.</returns>
    internal static ImmutableArray<AssetId> MapPalette(
        CompileDiagnosticBag diagnostics,
        List<string>? palette,
        string source)
    {
        if (palette is null || palette.Count == 0)
        {
            return [];
        }

        var assets = new AssetId[palette.Count];
        for (var i = 0; i < palette.Count; i++)
        {
            var text = palette[i];
            if (text is not null &&
                Guid.TryParseExact(text, "D", out var value) &&
                value == Guid.Empty)
            {
                // Slot zero is the blank tile; an empty identity is a legal "nothing here" entry.
                assets[i] = AssetId.Empty;
                continue;
            }

            assets[i] = new AssetId(AuthoringValues.RequiredGuid(
                diagnostics,
                text,
                CompileSources.Entry(source, FormattableString.Invariant($"assetPalette[{i}]")),
                "assetPalette"));
        }

        return [.. assets];
    }

    private static MapEnvironment MapEnvironment(
        CompileDiagnosticBag diagnostics,
        EnvironmentDto? dto,
        string source)
    {
        var music = AuthoringValues.OptionalGuid(diagnostics, dto?.Music, source, "environment.music");
        var fog = AuthoringValues.OptionalGuid(diagnostics, dto?.FogTexture, source, "environment.fogTexture");
        var darkness = AuthoringValues.Int(diagnostics, dto?.Darkness ?? 0, source, "environment.darkness");
        if (darkness is < 0 or > CryBits.Content.Maps.MapEnvironment.MaxDarkness)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The map darkness is out of range.",
                source,
                "Use a value from 0 (daylight) to 100 (black).");
            darkness = 0;
        }

        var authored = dto?.Weather;
        var old = authored?.ToLowerInvariant() is "rain" or "snow" or "fog" or "storm";
        if (old)
        {
            diagnostics.Warning(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"The weather '{authored}' is from before weathers became definitions, so the map now has none."),
                source,
                "Make a weather in Definitions and choose it for this map.");
        }

        var weather = authored is null || old || string.Equals(authored, "none", StringComparison.OrdinalIgnoreCase)
            ? null
            : AuthoringValues.OptionalGuid(diagnostics, authored, source, "environment.weather");
        var ambient = AuthoringValues.OptionalGuid(diagnostics, dto?.AmbientSound, source, "environment.ambientSound");
        var step = AuthoringValues.OptionalGuid(diagnostics, dto?.StepSound, source, "environment.stepSound");

        return new MapEnvironment(
            music is { } musicValue ? new AssetId(musicValue) : null,
            darkness,
            weather is { } sky ? new ContentId<WeatherDefinition>(sky) : null,
            fog is { } fogValue ? new AssetId(fogValue) : null)
        {
            WeatherChance = Percent(diagnostics, dto?.WeatherChance ?? 100, source, "environment.weatherChance"),
            FogOpacity = Percent(diagnostics, dto?.FogOpacity ?? CryBits.Content.Maps.MapEnvironment.DefaultFogOpacity, source, "environment.fogOpacity"),
            Indoors = dto?.Indoors ?? false,
            AmbientSound = ambient is { } ambientValue ? new AssetId(ambientValue) : null,
            StepSound = step is { } stepValue ? new AssetId(stepValue) : null,
        };
    }

    private static int Percent(CompileDiagnosticBag diagnostics, int value, string source, string field)
    {
        if (value is >= 0 and <= 100)
        {
            return value;
        }

        diagnostics.Error(
            CompileDiagnosticCodes.InvalidValue,
            FormattableString.Invariant($"{field} is out of range."),
            source,
            "Use a value from 0 to 100.");
        return 100;
    }

    private static TileRect MapBounds(
        CompileDiagnosticBag diagnostics,
        RectDto? dto,
        string source) =>
        new(
            AuthoringValues.Int(diagnostics, dto?.X, source, "bounds.x"),
            AuthoringValues.Int(diagnostics, dto?.Y, source, "bounds.y"),
            AuthoringValues.Int(diagnostics, dto?.Width, source, "bounds.width"),
            AuthoringValues.Int(diagnostics, dto?.Height, source, "bounds.height"));

    private static ImmutableArray<SpawnPoint> MapSpawns(
        CompileDiagnosticBag diagnostics,
        List<SpawnDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var spawns = new SpawnPoint[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var spawnSource = CompileSources.Entry(source, FormattableString.Invariant($"spawns[{i}]"));
            spawns[i] = MapSpawn(diagnostics, dtos[i], spawnSource);
        }

        return [.. spawns];
    }

    /// <summary>Maps one authored spawn point.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="dto">The authored spawn.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <returns>The mapped spawn.</returns>
    internal static SpawnPoint MapSpawn(CompileDiagnosticBag diagnostics, SpawnDto? dto, string source) =>
        new(
            AuthoringValues.Int(diagnostics, dto?.Id, source, "id"),
            MapPosition(diagnostics, dto?.Position, source, "position"),
            AuthoringValues.Enum<Direction>(diagnostics, dto?.Facing, source, "facing"),
            AuthoringValues.Enum<SpawnKind>(diagnostics, dto?.Kind, source, "kind"));

    private static ImmutableArray<NpcPlacement> MapNpcs(
        CompileDiagnosticBag diagnostics,
        List<NpcPlacementDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var placements = new NpcPlacement[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var placementSource = CompileSources.Entry(source, FormattableString.Invariant($"npcs[{i}]"));
            var dto = dtos[i];
            try
            {
                placements[i] = new NpcPlacement(
                    new ContentId<CryBits.Content.Definitions.NpcDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, dto?.Npc, placementSource, "npc")),
                    MapPosition(diagnostics, dto?.Position, placementSource, "position"),
                    dto?.RespawnSeconds ?? NpcPlacement.InheritedRespawnSeconds,
                    MapWorldPosition(diagnostics, dto?.Position, placementSource))
                {
                    NightPosition = dto?.NightPosition is { } night
                        ? MapPosition(diagnostics, night, placementSource, "nightPosition")
                        : null,
                    Radius = dto?.Radius ?? 0,
                    Count = dto?.Count ?? 1,
                    NightCount = dto?.NightCount,
                    Weight = dto?.Weight ?? 1,
                    Others =
                    [
                        .. (dto?.Others ?? []).Select(other => new SpawnChoice(
                            new ContentId<CryBits.Content.Definitions.NpcDefinition>(
                                AuthoringValues.RequiredGuid(diagnostics, other?.Npc, placementSource, "others.npc")),
                            other?.Weight ?? 1)),
                    ],
                };
            }
            catch (ArgumentOutOfRangeException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    "The NPC placement is invalid.",
                    placementSource,
                    "Use -1 to inherit the definition's respawn delay or a non-negative override.");
                placements[i] = new NpcPlacement(
                    new ContentId<CryBits.Content.Definitions.NpcDefinition>(
                        AuthoringValues.RequiredGuid(diagnostics, dto?.Npc, placementSource, "npc")),
                    MapPosition(diagnostics, dto?.Position, placementSource, "position"));
            }
        }

        return [.. placements];
    }

    private static ImmutableArray<WarpEdge> MapWarps(
        CompileDiagnosticBag diagnostics,
        List<WarpDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var warps = new WarpEdge[dtos.Count];
        for (var i = 0; i < dtos.Count; i++)
        {
            var warpSource = CompileSources.Entry(source, FormattableString.Invariant($"warps[{i}]"));
            var dto = dtos[i];
            warps[i] = new WarpEdge(
                MapPosition(diagnostics, dto?.From, warpSource, "from"),
                new WarpTarget(
                    new MapId(AuthoringValues.RequiredGuid(diagnostics, dto?.Target?.Map, warpSource, "target.map")),
                    MapPosition(diagnostics, dto?.Target?.Position, warpSource, "target.position"),
                    AuthoringValues.Enum<Direction>(diagnostics, dto?.Target?.Facing, warpSource, "target.facing")),
                MapConditions(diagnostics, dto?.Conditions, warpSource, "conditions"));
        }

        return [.. warps];
    }

    private static ImmutableArray<EventPlacement> MapEvents(
        CompileDiagnosticBag diagnostics,
        List<EventPlacementDto>? dtos,
        string source)
    {
        if (dtos is not { Count: > 0 })
        {
            return [];
        }

        var placements = ImmutableArray.CreateBuilder<EventPlacement>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var at = CompileSources.Entry(source, FormattableString.Invariant($"events[{i}]"));
            var dto = dtos[i];
            var key = AuthoringValues.RequiredGuid(diagnostics, dto?.Key, at, "key");
            var definition = AuthoringValues.RequiredGuid(diagnostics, dto?.Event, at, "event");
            var width = dto?.Width ?? 1;
            var height = dto?.Height ?? 1;
            if (width is < 1 or > EventPlacement.MaxTiles || height is < 1 or > EventPlacement.MaxTiles)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant($"An event covers 1 to {EventPlacement.MaxTiles} tiles on each side."),
                    at,
                    "Change 'width' and 'height'.");
                continue;
            }

            if (key != Guid.Empty)
            {
                placements.Add(new EventPlacement(
                    key,
                    new ContentId<CryBits.Content.Definitions.EventDefinition>(definition),
                    MapPosition(diagnostics, dto?.Position, at, "position"),
                    width,
                    height));
            }
        }

        return placements.ToImmutable();
    }

    private static ImmutableArray<MapArea> MapAreas(
        CompileDiagnosticBag diagnostics,
        List<AreaDto>? dtos,
        string source)
    {
        if (dtos is null || dtos.Count == 0)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<MapArea>(dtos.Count);
        for (var i = 0; i < dtos.Count; i++)
        {
            var areaSource = CompileSources.Entry(source, FormattableString.Invariant($"areas[{i}]"));
            var dto = dtos[i];
            var id = AuthoringValues.Int(diagnostics, dto?.Id, areaSource, "id");
            var kind = AuthoringValues.Enum<MapAreaKind>(diagnostics, dto?.Kind, areaSource, "kind");
            var rect = new WorldRect(
                AuthoringValues.Int(diagnostics, dto?.Rect?.X, areaSource, "rect.x"),
                AuthoringValues.Int(diagnostics, dto?.Rect?.Y, areaSource, "rect.y"),
                AuthoringValues.Int(diagnostics, dto?.Rect?.Width, areaSource, "rect.width"),
                AuthoringValues.Int(diagnostics, dto?.Rect?.Height, areaSource, "rect.height"));
            if (id < 1 || rect.IsEmpty)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    FormattableString.Invariant(
                        $"The area {i} needs identifier 1 or greater and a positive world rectangle."),
                    areaSource,
                    "Give the area a positive id and a positive width and height.");
                continue;
            }

            WarpTarget? warp = null;
            if (dto?.Warp is { } target)
            {
                warp = new WarpTarget(
                    new MapId(AuthoringValues.RequiredGuid(diagnostics, target.Map, areaSource, "warp.map")),
                    MapPosition(diagnostics, target.Position, areaSource, "warp.position"),
                    AuthoringValues.Enum<Direction>(diagnostics, target.Facing, areaSource, "warp.facing"));
            }

            builder.Add(new MapArea(
                id,
                kind,
                rect,
                AuthoringValues.OptionalText(dto?.Name),
                AuthoringValues.OptionalText(dto?.Trigger),
                warp,
                MapConditions(diagnostics, dto?.Conditions, areaSource, "conditions")));
        }

        return builder.ToImmutable();
    }

    /// <summary>Maps an authored tile position.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="dto">The authored position.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <param name="field">The field name.</param>
    /// <returns>The tile position.</returns>
    internal static TilePosition MapPosition(
        CompileDiagnosticBag diagnostics,
        PositionDto? dto,
        string source,
        string field) =>
        new(
            AuthoringValues.Int(diagnostics, dto?.X, source, FormattableString.Invariant($"{field}.x")),
            AuthoringValues.Int(diagnostics, dto?.Y, source, FormattableString.Invariant($"{field}.y")));

    /// <summary>Maps the optional exact world position inside an authored tile position.</summary>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <param name="dto">The authored position.</param>
    /// <param name="source">The diagnostic source.</param>
    /// <returns>The world position, or <see langword="null"/> when the position is tile-centered.</returns>
    internal static WorldPosition? MapWorldPosition(
        CompileDiagnosticBag diagnostics,
        PositionDto? dto,
        string source)
    {
        if (dto?.WorldX is null && dto?.WorldY is null)
        {
            return null;
        }

        if (dto.WorldX is null || dto.WorldY is null)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The world position needs both 'worldX' and 'worldY'.",
                source,
                "Give both world coordinates, or omit both to use the tile center.");
            return null;
        }

        return new WorldPosition(
            AuthoringValues.Int(diagnostics, dto.WorldX, source, "position.worldX"),
            AuthoringValues.Int(diagnostics, dto.WorldY, source, "position.worldY"));
    }

    private static ImmutableArray<Condition> MapConditions(
        CompileDiagnosticBag diagnostics,
        List<System.Text.Json.JsonElement>? entries,
        string source,
        string field)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }

        var builder = ImmutableArray.CreateBuilder<Condition>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            if (ConditionJson.TryReadOne(entries[i], 0, out var condition, out var error))
            {
                builder.Add(condition!);
            }
            else
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidValue,
                    error ?? "Invalid condition.",
                    CompileSources.Entry(source, FormattableString.Invariant($"{field}[{i}]")),
                    "Fix the condition object or remove it.");
            }
        }

        return builder.MoveToImmutable();
    }
}
