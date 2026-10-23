using CryBits.Core.Math;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Maps;

/// <summary>
/// A published map: its definition plus the chunk payloads that are present.
/// </summary>
/// <remarks>
/// <para>
/// The definition's <see cref="MapDefinition.Chunks"/> manifest is the deterministic, sorted list of
/// chunks; <see cref="Chunks"/> is the payload lookup. A manifest entry without a payload is an empty
/// chunk and is intentionally absent rather than stored as a dense zero chunk.
/// </para>
/// <para>
/// The content is immutable: the dictionary is immutable and the constructor validates every entry
/// before publication.
/// </para>
/// </remarks>
public sealed class MapContent
{
    /// <summary>Creates published map content.</summary>
    /// <param name="definition">The map definition.</param>
    /// <param name="chunks">The chunk payloads keyed by the coordinate stored on each chunk.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="definition"/> or <paramref name="chunks"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A chunk payload is <see langword="null"/> or its <see cref="MapChunk.Coord"/> does not match
    /// its dictionary key.
    /// </exception>
    public MapContent(MapDefinition definition, ImmutableDictionary<ChunkCoord, MapChunk> chunks)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(chunks);

        foreach (var pair in chunks)
        {
            if (pair.Value is null)
            {
                throw new ArgumentException("Map content cannot contain null chunks.", nameof(chunks));
            }

            if (pair.Value.Coord != pair.Key)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The chunk key '{pair.Key.X},{pair.Key.Y}' does not match its stored coordinate '{pair.Value.Coord.X},{pair.Value.Coord.Y}'."),
                    nameof(chunks));
            }
        }

        Definition = definition;
        Chunks = chunks;
    }

    /// <summary>The map definition shared by every chunk.</summary>
    public MapDefinition Definition { get; }

    /// <summary>The chunk payloads keyed by chunk coordinate.</summary>
    public ImmutableDictionary<ChunkCoord, MapChunk> Chunks { get; }

    /// <summary>Gets one chunk payload by coordinate.</summary>
    /// <param name="coord">The chunk coordinate to look up.</param>
    /// <returns>The matching chunk.</returns>
    /// <exception cref="KeyNotFoundException">The coordinate has no chunk payload.</exception>
    public MapChunk GetChunk(ChunkCoord coord) =>
        Chunks.TryGetValue(coord, out var chunk)
            ? chunk
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No chunk payload exists at '{coord.X},{coord.Y}'."));

    /// <summary>Attempts to get one chunk payload by coordinate.</summary>
    /// <param name="coord">The chunk coordinate to look up.</param>
    /// <param name="chunk">The matching chunk, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the coordinate has a chunk payload.</returns>
    public bool TryGetChunk(ChunkCoord coord, [MaybeNullWhen(false)] out MapChunk chunk) =>
        Chunks.TryGetValue(coord, out chunk);
}
