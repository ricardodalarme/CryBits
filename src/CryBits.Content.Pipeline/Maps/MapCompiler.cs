using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Maps;

/// <summary>One encoded chunk payload in manifest order.</summary>
/// <param name="Coord">The chunk coordinate.</param>
/// <param name="Payload">The canonical encoded payload.</param>
internal readonly record struct CompiledMapChunk(ChunkCoord Coord, byte[] Payload);

/// <summary>A published map and the encoded payloads that belong to it.</summary>
/// <param name="Content">The map content with a manifest derived from the payloads.</param>
/// <param name="Payloads">The encoded payloads in manifest order.</param>
internal sealed record CompiledMap(MapContent Content, ImmutableArray<CompiledMapChunk> Payloads);

/// <summary>
/// Compiles authored map documents into published map content and canonical chunk payloads.
/// </summary>
/// <remarks>
/// <para>
/// The compiler materializes the per-tile <see cref="TileAttribute.Spawn"/> and
/// <see cref="TileAttribute.Warp"/> mirror from the authored spawn, NPC, and warp collections, because
/// those collections are the authoritative record. Authored tile attributes are merged first and the
/// mirror always wins on the same tile.
/// </para>
/// <para>
/// Every palette index is checked against <see cref="MapDefinition.AssetPalette"/> before a chunk is
/// encoded. An empty chunk is omitted from both the manifest and the payload list instead of being
/// stored as a dense zero chunk.
/// </para>
/// </remarks>
internal static class MapCompiler
{
    /// <summary>Compiles one map draft.</summary>
    /// <param name="draft">The mapped authoring document.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The compiled map, or <see langword="null"/> when it cannot be represented.</returns>
    internal static CompiledMap? Compile(MapMapper.MapDraft draft, CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var definition = draft.Definition;
        var mapSource = CompileSources.Map(definition.Id.Value);
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var payloads = new List<CompiledMapChunk>();
        var entries = ImmutableArray.CreateBuilder<ChunkEntry>();
        var seen = new HashSet<ChunkCoord>();

        foreach (var dto in draft.Chunks)
        {
            var coord = ReadCoord(dto, draft.RelativePath, diagnostics);
            if (coord is not { } chunkCoord)
            {
                continue;
            }

            var chunkSource = CompileSources.Chunk(definition.Id.Value, chunkCoord.X, chunkCoord.Y);
            if (!seen.Add(chunkCoord))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateChunk,
                    FormattableString.Invariant($"The chunk '{chunkCoord.X},{chunkCoord.Y}' is authored twice."),
                    chunkSource,
                    "Keep one chunk document per coordinate.");
                continue;
            }

            var ground = MapLayer(dto?.Ground, chunkSource, diagnostics);
            var fringe = MapLayer(dto?.Fringe, chunkSource, diagnostics);
            var collision = MapCollision(dto?.Collision, chunkSource, diagnostics);
            var attributes = MapAttributes(dto?.Attributes, chunkSource, diagnostics);

            ApplyMirror(definition, chunkCoord, attributes);

            if (ground.IsEmpty && fringe.IsEmpty && collision.Count == 0 && attributes.Count == 0)
            {
                continue;
            }

            ValidatePalette(definition, chunkCoord, ground, "ground", diagnostics);
            ValidatePalette(definition, chunkCoord, fringe, "fringe", diagnostics);

            byte[] payload;
            try
            {
                payload = MapChunkCodec.Encode(
                    chunkCoord,
                    definition.Revision,
                    ground,
                    fringe,
                    collision,
                    attributes.ToImmutable());
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidChunk,
                    "The chunk cannot be encoded.",
                    chunkSource,
                    "Correct the chunk layers, collision, or attributes and recompile.");
                continue;
            }

            var chunk = new MapChunk(
                chunkCoord,
                definition.Revision,
                ContentHash.From(payload),
                ground,
                fringe,
                collision,
                attributes.ToImmutable());
            chunks.Add(chunkCoord, chunk);
            payloads.Add(new CompiledMapChunk(chunkCoord, payload));
        }

        payloads.Sort(static (left, right) => left.Coord.X != right.Coord.X
            ? left.Coord.X.CompareTo(right.Coord.X)
            : left.Coord.Y.CompareTo(right.Coord.Y));

        var sortedEntries = new ChunkEntry[chunks.Count];
        var entryIndex = 0;
        foreach (var pair in chunks)
        {
            sortedEntries[entryIndex++] = new ChunkEntry(pair.Key, pair.Value.Hash);
        }

        var published = definition with { Chunks = new ChunkIndex(sortedEntries) };
        var content = new MapContent(published, chunks.ToImmutable());
        if (!content.TryValidateManifest(out var manifestError))
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant($"The chunk manifest is inconsistent: {manifestError}"),
                mapSource,
                "Recompile the map; a manifest is derived from its payloads.");
            return null;
        }

        return new CompiledMap(content, [.. payloads]);
    }

    private static ChunkCoord? ReadCoord(
        ChunkDto? dto,
        string relativePath,
        CompileDiagnosticBag diagnostics)
    {
        var source = CompileSources.Document(relativePath);
        var x = AuthoringValues.Int(diagnostics, dto?.X, source, "chunks[].x");
        var y = AuthoringValues.Int(diagnostics, dto?.Y, source, "chunks[].y");
        return dto?.X is null || dto.Y is null ? null : new ChunkCoord(x, y);
    }

    private static TileLayer MapLayer(
        LayerDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto?.AssetIndex is not { Count: > 0 } assetIndices)
        {
            return TileLayer.Empty;
        }

        if (assetIndices.Count != TileLayer.Length)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant(
                    $"A chunk layer must carry exactly {TileLayer.Length} asset indices, but it carries {assetIndices.Count}."),
                source,
                "Pad the layer arrays to 1024 entries or omit the layer.");
            return TileLayer.Empty;
        }

        var sourceX = ToOffsets(dto.SourceX, source, "sourceX", diagnostics);
        var sourceY = ToOffsets(dto.SourceY, source, "sourceY", diagnostics);
        var flags = ToFlags(dto.Flags, source, diagnostics);

        return new TileLayer(
            ImmutableArray.CreateRange(assetIndices),
            sourceX,
            sourceY,
            flags);
    }

    private static ImmutableArray<ushort> ToOffsets(
        List<ushort>? values,
        string source,
        string field,
        CompileDiagnosticBag diagnostics)
    {
        if (values is null)
        {
            return ImmutableArray.Create(new ushort[TileLayer.Length]);
        }

        if (values.Count != TileLayer.Length)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant(
                    $"The layer field '{field}' must carry {TileLayer.Length} entries, but it carries {values.Count}."),
                source,
                "Pad the layer arrays to 1024 entries or omit the layer.");
            return ImmutableArray.Create(new ushort[TileLayer.Length]);
        }

        return ImmutableArray.CreateRange(values);
    }

    private static ImmutableArray<TileFlags> ToFlags(
        List<string>? values,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (values is null)
        {
            return ImmutableArray.Create(new TileFlags[TileLayer.Length]);
        }

        if (values.Count != TileLayer.Length)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant(
                    $"The layer field 'flags' must carry {TileLayer.Length} entries, but it carries {values.Count}."),
                source,
                "Pad the layer arrays to 1024 entries or omit the layer.");
            return ImmutableArray.Create(new TileFlags[TileLayer.Length]);
        }

        var flags = new TileFlags[TileLayer.Length];
        for (var i = 0; i < values.Count; i++)
        {
            var text = values[i];
            if (text is null || text.Length == 0 || string.Equals(text, "none", StringComparison.OrdinalIgnoreCase))
            {
                flags[i] = TileFlags.None;
                continue;
            }

            if (AuthoringValues.TryParseEnum<TileFlags>(text, out var flag))
            {
                flags[i] = flag;
                continue;
            }

            if (TryParseCombinedFlags(text, out var combined))
            {
                flags[i] = combined;
                continue;
            }

            diagnostics.Error(
                CompileDiagnosticCodes.UnknownEnum,
                FormattableString.Invariant($"The tile flag '{text}' is not defined by the content model."),
                source,
                FormattableString.Invariant($"Use one of: {string.Join(", ", Enum.GetNames<TileFlags>())}."));
            flags[i] = TileFlags.None;
        }

        return ImmutableArray.Create(flags);
    }

    /// <summary>Parses a comma-separated list of tile flag names.</summary>
    private static bool TryParseCombinedFlags(string text, out TileFlags flags)
    {
        flags = TileFlags.None;
        if (!text.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!AuthoringValues.TryParseEnum<TileFlags>(part, out var single))
            {
                flags = TileFlags.None;
                return false;
            }

            flags |= single;
        }

        return true;
    }

    private static CollisionMask MapCollision(
        CollisionDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        var mask = CollisionMask.Empty;
        if (dto?.Blocked is not { Count: > 0 } blocked)
        {
            return mask;
        }

        foreach (var tile in blocked)
        {
            if (tile is null || tile.X is not { } x || tile.Y is not { } y)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidChunk,
                    "A blocked tile entry requires x and y coordinates.",
                    source,
                    "Give every blocked tile a chunk-local x and y.");
                continue;
            }

            if ((uint)x >= TileGeometry.ChunkSizeInTiles || (uint)y >= TileGeometry.ChunkSizeInTiles)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidChunk,
                    FormattableString.Invariant(
                        $"The blocked tile '{x},{y}' is outside the 32x32 chunk."),
                    source,
                    "Use chunk-local coordinates from 0 through 31.");
                continue;
            }

            mask = mask.WithBlocked(x, y, true);
        }

        return mask;
    }

    private static ImmutableDictionary<int, TileAttribute>.Builder MapAttributes(
        List<AttributeDto>? dtos,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        if (dtos is null)
        {
            return attributes;
        }

        for (var i = 0; i < dtos.Count; i++)
        {
            var dto = dtos[i];
            var index = ReadLocalIndex(dto, source, diagnostics);
            if (index is not { } localIndex)
            {
                continue;
            }

            TileAttribute attribute;
            try
            {
                var warp = dto.Warp is { } warpDto
                    ? new WarpTarget(
                        new CryBits.Core.Ids.MapId(AuthoringValues.RequiredGuid(
                            diagnostics,
                            warpDto.Map,
                            source,
                            "attributes[].warp.map")),
                        MapMapper.MapPosition(diagnostics, warpDto.Position, source, "attributes[].warp.position"),
                        AuthoringValues.Enum<Direction>(diagnostics, warpDto.Facing, source, "attributes[].warp.facing"))
                    : (WarpTarget?)null;

                var spawn = dto.Spawn is { } spawnDto
                    ? MapMapper.MapSpawn(diagnostics, spawnDto, source)
                    : (SpawnPoint?)null;

                attribute = new TileAttribute
                {
                    Blocked = dto.Blocked ?? false,
                    Warp = warp,
                    Spawn = spawn,
                    Light = dto.Light ?? 0,
                    LightColor = dto.LightColor is { } color
                        ? DefinitionMapper.MapColor(diagnostics, color, source)
                        : null,
                    LightFlickers = dto.LightFlickers ?? false,
                    Trigger = AuthoringValues.OptionalText(dto.Trigger),
                };
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidChunk,
                    "The tile attribute is invalid.",
                    source,
                    "Correct the attribute fields and recompile.");
                continue;
            }

            attributes[localIndex] = attribute;
        }

        return attributes;
    }

    private static int? ReadLocalIndex(
        AttributeDto? dto,
        string source,
        CompileDiagnosticBag diagnostics)
    {
        if (dto?.X is not { } x || dto.Y is not { } y)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                "A tile attribute requires x and y coordinates.",
                source,
                "Give every attribute a chunk-local x and y.");
            return null;
        }

        if ((uint)x >= TileGeometry.ChunkSizeInTiles || (uint)y >= TileGeometry.ChunkSizeInTiles)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant($"The attribute tile '{x},{y}' is outside the 32x32 chunk."),
                source,
                "Use chunk-local coordinates from 0 through 31.");
            return null;
        }

        return TileGeometry.LocalIndex(x, y);
    }

    private static void ApplyMirror(
        MapDefinition definition,
        ChunkCoord coord,
        ImmutableDictionary<int, TileAttribute>.Builder attributes)
    {
        foreach (var spawn in definition.Spawns)
        {
            if (TileGeometry.ChunkOf(spawn.Position) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(spawn.Position);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty)
                with { Spawn = spawn };
        }

        foreach (var placement in definition.Npcs)
        {
            if (TileGeometry.ChunkOf(placement.Position) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(placement.Position);
            var spawn = new SpawnPoint(0, placement.Position, Direction.Down, SpawnKind.Npc);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty)
                with { Spawn = spawn };
        }

        foreach (var warp in definition.Warps)
        {
            if (TileGeometry.ChunkOf(warp.From) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(warp.From);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty)
                with { Warp = warp.Target };
        }
    }

    private static void ValidatePalette(
        MapDefinition definition,
        ChunkCoord coord,
        TileLayer layer,
        string layerName,
        CompileDiagnosticBag diagnostics)
    {
        if (layer.IsEmpty)
        {
            return;
        }

        for (var i = 0; i < layer.AssetIndex.Length; i++)
        {
            var index = layer.AssetIndex[i];
            if (definition.IsValidAssetIndex(index))
            {
                continue;
            }

            diagnostics.Error(
                CompileDiagnosticCodes.InvalidPalette,
                FormattableString.Invariant(
                    $"The {layerName} layer references palette index {index} at local tile {i}, but the palette has {definition.AssetPaletteLength} entries. Content validation reports the same condition as content.reference.invalid-palette-index."),
                CompileSources.Chunk(definition.Id.Value, coord.X, coord.Y),
                "Add the asset to the map palette or correct the layer index.");
            return;
        }
    }
}
