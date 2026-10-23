using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Maps;

/// <summary>
/// An immutable lookup of published maps by identity.
/// </summary>
/// <remarks>
/// <para>
/// The catalog copies its input, rejects empty and duplicate map identities, and stores entries sorted
/// by <see cref="MapId"/>, so iteration is deterministic across processes and machines.
/// </para>
/// <para>
/// The catalog performs no I/O and exposes no mutable state; a content snapshot can share one
/// instance across threads.
/// </para>
/// </remarks>
public sealed class MapCatalog
{
    private readonly MapContent[] _sorted;
    private readonly Dictionary<MapId, MapContent> _byId;

    /// <summary>Creates a catalog from a sequence of published maps.</summary>
    /// <param name="maps">The maps to index. The sequence is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="maps"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The sequence contains a <see langword="null"/> entry, an empty map identity, or two maps with
    /// the same identity.
    /// </exception>
    public MapCatalog(IEnumerable<MapContent> maps)
    {
        ArgumentNullException.ThrowIfNull(maps);

        var buffer = new List<MapContent>();
        foreach (var map in maps)
        {
            if (map is null)
            {
                throw new ArgumentException("A map catalog cannot contain null entries.", nameof(maps));
            }

            buffer.Add(map);
        }

        var sorted = buffer.ToArray();
        Array.Sort(sorted, static (left, right) => left.Definition.Id.CompareTo(right.Definition.Id));

        var byId = new Dictionary<MapId, MapContent>(sorted.Length);
        for (var i = 0; i < sorted.Length; i++)
        {
            var map = sorted[i];
            if (map.Definition.Id.IsEmpty)
            {
                throw new ArgumentException(
                    "A map catalog cannot contain an empty map identity.",
                    nameof(maps));
            }

            if (i > 0 && sorted[i - 1].Definition.Id == map.Definition.Id)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"Duplicate map id '{map.Definition.Id.Value:D}' in the map catalog."),
                    nameof(maps));
            }

            byId.Add(map.Definition.Id, map);
        }

        _sorted = sorted;
        _byId = byId;
    }

    /// <summary>A catalog with no maps.</summary>
    public static MapCatalog Empty { get; } = new([]);

    /// <summary>The number of maps in the catalog.</summary>
    public int Count => _sorted.Length;

    /// <summary>The maps in ascending identity order.</summary>
    public ReadOnlySpan<MapContent> All => _sorted;

    /// <summary>The maps in ascending identity order, for consumers that prefer a list interface.</summary>
    public IReadOnlyList<MapContent> Items => _sorted;

    /// <summary>Gets one map by identity.</summary>
    /// <param name="id">The map identity to look up.</param>
    /// <returns>The matching map.</returns>
    /// <exception cref="KeyNotFoundException">No map has the requested identity.</exception>
    public MapContent Get(MapId id) =>
        _byId.TryGetValue(id, out var map)
            ? map
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No map with id '{id.Value:D}' exists in the catalog."));

    /// <summary>Attempts to get one map by identity.</summary>
    /// <param name="id">The map identity to look up.</param>
    /// <param name="map">The matching map, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the identity exists.</returns>
    public bool TryGet(MapId id, [MaybeNullWhen(false)] out MapContent map) => _byId.TryGetValue(id, out map);
}
