using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Maps;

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
    internal static MapContent? Compile(MapSource draft, CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var definition = draft.Definition;
        var mapSource = CompileSources.Map(definition.Id.Value);
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var seen = new HashSet<ChunkCoord>();

        foreach (var authored in draft.Chunks)
        {
            var chunkCoord = authored.Coord;
            var chunkSource = CompileSources.Chunk(definition.Id.Value, chunkCoord.X, chunkCoord.Y);
            if (!seen.Add(chunkCoord))
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.DuplicateChunk,
                    FormattableString.Invariant($"The chunk '{chunkCoord.X},{chunkCoord.Y}' is authored twice."),
                    chunkSource,
                    "Keep one chunk document per coordinate."
                );
                continue;
            }

            var ground = authored.Ground;
            var fringe = authored.Fringe;
            var collision = authored.Collision;
            var attributes = authored.Attributes.ToBuilder();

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
                    attributes.ToImmutable()
                );
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidChunk,
                    "The chunk cannot be encoded.",
                    chunkSource,
                    "Correct the chunk layers, collision, or attributes and recompile."
                );
                continue;
            }

            var chunk = new MapChunk(
                chunkCoord,
                definition.Revision,
                ContentHash.From(payload),
                ground,
                fringe,
                collision,
                attributes.ToImmutable()
            );
            chunks.Add(chunkCoord, chunk);
        }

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
                "Recompile the map; a manifest is derived from its payloads."
            );
            return null;
        }

        return content;
    }

    private static void ApplyMirror(
        MapDefinition definition,
        ChunkCoord coord,
        ImmutableDictionary<int, TileAttribute>.Builder attributes
    )
    {
        foreach (var spawn in definition.Spawns)
        {
            if (TileGeometry.ChunkOf(spawn.Position) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(spawn.Position);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty) with
            {
                Spawn = spawn,
            };
        }

        foreach (var placement in definition.Npcs)
        {
            if (TileGeometry.ChunkOf(placement.Position) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(placement.Position);
            var spawn = new SpawnPoint(0, placement.Position, Direction.Down, SpawnKind.Npc);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty) with
            {
                Spawn = spawn,
            };
        }

        foreach (var warp in definition.Warps)
        {
            if (TileGeometry.ChunkOf(warp.From) != coord)
            {
                continue;
            }

            var index = TileGeometry.LocalIndex(warp.From);
            attributes[index] = (attributes.TryGetValue(index, out var current) ? current : TileAttribute.Empty) with
            {
                Warp = warp.Target,
            };
        }
    }

    private static void ValidatePalette(
        MapDefinition definition,
        ChunkCoord coord,
        TileLayer layer,
        string layerName,
        CompileDiagnosticBag diagnostics
    )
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
                    $"The {layerName} layer references palette index {index} at local tile {i}, but the palette has {definition.AssetPaletteLength} entries. Content validation reports the same condition as content.reference.invalid-palette-index."
                ),
                CompileSources.Chunk(definition.Id.Value, coord.X, coord.Y),
                "Add the asset to the map palette or correct the layer index."
            );
            return;
        }
    }
}
