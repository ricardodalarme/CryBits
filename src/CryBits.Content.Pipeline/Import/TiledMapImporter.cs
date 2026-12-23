using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace CryBits.Content.Pipeline.Import;

/// <summary>
/// Imports one Tiled JSON map into the immutable map content model.
/// </summary>
/// <remarks>
/// <para>
/// The importer reads embedded or external tilesets, finite tile layers (plain JSON arrays or
/// base64/zlib/gzip data), tile collision from tileset tile properties or object groups, and object
/// layers whose spawn and warp objects name a known type. The first two tile layers become the ground
/// and fringe layers; a named layer containing <c>fringe</c>, <c>over</c> or <c>above</c> is the fringe
/// and one containing <c>ground</c>, <c>base</c> or <c>floor</c> is the ground.
/// </para>
/// <para>
/// Anything the content model cannot represent is skipped and listed in the returned
/// <see cref="TiledImportReport"/>; the import never silently drops an item. The produced map is
/// compiled through <see cref="MapCompiler"/> so its chunk payloads, hashes, and per-tile spawn/warp
/// mirrors are canonical.
/// </para>
/// </remarks>
public static class TiledMapImporter
{
    private const uint GidMask = 0x0FFFFFFF;
    private const uint FlipHorizontal = 0x80000000;
    private const uint FlipVertical = 0x40000000;
    private const uint FlipDiagonal = 0x20000000;
    private const uint RotateHex = 0x10000000;

    /// <summary>Imports a Tiled JSON map from a file.</summary>
    /// <param name="path">The Tiled JSON file path.</param>
    /// <param name="context">The import context.</param>
    /// <returns>The imported map and its report.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    /// <exception cref="FormatException">The document is not a usable Tiled map.</exception>
    public static TiledImportResult ImportFile(string path, TiledImportContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(context);
        return Import(File.ReadAllText(path), context);
    }

    /// <summary>Imports a Tiled JSON map from its text.</summary>
    /// <param name="json">The Tiled map JSON text.</param>
    /// <param name="context">The import context.</param>
    /// <returns>The imported map and its report.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">The document is not a usable Tiled map.</exception>
    public static TiledImportResult Import(string json, TiledImportContext context)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(context);

        using var document = JsonDocument.Parse(
            json,
            new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("A Tiled map must be a JSON object.");
        }

        var state = new ImportState(context, root);
        return state.Run();
    }

    /// <summary>The mutable state of one import.</summary>
    private sealed class ImportState
    {
        private readonly TiledImportContext _context;
        private readonly JsonElement _root;
        private readonly TiledImportReport _report = new();
        private readonly List<AssetId> _palette = [AssetId.Empty];
        private readonly List<ImportedTileset> _tilesets = [];
        private readonly List<SpawnPoint> _spawns = [];
        private readonly List<WarpEdge> _warps = [];
        private readonly HashSet<int> _usedSpawnIds = [];
        private readonly LayerCells _ground;
        private readonly LayerCells _fringe;
        private readonly bool[] _blocked;
        private readonly int _width;
        private readonly int _height;
        private readonly int _tileWidth;
        private readonly int _tileHeight;
        private bool _groundAssigned;
        private bool _fringeAssigned;
        private int _nextSpawnId = 1;

        internal ImportState(TiledImportContext context, JsonElement root)
        {
            _context = context;
            _root = root;
            _width = RequiredInt(root, "width", "map");
            _height = RequiredInt(root, "height", "map");
            if (_width <= 0 || _height <= 0)
            {
                throw new FormatException(
                    FormattableString.Invariant(
                        $"A Tiled map needs a positive width and height, but it declares {_width}x{_height}."));
            }

            _tileWidth = OptionalInt(root, "tilewidth", 16);
            _tileHeight = OptionalInt(root, "tileheight", 16);
            if (_tileWidth <= 0)
            {
                _tileWidth = 16;
            }

            if (_tileHeight <= 0)
            {
                _tileHeight = 16;
            }

            var cells = checked(_width * _height);
            _ground = new LayerCells(cells);
            _fringe = new LayerCells(cells);
            _blocked = new bool[cells];
        }

        internal TiledImportResult Run()
        {
            var orientation = OptionalString(_root, "orientation");
            if (orientation is not null && !orientation.Equals("orthogonal", StringComparison.OrdinalIgnoreCase))
            {
                _report.Skip(
                    "map",
                    "orientation",
                    FormattableString.Invariant(
                        $"'{orientation}' is not orthogonal; the map was imported as an orthogonal grid"));
            }

            if (_root.TryGetProperty("infinite", out var infinite) && infinite.ValueKind == JsonValueKind.True)
            {
                _report.AddNote("The map is marked infinite; only finite layer data is imported.");
            }

            _report.AddImported(FormattableString.Invariant(
                $"map {_width}x{_height} tiles at {_tileWidth}x{_tileHeight}px"));

            ParseTilesets();
            if (_root.TryGetProperty("layers", out var layers) && layers.ValueKind == JsonValueKind.Array)
            {
                ParseLayers(layers, string.Empty);
            }
            else
            {
                _report.Skip("layers", "map", "the map has no layers array");
            }

            var definition = new MapDefinition
            {
                Id = _context.MapId,
                Zone = _context.Zone ?? new ZoneId(_context.MapId.Value),
                Name = _context.Name,
                Bounds = new TileRect(0, 0, _width, _height),
                Environment = _context.Environment,
                AssetPalette = [.. _palette],
                Spawns = [.. _spawns.OrderBy(static spawn => spawn.Id)],
                Warps = [.. _warps],
                Revision = _context.Revision,
            };

            var diagnostics = new CompileDiagnosticBag();
            var compiled = MapCompiler.Compile(
                new MapMapper.MapDraft(definition, BuildChunks(), "tiled/import.json"),
                diagnostics);
            if (compiled is null)
            {
                var problems = string.Join(
                    "; ",
                    diagnostics.ToImmutableSorted().Select(static diagnostic => diagnostic.Message));
                throw new FormatException(
                    string.IsNullOrEmpty(problems)
                        ? "The Tiled map could not be compiled."
                        : FormattableString.Invariant($"The Tiled map could not be compiled: {problems}"));
            }

            _report.AddImported(FormattableString.Invariant(
                $"collision: {_blocked.Count(static value => value)} blocked tile(s)"));
            _report.AddImported(FormattableString.Invariant(
                $"spawns: {_spawns.Count}, warps: {_warps.Count}"));
            return new TiledImportResult(compiled.Content, _report);
        }

        private void ParseTilesets()
        {
            if (!_root.TryGetProperty("tilesets", out var sets) || sets.ValueKind != JsonValueKind.Array)
            {
                _report.AddNote("The map declares no tilesets.");
                return;
            }

            foreach (var entry in sets.EnumerateArray())
            {
                var firstGid = OptionalInt(entry, "firstgid", 1);
                JsonElement tileset = entry;
                JsonDocument? external = null;
                if (entry.TryGetProperty("source", out var sourceElement) &&
                    sourceElement.ValueKind == JsonValueKind.String)
                {
                    var source = sourceElement.GetString() ?? string.Empty;
                    var loaded = _context.LoadTileset?.Invoke(source);
                    if (string.IsNullOrWhiteSpace(loaded))
                    {
                        _report.Skip("tileset", source, "the external tileset could not be loaded");
                        _tilesets.Add(Unresolved(firstGid, source));
                        continue;
                    }

                    external = JsonDocument.Parse(
                        loaded,
                        new JsonDocumentOptions
                        {
                            CommentHandling = JsonCommentHandling.Skip,
                            AllowTrailingCommas = true,
                        });
                    tileset = external.RootElement;
                }

                try
                {
                    ParseTileset(entry, tileset, firstGid);
                }
                finally
                {
                    external?.Dispose();
                }
            }

            _tilesets.Sort(static (left, right) => left.FirstGid.CompareTo(right.FirstGid));
        }

        private void ParseTileset(JsonElement entry, JsonElement tileset, int firstGid)
        {
            var name = OptionalString(tileset, "name")
                ?? OptionalString(entry, "name")
                ?? FormattableString.Invariant($"tileset-{firstGid}");
            var image = OptionalString(tileset, "image");
            if (string.IsNullOrWhiteSpace(image))
            {
                _report.Skip("tileset", name, "the tileset has no image");
                _tilesets.Add(Unresolved(firstGid, name));
                return;
            }

            var asset = _context.ResolveImage(image);
            if (asset is not { IsEmpty: false } resolvedAsset)
            {
                _report.Skip(
                    "tileset",
                    name,
                    FormattableString.Invariant($"image '{image}' has no matching game asset"));
                _tilesets.Add(Unresolved(firstGid, name));
                return;
            }

            var tileWidth = OptionalInt(tileset, "tilewidth", _tileWidth);
            var tileHeight = OptionalInt(tileset, "tileheight", _tileHeight);
            if (tileWidth <= 0)
            {
                tileWidth = _tileWidth;
            }

            if (tileHeight <= 0)
            {
                tileHeight = _tileHeight;
            }

            var columns = OptionalInt(tileset, "columns", 0);
            var imageWidth = OptionalInt(tileset, "imagewidth", 0);
            var imageHeight = OptionalInt(tileset, "imageheight", 0);
            if (columns <= 0 && imageWidth > 0)
            {
                columns = imageWidth / tileWidth;
            }

            if (columns <= 0)
            {
                _report.Skip("tileset", name, "the tileset does not declare a usable column count");
                _tilesets.Add(Unresolved(firstGid, name));
                return;
            }

            var tileCount = OptionalInt(tileset, "tilecount", 0);
            if (tileCount <= 0 && imageWidth > 0 && imageHeight > 0)
            {
                tileCount = (imageWidth / tileWidth) * (imageHeight / tileHeight);
            }

            var paletteIndex = IndexOfAsset(resolvedAsset);
            if (paletteIndex < 0)
            {
                paletteIndex = _palette.Count;
                _palette.Add(resolvedAsset);
            }

            var blocked = ParseBlockedTiles(tileset);
            _tilesets.Add(new ImportedTileset(
                firstGid,
                name,
                paletteIndex,
                columns,
                tileWidth,
                tileHeight,
                tileCount,
                blocked,
                true));
            _report.AddImported(FormattableString.Invariant(
                $"tileset '{name}' (firstgid {firstGid}): image '{image}', {tileCount} tile(s), {blocked.Count} blocked"));
        }

        private int IndexOfAsset(AssetId asset)
        {
            for (var i = 0; i < _palette.Count; i++)
            {
                if (_palette[i] == asset)
                {
                    return i;
                }
            }

            return -1;
        }

        private static ImportedTileset Unresolved(int firstGid, string name) =>
            new(firstGid, name, 0, 0, 0, 0, 0, [], false);

        private static HashSet<int> ParseBlockedTiles(JsonElement tileset)
        {
            var blocked = new HashSet<int>();
            if (!tileset.TryGetProperty("tiles", out var tiles) || tiles.ValueKind != JsonValueKind.Array)
            {
                return blocked;
            }

            foreach (var tile in tiles.EnumerateArray())
            {
                if (!tile.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id))
                {
                    continue;
                }

                var isBlocked = false;
                if (tile.TryGetProperty("properties", out var properties) &&
                    properties.ValueKind == JsonValueKind.Array)
                {
                    foreach (var property in properties.EnumerateArray())
                    {
                        var name = OptionalString(property, "name");
                        if (name is null || !IsCollisionProperty(name))
                        {
                            continue;
                        }

                        if (property.TryGetProperty("value", out var value) && IsTruthy(value))
                        {
                            isBlocked = true;
                        }
                    }
                }

                if (tile.TryGetProperty("objectgroup", out var objectGroup) &&
                    objectGroup.ValueKind == JsonValueKind.Object &&
                    objectGroup.TryGetProperty("objects", out var objects) &&
                    objects.ValueKind == JsonValueKind.Array &&
                    objects.GetArrayLength() > 0)
                {
                    isBlocked = true;
                }

                if (isBlocked)
                {
                    blocked.Add(id);
                }
            }

            return blocked;
        }

        private static bool IsCollisionProperty(string name) =>
            name.Equals("blocked", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("collide", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("collision", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("solid", StringComparison.OrdinalIgnoreCase);

        private static bool IsTruthy(JsonElement value) =>
            value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.Number => value.TryGetInt64(out var number) && number != 0,
                JsonValueKind.String => value.GetString() is { } text &&
                    (text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                     text.Equals("1", StringComparison.Ordinal)),
                _ => false,
            };

        private void ParseLayers(JsonElement layers, string prefix)
        {
            foreach (var layer in layers.EnumerateArray())
            {
                var name = OptionalString(layer, "name") ?? "unnamed";
                var path = prefix.Length == 0 ? name : FormattableString.Invariant($"{prefix}/{name}");
                var type = OptionalString(layer, "type") ?? "tilelayer";
                if (type.Equals("group", StringComparison.OrdinalIgnoreCase))
                {
                    if (layer.TryGetProperty("layers", out var children) &&
                        children.ValueKind == JsonValueKind.Array)
                    {
                        ParseLayers(children, path);
                    }
                    else
                    {
                        _report.Skip("group layer", path, "the group has no layers");
                    }

                    continue;
                }

                if (type.Equals("tilelayer", StringComparison.OrdinalIgnoreCase))
                {
                    ParseTileLayer(layer, path, name);
                    continue;
                }

                if (type.Equals("objectgroup", StringComparison.OrdinalIgnoreCase))
                {
                    ParseObjectLayer(layer, path);
                    continue;
                }

                _report.Skip("layer", path, FormattableString.Invariant($"unsupported layer type '{type}'"));
            }
        }

        private void ParseTileLayer(JsonElement layer, string path, string name)
        {
            if (!TryChooseLayer(name, out var target))
            {
                return;
            }

            var layerWidth = OptionalInt(layer, "width", _width);
            var layerHeight = OptionalInt(layer, "height", _height);
            if (layerWidth != _width || layerHeight != _height)
            {
                _report.Skip(
                    "layer",
                    path,
                    FormattableString.Invariant(
                        $"layer size {layerWidth}x{layerHeight} differs from map size {_width}x{_height}"));
                return;
            }

            var gids = ReadTileData(layer, path, out var dataError);
            if (gids is null)
            {
                if (dataError is not null)
                {
                    _report.Skip("layer", path, dataError);
                }

                return;
            }

            var cells = target == "ground" ? _ground : _fringe;
            if (target == "ground")
            {
                _groundAssigned = true;
            }
            else
            {
                _fringeAssigned = true;
            }

            var placed = 0;
            var skippedUnknown = 0;
            var skippedTileset = 0;
            var usedDiagonal = false;
            for (var index = 0; index < gids.Length; index++)
            {
                var raw = gids[index];
                var gid = raw & GidMask;
                if (gid == 0)
                {
                    continue;
                }

                ImportedTileset? tileset = FindTileset(gid);
                if (tileset is null)
                {
                    skippedUnknown++;
                    continue;
                }

                if (!tileset.Resolved)
                {
                    skippedTileset++;
                    continue;
                }

                var localId = checked((int)(gid - (uint)tileset.FirstGid));
                if (tileset.TileCount > 0 && localId >= tileset.TileCount)
                {
                    skippedUnknown++;
                    continue;
                }

                var sourceX = (localId % tileset.Columns) * tileset.TileWidth;
                var sourceY = (localId / tileset.Columns) * tileset.TileHeight;
                if (sourceX > ushort.MaxValue || sourceY > ushort.MaxValue)
                {
                    skippedUnknown++;
                    continue;
                }

                var flags = TileFlags.None;
                if ((raw & FlipHorizontal) != 0)
                {
                    flags |= TileFlags.FlipX;
                }

                if ((raw & FlipVertical) != 0)
                {
                    flags |= TileFlags.FlipY;
                }

                if ((raw & FlipDiagonal) != 0 || (raw & RotateHex) != 0)
                {
                    flags |= TileFlags.Rotate90;
                    usedDiagonal = true;
                }

                cells.Set(
                    index,
                    checked((ushort)tileset.PaletteIndex),
                    checked((ushort)sourceX),
                    checked((ushort)sourceY),
                    flags);
                if (tileset.Blocked.Contains(localId))
                {
                    _blocked[index] = true;
                }

                placed++;
            }

            _report.AddImported(FormattableString.Invariant($"layer '{path}' -> {target}: {placed} tile(s)"));
            if (skippedUnknown > 0)
            {
                _report.Skip(
                    "layer",
                    path,
                    FormattableString.Invariant(
                        $"{skippedUnknown} cell(s) reference an unknown gid or tile and were left empty"));
            }

            if (skippedTileset > 0)
            {
                _report.Skip(
                    "layer",
                    path,
                    FormattableString.Invariant(
                        $"{skippedTileset} cell(s) use a skipped tileset and were left empty"));
            }

            if (usedDiagonal)
            {
                _report.AddNote(
                    FormattableString.Invariant(
                        $"layer '{path}': diagonal or hex tile flags were imported as a 90-degree rotation"));
            }
        }

        private bool TryChooseLayer(string name, out string target)
        {
            var wantsFringe = HasLayerWord(name, "fringe") ||
                HasLayerWord(name, "over") ||
                HasLayerWord(name, "above");
            var wantsGround = HasLayerWord(name, "ground") ||
                HasLayerWord(name, "base") ||
                HasLayerWord(name, "floor");

            if (wantsFringe && !_fringeAssigned)
            {
                target = "fringe";
                return true;
            }

            if (wantsGround && !_groundAssigned)
            {
                target = "ground";
                return true;
            }

            if (wantsFringe || wantsGround)
            {
                target = string.Empty;
                _report.Skip(
                    "layer",
                    name,
                    wantsFringe ? "the fringe layer is already imported" : "the ground layer is already imported");
                return false;
            }

            if (!_groundAssigned)
            {
                target = "ground";
                return true;
            }

            if (!_fringeAssigned)
            {
                target = "fringe";
                return true;
            }

            target = string.Empty;
            _report.Skip("layer", name, "only ground and fringe tile layers are supported");
            return false;
        }

        private static bool HasLayerWord(string name, string word)
        {
            foreach (var token in name.Split(
                         [' ', '_', '-', '/'],
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (token.Equals(word, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private ImportedTileset? FindTileset(uint gid)
        {
            ImportedTileset? found = null;
            foreach (var tileset in _tilesets)
            {
                if ((uint)tileset.FirstGid <= gid)
                {
                    found = tileset;
                }
                else
                {
                    break;
                }
            }

            return found;
        }

        private uint[]? ReadTileData(JsonElement layer, string path, out string? error)
        {
            error = null;
            if (layer.TryGetProperty("chunks", out var chunks) &&
                chunks.ValueKind == JsonValueKind.Array &&
                chunks.GetArrayLength() > 0)
            {
                error = "infinite map chunks are not supported";
                return null;
            }

            if (!layer.TryGetProperty("data", out var data))
            {
                error = "the tile layer has no data";
                return null;
            }

            var expected = checked(_width * _height);
            if (data.ValueKind == JsonValueKind.Array)
            {
                if (data.GetArrayLength() != expected)
                {
                    error = FormattableString.Invariant(
                        $"the tile data has {data.GetArrayLength()} entries, expected {expected}");
                    return null;
                }

                var gids = new uint[expected];
                var index = 0;
                foreach (var item in data.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var value))
                    {
                        error = "the tile data array contains a non-integer entry";
                        return null;
                    }

                    gids[index++] = unchecked((uint)value);
                }

                return gids;
            }

            if (data.ValueKind == JsonValueKind.String)
            {
                var encoding = OptionalString(layer, "encoding");
                if (!string.Equals(encoding, "base64", StringComparison.OrdinalIgnoreCase))
                {
                    error = FormattableString.Invariant(
                        $"tile data encoding '{encoding ?? "none"}' is not supported");
                    return null;
                }

                byte[] bytes;
                try
                {
                    bytes = Convert.FromBase64String(data.GetString() ?? string.Empty);
                }
                catch (FormatException)
                {
                    error = "base64 tile data is malformed";
                    return null;
                }

                var compression = OptionalString(layer, "compression");
                if (!TryDecompress(bytes, compression, out bytes))
                {
                    error = FormattableString.Invariant(
                        $"tile data compression '{compression}' is not supported or could not be decoded");
                    return null;
                }

                if (bytes.Length != expected * sizeof(uint))
                {
                    error = FormattableString.Invariant(
                        $"decoded tile data has {bytes.Length} bytes, expected {expected * sizeof(uint)}");
                    return null;
                }

                var gids = new uint[expected];
                for (var i = 0; i < expected; i++)
                {
                    gids[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * sizeof(uint)));
                }

                return gids;
            }

            error = "the tile data is neither an array nor a base64 string";
            return null;
        }

        private static bool TryDecompress(byte[] bytes, string? compression, out byte[] result)
        {
            if (string.IsNullOrEmpty(compression))
            {
                result = bytes;
                return true;
            }

            try
            {
                using var input = new MemoryStream(bytes);
                using Stream decompressor = compression.ToLowerInvariant() switch
                {
                    "zlib" => new ZLibStream(input, CompressionMode.Decompress),
                    "gzip" => new GZipStream(input, CompressionMode.Decompress),
                    _ => throw new InvalidOperationException("Unsupported compression."),
                };
                using var output = new MemoryStream();
                decompressor.CopyTo(output);
                result = output.ToArray();
                return true;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                result = [];
                return false;
            }
        }

        private void ParseObjectLayer(JsonElement layer, string path)
        {
            if (!layer.TryGetProperty("objects", out var objects) ||
                objects.ValueKind != JsonValueKind.Array)
            {
                _report.Skip("object layer", path, "the layer has no objects array");
                return;
            }

            var spawnsBefore = _spawns.Count;
            var warpsBefore = _warps.Count;
            var skippedBefore = _report.SkippedCount;
            var index = 0;
            foreach (var obj in objects.EnumerateArray())
            {
                index++;
                var name = OptionalString(obj, "name")
                    ?? FormattableString.Invariant($"object #{index}");
                ParseObject(obj, name);
            }

            _report.AddImported(FormattableString.Invariant(
                $"object layer '{path}': {_spawns.Count - spawnsBefore} spawn(s), {_warps.Count - warpsBefore} warp(s), {_report.SkippedCount - skippedBefore} skipped"));
        }

        private void ParseObject(JsonElement obj, string name)
        {
            if (obj.TryGetProperty("gid", out _))
            {
                _report.Skip("object", name, "tile objects are not imported");
                return;
            }

            if (obj.TryGetProperty("polygon", out _) || obj.TryGetProperty("polyline", out _))
            {
                _report.Skip("object", name, "shape objects are not imported");
                return;
            }

            var properties = ReadProperties(obj);
            var type = OptionalString(obj, "type") ?? OptionalString(obj, "class");
            var kind = ClassifyObject(type, name);
            if (kind is null)
            {
                _report.Skip(
                    "object",
                    name,
                    type is null
                        ? "the object has no spawn or warp type"
                        : FormattableString.Invariant($"unsupported object type '{type}'"));
                return;
            }

            if (!TryObjectTile(obj, out var position))
            {
                _report.Skip("object", name, "the object has no usable tile position");
                return;
            }

            if ((uint)position.X >= (uint)_width || (uint)position.Y >= (uint)_height)
            {
                _report.Skip(
                    "object",
                    name,
                    FormattableString.Invariant(
                        $"position {position.X},{position.Y} is outside the map bounds"));
                return;
            }

            if (kind == "spawn")
            {
                ImportSpawn(name, position, properties);
            }
            else
            {
                ImportWarp(name, position, properties);
            }
        }

        private static string? ClassifyObject(string? type, string name)
        {
            if (type is not null)
            {
                var lower = type.ToLowerInvariant();
                if (lower is "spawn" or "player_spawn" or "playerspawn" or "player-start" or "playerstart")
                {
                    return "spawn";
                }

                if (lower is "warp" or "door" or "portal")
                {
                    return "warp";
                }

                return null;
            }

            if (name.Contains("spawn", StringComparison.OrdinalIgnoreCase))
            {
                return "spawn";
            }

            return name.Contains("warp", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("door", StringComparison.OrdinalIgnoreCase)
                ? "warp"
                : null;
        }

        private bool TryObjectTile(JsonElement obj, out TilePosition position)
        {
            position = default;
            if (!obj.TryGetProperty("x", out var xElement) || !xElement.TryGetDouble(out var x) ||
                !obj.TryGetProperty("y", out var yElement) || !yElement.TryGetDouble(out var y))
            {
                return false;
            }

            position = new TilePosition(
                (int)Math.Floor(x / _tileWidth),
                (int)Math.Floor(y / _tileHeight));
            return true;
        }

        private static Dictionary<string, JsonElement> ReadProperties(JsonElement obj)
        {
            var properties = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            if (!obj.TryGetProperty("properties", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                return properties;
            }

            foreach (var property in array.EnumerateArray())
            {
                var name = OptionalString(property, "name");
                if (name is null || !property.TryGetProperty("value", out var value))
                {
                    continue;
                }

                properties[name] = value;
            }

            return properties;
        }

        private void ImportSpawn(string name, TilePosition position, Dictionary<string, JsonElement> properties)
        {
            var kindText = PropertyString(properties, "kind", "spawnKind") ?? "player";
            var kind = ParseSpawnKind(kindText);
            if (kind is null)
            {
                _report.Skip(
                    "object",
                    name,
                    FormattableString.Invariant($"spawn kind '{kindText}' is not supported"));
                return;
            }

            var facingText = PropertyString(properties, "facing", "direction") ?? "down";
            if (!TryParseDirection(facingText, out var facing))
            {
                _report.Skip(
                    "object",
                    name,
                    FormattableString.Invariant($"facing '{facingText}' is not a direction"));
                return;
            }

            var id = PropertyInt(properties, "id", "spawnId") ?? _nextSpawnId;
            while (!_usedSpawnIds.Add(id))
            {
                id = _nextSpawnId;
                _nextSpawnId++;
            }

            if (id >= _nextSpawnId)
            {
                _nextSpawnId = id + 1;
            }

            _spawns.Add(new SpawnPoint(id, position, facing, kind.Value));
        }

        private static SpawnKind? ParseSpawnKind(string text) =>
            text.ToLowerInvariant() switch
            {
                "player" or "player_spawn" or "playerspawn" => SpawnKind.Player,
                "event" or "event_spawn" => SpawnKind.Event,
                _ => null,
            };

        private void ImportWarp(string name, TilePosition position, Dictionary<string, JsonElement> properties)
        {
            var mapText = PropertyString(properties, "targetMap", "map", "target_map", "target");
            if (mapText is null ||
                !Guid.TryParse(mapText, out var targetGuid) ||
                targetGuid == Guid.Empty)
            {
                _report.Skip("object", name, "a warp requires a targetMap property holding a map UUID");
                return;
            }

            var targetX = PropertyInt(properties, "targetX", "target_x");
            var targetY = PropertyInt(properties, "targetY", "target_y");
            var resolvedX = targetX ?? 0;
            var resolvedY = targetY ?? 0;
            if (resolvedX < 0 || resolvedY < 0)
            {
                _report.Skip("object", name, "the warp target position is negative");
                return;
            }

            var facingText = PropertyString(properties, "facing", "targetFacing") ?? "none";
            if (!TryParseDirection(facingText, out var facing))
            {
                _report.Skip(
                    "object",
                    name,
                    FormattableString.Invariant($"facing '{facingText}' is not a direction"));
                return;
            }

            if (targetX is null || targetY is null)
            {
                _report.AddNote(
                    FormattableString.Invariant(
                        $"warp '{name}' has no targetX/targetY; defaulted to {resolvedX},{resolvedY}"));
            }

            _warps.Add(new WarpEdge(
                position,
                new WarpTarget(new MapId(targetGuid), new TilePosition(resolvedX, resolvedY), facing)));
        }

        private static string? PropertyString(Dictionary<string, JsonElement> properties, params string[] names)
        {
            foreach (var name in names)
            {
                if (!properties.TryGetValue(name, out var value))
                {
                    continue;
                }

                return value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString(),
                    JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => null,
                };
            }

            return null;
        }

        private static int? PropertyInt(Dictionary<string, JsonElement> properties, params string[] names)
        {
            foreach (var name in names)
            {
                if (!properties.TryGetValue(name, out var value))
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
                {
                    return number;
                }

                if (value.ValueKind == JsonValueKind.String &&
                    int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }
            }

            return null;
        }

        private static bool TryParseDirection(string text, out Direction direction)
        {
            switch (text.ToLowerInvariant())
            {
                case "none" or "":
                    direction = Direction.None;
                    return true;
                case "up" or "north":
                    direction = Direction.Up;
                    return true;
                case "right" or "east":
                    direction = Direction.Right;
                    return true;
                case "down" or "south":
                    direction = Direction.Down;
                    return true;
                case "left" or "west":
                    direction = Direction.Left;
                    return true;
                default:
                    direction = Direction.None;
                    return false;
            }
        }

        private System.Collections.Immutable.ImmutableArray<ChunkDto> BuildChunks()
        {
            var chunks = System.Collections.Immutable.ImmutableArray.CreateBuilder<ChunkDto>();
            var chunkSize = TileGeometry.ChunkSizeInTiles;
            var chunksX = (_width + chunkSize - 1) / chunkSize;
            var chunksY = (_height + chunkSize - 1) / chunkSize;
            for (var chunkY = 0; chunkY < chunksY; chunkY++)
            {
                for (var chunkX = 0; chunkX < chunksX; chunkX++)
                {
                    var ground = BuildLayerDto(_ground, chunkX, chunkY);
                    var fringe = BuildLayerDto(_fringe, chunkX, chunkY);
                    var blocked = new List<PositionDto>();
                    for (var localY = 0; localY < chunkSize; localY++)
                    {
                        for (var localX = 0; localX < chunkSize; localX++)
                        {
                            var globalX = (chunkX * chunkSize) + localX;
                            var globalY = (chunkY * chunkSize) + localY;
                            if (globalX < _width &&
                                globalY < _height &&
                                _blocked[(globalY * _width) + globalX])
                            {
                                blocked.Add(new PositionDto { X = localX, Y = localY });
                            }
                        }
                    }

                    chunks.Add(new ChunkDto
                    {
                        X = chunkX,
                        Y = chunkY,
                        Ground = ground,
                        Fringe = fringe,
                        Collision = blocked.Count > 0 ? new CollisionDto { Blocked = blocked } : null,
                    });
                }
            }

            return chunks.ToImmutable();
        }

        private LayerDto? BuildLayerDto(LayerCells cells, int chunkX, int chunkY)
        {
            if (!cells.Any)
            {
                return null;
            }

            var chunkSize = TileGeometry.ChunkSizeInTiles;
            var assetIndex = new List<ushort>(TileLayer.Length);
            var sourceX = new List<ushort>(TileLayer.Length);
            var sourceY = new List<ushort>(TileLayer.Length);
            var flags = new List<string>(TileLayer.Length);
            var any = false;
            var anyFlag = false;
            for (var localY = 0; localY < chunkSize; localY++)
            {
                for (var localX = 0; localX < chunkSize; localX++)
                {
                    var globalX = (chunkX * chunkSize) + localX;
                    var globalY = (chunkY * chunkSize) + localY;
                    if (globalX >= _width || globalY >= _height)
                    {
                        assetIndex.Add(0);
                        sourceX.Add(0);
                        sourceY.Add(0);
                        flags.Add("none");
                        continue;
                    }

                    var index = (globalY * _width) + globalX;
                    var asset = cells.AssetIndex[index];
                    var sx = cells.SourceX[index];
                    var sy = cells.SourceY[index];
                    var flag = cells.Flags[index];
                    assetIndex.Add(asset);
                    sourceX.Add(sx);
                    sourceY.Add(sy);
                    flags.Add(flag == TileFlags.None ? "none" : flag.ToString());
                    if (asset != 0 || sx != 0 || sy != 0 || flag != TileFlags.None)
                    {
                        any = true;
                    }

                    if (flag != TileFlags.None)
                    {
                        anyFlag = true;
                    }
                }
            }

            if (!any)
            {
                return null;
            }

            return new LayerDto
            {
                AssetIndex = assetIndex,
                SourceX = sourceX,
                SourceY = sourceY,
                Flags = anyFlag ? flags : null,
            };
        }
    }

    private sealed record ImportedTileset(
        int FirstGid,
        string Name,
        int PaletteIndex,
        int Columns,
        int TileWidth,
        int TileHeight,
        int TileCount,
        HashSet<int> Blocked,
        bool Resolved);

    private sealed class LayerCells
    {
        internal LayerCells(int count)
        {
            AssetIndex = new ushort[count];
            SourceX = new ushort[count];
            SourceY = new ushort[count];
            Flags = new TileFlags[count];
        }

        internal ushort[] AssetIndex { get; }

        internal ushort[] SourceX { get; }

        internal ushort[] SourceY { get; }

        internal TileFlags[] Flags { get; }

        internal bool Any { get; private set; }

        internal void Set(int index, ushort asset, ushort sourceX, ushort sourceY, TileFlags flags)
        {
            AssetIndex[index] = asset;
            SourceX[index] = sourceX;
            SourceY[index] = sourceY;
            Flags[index] = flags;
            Any = true;
        }
    }

    private static int RequiredInt(JsonElement element, string property, string context)
    {
        if (element.TryGetProperty(property, out var value) && value.TryGetInt32(out var result))
        {
            return result;
        }

        throw new FormatException(
            FormattableString.Invariant(
                $"The Tiled {context} requires an integer '{property}'."));
    }

    private static int OptionalInt(JsonElement element, string property, int fallback) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt32(out var result)
            ? result
            : fallback;

    private static string? OptionalString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
