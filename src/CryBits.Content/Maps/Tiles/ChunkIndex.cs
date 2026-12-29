using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// An immutable, sorted manifest of the chunks that belong to one map.
/// </summary>
/// <remarks>
/// <para>
/// Entries are sorted by <see cref="ChunkCoord.X"/> and then <see cref="ChunkCoord.Y"/>, so iteration
/// is deterministic across processes and independent of the input order. The index rejects duplicate
/// coordinates: one chunk coordinate identifies exactly one chunk.
/// </para>
/// <para>
/// The index stores metadata only. Chunk payloads live in <see cref="MapContent"/>. A publishable map
/// pairs every entry with a payload whose hash matches and lists every payload, so an empty chunk is
/// absent from both sides; <see cref="MapContent.ValidateManifest"/> enforces that bijection.
/// </para>
/// </remarks>
public sealed class ChunkIndex
{
    private readonly ChunkEntry[] _sorted;
    private readonly Dictionary<ChunkCoord, ContentHash> _byCoord;

    /// <summary>Creates a chunk index from a sequence of entries.</summary>
    /// <param name="entries">The entries to index. The sequence is copied and sorted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Two entries share the same chunk coordinate.</exception>
    public ChunkIndex(IEnumerable<ChunkEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var buffer = new List<ChunkEntry>(entries);
        var sorted = buffer.ToArray();
        Array.Sort(sorted, static (left, right) =>
            left.Coord.X != right.Coord.X
                ? left.Coord.X.CompareTo(right.Coord.X)
                : left.Coord.Y.CompareTo(right.Coord.Y)
        );

        var byCoord = new Dictionary<ChunkCoord, ContentHash>(sorted.Length);
        for (var i = 0; i < sorted.Length; i++)
        {
            var entry = sorted[i];
            if (i > 0 && sorted[i - 1].Coord == entry.Coord)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"Duplicate chunk coordinate '{entry.Coord.X},{entry.Coord.Y}' in a chunk index."
                    ),
                    nameof(entries)
                );
            }

            byCoord.Add(entry.Coord, entry.Hash);
        }

        _sorted = sorted;
        _byCoord = byCoord;
    }

    /// <summary>A chunk index with no entries.</summary>
    public static ChunkIndex Empty { get; } = new([]);

    /// <summary>The number of chunks in the index.</summary>
    public int Count => _sorted.Length;

    /// <summary>The entries in ascending coordinate order.</summary>
    public ReadOnlySpan<ChunkEntry> All => _sorted;

    /// <summary>Determines whether the index contains a chunk coordinate.</summary>
    /// <param name="coord">The chunk coordinate to test.</param>
    /// <returns><see langword="true"/> when the coordinate is listed.</returns>
    public bool Contains(ChunkCoord coord) => _byCoord.ContainsKey(coord);

    /// <summary>Attempts to get the content hash of a chunk coordinate.</summary>
    /// <param name="coord">The chunk coordinate to look up.</param>
    /// <param name="hash">The stored hash when the coordinate exists; otherwise <see cref="ContentHash.Empty"/>.</param>
    /// <returns><see langword="true"/> when the coordinate is listed.</returns>
    public bool TryGet(ChunkCoord coord, out ContentHash hash) => _byCoord.TryGetValue(coord, out hash);
}
