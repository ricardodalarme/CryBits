using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Serialization;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>One map file as read: the map record and its tile chunks.</summary>
/// <param name="Definition">The record, with an empty chunk manifest.</param>
/// <param name="Chunks">The chunks in file order.</param>
/// <param name="RelativePath">The root-relative path of the file.</param>
internal sealed record MapSource(MapDefinition Definition, ImmutableArray<ChunkSource> Chunks, string RelativePath);

/// <summary>The tiles of one chunk, before the compiler adds what the map record mirrors onto them.</summary>
/// <param name="Coord">The chunk coordinate.</param>
/// <param name="Tiles">The painted layers by layer id.</param>
/// <param name="Collision">The blocked tiles.</param>
/// <param name="Attributes">The authored attributes by local index.</param>
internal sealed record ChunkSource(
    ChunkCoord Coord,
    ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles,
    CollisionMask Collision,
    ImmutableDictionary<int, TileAttribute> Attributes
);

/// <summary>
/// A map file: <see cref="MapDefinition"/> as <see cref="ContentJson"/> writes it, plus <c>chunks</c> with one
/// line per row of tiles, so painting a tile changes one line.
/// </summary>
internal static class MapFile
{
    private const string Chunks = "chunks";
    private const int Width = TileGeometry.ChunkSizeInTiles;

    internal static byte[] Write(MapContent map, Definitions.ContentVocabulary vocabulary)
    {
        var head = JsonSerializer.SerializeToNode(map.Definition, ContentJson.Options(vocabulary))!;
        // Only the outer brace comes off: the last property may itself be an object.
        var text = Encoding.UTF8.GetString(ProjectFolder.Serialize(head)).TrimEnd('\n')[..^1].TrimEnd('\n');
        var chunks = map
            .Chunks.Values.OrderBy(static chunk => chunk.Coord.X)
            .ThenBy(static chunk => chunk.Coord.Y)
            .Select(chunk => Chunk(map.Definition, chunk, vocabulary))
            .ToArray();
        var body = chunks.Length == 0 ? "[]" : $"[\n{string.Join(",\n", chunks)}\n  ]";
        return Encoding.UTF8.GetBytes($"{text},\n  \"{Chunks}\": {body}\n}}\n");
    }

    /// <summary>Reads one file, reporting what cannot be read.</summary>
    internal static MapSource? Read(
        byte[] bytes,
        string relativePath,
        CompileDiagnosticBag diagnostics,
        Definitions.ContentVocabulary vocabulary
    )
    {
        var source = CompileSources.Document(relativePath);
        if (!AuthoringJson.HasValidSyntax(bytes, source, diagnostics))
        {
            return null;
        }

        var text = bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes;
        if (JsonNode.Parse(text) is not JsonObject document)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "A map file is a JSON object.",
                source,
                "Replace the document with a JSON object."
            );
            return null;
        }

        var chunks = document[Chunks];
        document.Remove(Chunks);

        // One map is one zone (ADR-073) unless the map names another.
        if (!document.ContainsKey("zone") && document["id"] is { } own)
        {
            document["zone"] = own.DeepClone();
        }

        if (!TryRead(document, source, diagnostics, vocabulary, out MapDefinition? definition))
        {
            return null;
        }

        if (definition.Id.IsEmpty)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                "The field 'id' is required.",
                source,
                "Give the map its own GUID."
            );
            return null;
        }

        var read = ImmutableArray.CreateBuilder<ChunkSource>();
        if (chunks is JsonArray list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var at = CompileSources.Entry(relativePath, FormattableString.Invariant($"chunks[{i}]"));
                if (ReadChunk(list[i], at, diagnostics, vocabulary) is { } chunk)
                {
                    read.Add(chunk);
                }
            }
        }
        else if (chunks is not null)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "'chunks' is a list.",
                source,
                "Write \"chunks\": [ ... ]."
            );
        }

        return new MapSource(definition, read.ToImmutable(), relativePath);
    }

    private static bool TryRead<T>(
        JsonNode? node,
        string source,
        CompileDiagnosticBag diagnostics,
        Definitions.ContentVocabulary vocabulary,
        [NotNullWhen(true)] out T? value
    )
        where T : class
    {
        using var element = JsonDocument.Parse(node?.ToJsonString() ?? "null");
        if (DefinitionJson.ReadValue(element.RootElement, typeof(T), source, vocabulary, diagnostics) is T read)
        {
            value = read;
            return true;
        }

        value = null;
        return false;
    }

    private static ChunkSource? ReadChunk(
        JsonNode? node,
        string source,
        CompileDiagnosticBag diagnostics,
        Definitions.ContentVocabulary vocabulary
    )
    {
        if (!TryRead(node, source, diagnostics, vocabulary, out ChunkText? chunk))
        {
            return null;
        }

        try
        {
            var collision = CollisionMask.Empty;
            foreach (var tile in chunk.Collision?.Blocked ?? [])
            {
                collision = collision.WithBlocked(tile.X, tile.Y, true);
            }

            var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
            foreach (var entry in chunk.Attributes.IsDefault ? [] : chunk.Attributes)
            {
                var fields = (JsonObject)entry.DeepClone();
                var x = fields["x"]?.GetValue<int>() ?? -1;
                var y = fields["y"]?.GetValue<int>() ?? -1;
                fields.Remove("x");
                fields.Remove("y");
                var index = TileGeometry.LocalIndex(x, y);
                if (TryRead(fields, source, diagnostics, vocabulary, out TileAttribute? attribute))
                {
                    attributes[index] = attribute;
                }
            }

            return new ChunkSource(
                new ChunkCoord(chunk.X, chunk.Y),
                ReadTiles(chunk.Tiles),
                collision,
                attributes.ToImmutable()
            );
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or FormatException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidChunk,
                FormattableString.Invariant($"The chunk cannot be read: {exception.Message}"),
                source,
                "A layer holds 1024 tiles, and tile positions in a chunk are 0 through 31."
            );
            return null;
        }
    }

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> ReadTiles(
        ImmutableDictionary<string, LayerText>? tiles
    )
    {
        var read = ImmutableSortedDictionary.CreateBuilder<MapLayerId, TileLayer>();
        foreach (var (key, text) in tiles ?? [])
        {
            // One spelling per id, so "1" and "01" cannot name the same layer twice.
            if (
                !byte.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id == 0
                || id.ToString(CultureInfo.InvariantCulture) != key
            )
            {
                throw new FormatException($"'{key}' is not a layer id; 'tiles' is keyed by the id of a layer.");
            }

            var layer = Layer(text);
            if (!layer.IsBlank)
            {
                read.Add(new MapLayerId(id), layer);
            }
        }

        return read.ToImmutable();
    }

    private static TileLayer Layer(LayerText layer)
    {
        if (layer.AssetIndex.IsDefaultOrEmpty)
        {
            return TileLayer.Empty;
        }

        return new TileLayer(
            layer.AssetIndex,
            layer.SourceX.IsDefaultOrEmpty ? [.. new ushort[TileLayer.Length]] : layer.SourceX,
            layer.SourceY.IsDefaultOrEmpty ? [.. new ushort[TileLayer.Length]] : layer.SourceY,
            layer.Flags.IsDefaultOrEmpty ? [.. new TileFlags[TileLayer.Length]] : layer.Flags
        );
    }

    private static string Chunk(MapDefinition map, MapChunk chunk, Definitions.ContentVocabulary vocabulary)
    {
        var parts = new List<string>
        {
            Invariant($"      \"x\": {chunk.Coord.X}"),
            Invariant($"      \"y\": {chunk.Coord.Y}"),
        };
        if (!chunk.Tiles.IsEmpty)
        {
            var layers = chunk.Tiles.Select(pair => LayerBlock(pair.Key, pair.Value, vocabulary));
            parts.Add($"      \"tiles\": {{\n{string.Join(",\n", layers)}\n      }}");
        }

        var blocked = new List<(int X, int Y)>();
        for (var index = 0; index < TileLayer.Length; index++)
        {
            if (chunk.Collision.IsBlocked(index % Width, index / Width))
            {
                blocked.Add((index % Width, index / Width));
            }
        }

        if (blocked.Count > 0)
        {
            // One line per tile row, so blocking a tile changes one line.
            var rows = blocked
                .GroupBy(static tile => tile.Y)
                .Select(static row =>
                    "          "
                    + string.Join(", ", row.Select(static tile => Invariant($"{{ \"x\": {tile.X}, \"y\": {tile.Y} }}")))
                );
            parts.Add(
                $"      \"collision\": {{\n        \"blocked\": [\n{string.Join(",\n", rows)}\n        ]\n      }}"
            );
        }

        var attributes = Attributes(map, chunk, vocabulary);
        if (attributes.Count > 0)
        {
            var rows = attributes.Select(attribute =>
                "        " + attribute.ToJsonString(ContentJson.Options(vocabulary))
            );
            parts.Add($"      \"attributes\": [\n{string.Join(",\n", rows)}\n      ]");
        }

        return $"    {{\n{string.Join(",\n", parts)}\n    }}";
    }

    private static string LayerBlock(MapLayerId id, TileLayer layer, Definitions.ContentVocabulary vocabulary)
    {
        var arrays = new List<string>
        {
            Rows("assetIndex", layer.AssetIndex.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
            Rows("sourceX", layer.SourceX.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
            Rows("sourceY", layer.SourceY.Select(static value => value.ToString(CultureInfo.InvariantCulture))),
        };
        if (layer.Flags.Any(static flag => flag != TileFlags.None))
        {
            arrays.Add(
                Rows(
                    "flags",
                    layer.Flags.Select(flag =>
                        JsonSerializer.SerializeToNode(flag, ContentJson.Options(vocabulary))!.ToJsonString(Compact)
                    )
                )
            );
        }

        return Invariant($"        \"{id.Value}\": {{\n") + $"{string.Join(",\n", arrays)}\n        }}";
    }

    private static readonly JsonSerializerOptions Compact = new();

    private static string Rows(string name, IEnumerable<string> values)
    {
        var rows = values.Chunk(Width).Select(static row => "            " + string.Join(", ", row));
        return $"          \"{name}\": [\n{string.Join(",\n", rows)}\n          ]";
    }

    /// <summary>
    /// The compiler copies spawns, NPC placements and warps onto their tiles. Only what a tile says
    /// beyond those copies belongs in the file.
    /// </summary>
    private static List<JsonObject> Attributes(
        MapDefinition map,
        MapChunk chunk,
        Definitions.ContentVocabulary vocabulary
    )
    {
        var spawns = new Dictionary<int, SpawnPoint>();
        foreach (var spawn in map.Spawns.Where(spawn => TileGeometry.ChunkOf(spawn.Position) == chunk.Coord))
        {
            spawns[TileGeometry.LocalIndex(spawn.Position)] = spawn;
        }

        foreach (var npc in map.Npcs.Where(npc => TileGeometry.ChunkOf(npc.Position) == chunk.Coord))
        {
            spawns[TileGeometry.LocalIndex(npc.Position)] = new SpawnPoint(
                0,
                npc.Position,
                Direction.Down,
                SpawnKind.Npc
            );
        }

        var warps = new Dictionary<int, WarpTarget>();
        foreach (var warp in map.Warps.Where(warp => TileGeometry.ChunkOf(warp.From) == chunk.Coord))
        {
            warps[TileGeometry.LocalIndex(warp.From)] = warp.Target;
        }

        var written = new List<JsonObject>();
        foreach (var (index, attribute) in chunk.Attributes.OrderBy(static pair => pair.Key))
        {
            var own = attribute with
            {
                Warp =
                    attribute.Warp is { } warp && warps.TryGetValue(index, out var copiedWarp) && copiedWarp == warp
                        ? null
                        : attribute.Warp,
                Spawn =
                    attribute.Spawn is { } spawn
                    && spawns.TryGetValue(index, out var copiedSpawn)
                    && copiedSpawn == spawn
                        ? null
                        : attribute.Spawn,
            };
            var fields = (JsonObject)JsonSerializer.SerializeToNode(own, ContentJson.Options(vocabulary))!;
            if (fields.Count == 0)
            {
                continue;
            }

            var json = new JsonObject { ["x"] = index % Width, ["y"] = index / Width };
            foreach (var (name, value) in fields)
            {
                json[name] = value?.DeepClone();
            }

            written.Add(json);
        }

        return written;
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private sealed record ChunkText(
        int X,
        int Y,
        ImmutableDictionary<string, LayerText>? Tiles = null,
        CollisionText? Collision = null,
        ImmutableArray<JsonObject> Attributes = default
    );

    private sealed record LayerText(
        ImmutableArray<ushort> AssetIndex = default,
        ImmutableArray<ushort> SourceX = default,
        ImmutableArray<ushort> SourceY = default,
        ImmutableArray<TileFlags> Flags = default
    );

    private sealed record CollisionText(ImmutableArray<TilePosition> Blocked = default);
}
