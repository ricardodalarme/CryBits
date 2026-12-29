using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Math;

namespace CryBits.Content.Maps;

/// <summary>
/// A published map: its definition plus the chunk payloads that are present.
/// </summary>
/// <remarks>
/// <para>
/// The definition's <see cref="MapDefinition.Chunks"/> manifest is the deterministic, sorted list of
/// chunks; <see cref="Chunks"/> is the payload lookup keyed by the same coordinates. In a publishable
/// map the two are a bijection: every manifest entry has a payload with the same coordinate and hash,
/// and every payload has a manifest entry. An empty chunk is absent from both sides rather than stored
/// as a dense zero chunk.
/// </para>
/// <para>
/// The constructor accepts a partial or inconsistent shape so streaming and staging code can build
/// content incrementally; it validates only that keys match the stored coordinates and that no payload
/// is <see langword="null"/>. <see cref="ValidateManifest"/> is the publish gate that enforces the
/// bijection and hash agreement, and <see cref="TryValidateManifest"/> is its non-throwing form.
/// </para>
/// <para>
/// The content is immutable: the dictionary is immutable and the constructor copies nothing that
/// callers can still mutate.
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
    /// <remarks>
    /// A manifest/payload mismatch is not rejected here; call <see cref="ValidateManifest"/> before
    /// publishing or serializing the content.
    /// </remarks>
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
                        $"The chunk key '{pair.Key.X},{pair.Key.Y}' does not match its stored coordinate '{pair.Value.Coord.X},{pair.Value.Coord.Y}'."
                    ),
                    nameof(chunks)
                );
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
                FormattableString.Invariant($"No chunk payload exists at '{coord.X},{coord.Y}'.")
            );

    /// <summary>Attempts to get one chunk payload by coordinate.</summary>
    /// <param name="coord">The chunk coordinate to look up.</param>
    /// <param name="chunk">The matching chunk, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the coordinate has a chunk payload.</returns>
    public bool TryGetChunk(ChunkCoord coord, [MaybeNullWhen(false)] out MapChunk chunk) =>
        Chunks.TryGetValue(coord, out chunk);

    /// <summary>
    /// Validates that the chunk manifest and the chunk payloads describe exactly the same chunks.
    /// </summary>
    /// <param name="error">
    /// <see langword="null"/> on success; otherwise a description of the first mismatch found.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when every payload has a manifest entry with the same coordinate and hash
    /// and every manifest entry has a payload; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    /// Empty chunks must be absent from both the manifest and the payloads. A manifest entry whose
    /// chunk is empty, or a payload whose chunk is empty, is a mismatch rather than an implicit
    /// "absent" marker. The bundle compiler normalizes empty payloads before this check is expected to
    /// pass.
    /// </remarks>
    public bool TryValidateManifest([NotNullWhen(false)] out string? error)
    {
        var manifest = Definition.Chunks;
        foreach (var entry in manifest.All)
        {
            if (!Chunks.ContainsKey(entry.Coord))
            {
                error = FormattableString.Invariant(
                    $"The chunk manifest lists '{entry.Coord.X},{entry.Coord.Y}' but no payload exists for it."
                );
                return false;
            }
        }

        foreach (var pair in Chunks)
        {
            if (!manifest.TryGet(pair.Key, out var hash))
            {
                error = FormattableString.Invariant(
                    $"A chunk payload exists at '{pair.Key.X},{pair.Key.Y}' but the manifest does not list it."
                );
                return false;
            }

            if (pair.Value.Hash != hash)
            {
                error = FormattableString.Invariant(
                    $"The chunk payload hash for '{pair.Key.X},{pair.Key.Y}' does not match the manifest hash."
                );
                return false;
            }
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Validates that the chunk manifest and the chunk payloads describe exactly the same chunks.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A payload has no manifest entry, a manifest entry has no payload, or a hash disagrees.
    /// </exception>
    /// <remarks>
    /// This is the throwing form of <see cref="TryValidateManifest"/>; the exception message names the
    /// first conflicting coordinate.
    /// </remarks>
    public void ValidateManifest()
    {
        if (!TryValidateManifest(out var error))
        {
            throw new InvalidOperationException(error);
        }
    }
}
