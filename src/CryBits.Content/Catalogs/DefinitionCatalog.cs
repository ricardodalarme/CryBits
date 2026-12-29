using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Content.Catalogs;

/// <summary>
/// An immutable lookup of definitions by identity.
/// </summary>
/// <remarks>
/// <para>
/// The catalog copies its input, rejects empty and duplicate identities, and stores entries sorted by
/// identity. Identity order is ordinal over the underlying UUID bytes, so iteration is deterministic
/// across processes and machines.
/// </para>
/// <para>
/// The catalog performs no I/O and exposes no mutable state; a content snapshot can share one
/// instance across threads.
/// </para>
/// </remarks>
/// <typeparam name="T">The definition type held by the catalog.</typeparam>
public sealed class DefinitionCatalog<T> : IDefinitionCatalog, IDefinitionLookup<T>
    where T : Definition<T>
{
    private readonly T[] _sorted;
    private readonly ReadOnlyCollection<T> _items;
    private readonly Dictionary<ContentId<T>, T> _byId;

    /// <summary>Creates a catalog from a sequence of definitions.</summary>
    /// <param name="definitions">The definitions to index. The sequence is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="definitions"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The sequence contains a <see langword="null"/> entry, an empty identity, or two definitions
    /// with the same identity.
    /// </exception>
    public DefinitionCatalog(IEnumerable<T> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var buffer = new List<T>();
        foreach (var definition in definitions)
        {
            if (definition is null)
            {
                throw new ArgumentException("A definition catalog cannot contain null entries.", nameof(definitions));
            }

            buffer.Add(definition);
        }

        var sorted = buffer.ToArray();
        Array.Sort(sorted, static (left, right) => left.Id.CompareTo(right.Id));

        var byId = new Dictionary<ContentId<T>, T>(sorted.Length);
        for (var i = 0; i < sorted.Length; i++)
        {
            var definition = sorted[i];
            if (definition.Id.IsEmpty)
            {
                throw new ArgumentException(
                    "A definition catalog cannot contain an empty content identity.",
                    nameof(definitions)
                );
            }

            if (i > 0 && sorted[i - 1].Id == definition.Id)
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"Duplicate definition id '{definition.Id.Value:D}' in a {typeof(T).Name} catalog."
                    ),
                    nameof(definitions)
                );
            }

            byId.Add(definition.Id, definition);
        }

        _sorted = sorted;
        _items = Array.AsReadOnly(sorted);
        _byId = byId;
    }

    /// <summary>A catalog with no definitions.</summary>
    public static DefinitionCatalog<T> Empty { get; } = new([]);

    /// <inheritdoc />
    Type IDefinitionCatalog.DefinitionType => typeof(T);

    /// <inheritdoc />
    int IDefinitionCatalog.Count => _sorted.Length;

    /// <inheritdoc />
    IReadOnlyList<object> IDefinitionCatalog.Definitions => _items;

    /// <inheritdoc />
    public bool Contains(Guid id) => _byId.ContainsKey(new ContentId<T>(id));

    /// <summary>The number of definitions in the catalog.</summary>
    public int Count => _sorted.Length;

    /// <summary>The definitions in ascending identity order.</summary>
    public ReadOnlySpan<T> All => _sorted;

    /// <summary>The definitions in ascending identity order as a read-only list.</summary>
    /// <remarks>
    /// This is the ergonomic surface for consumers that need an <see cref="IReadOnlyList{T}"/> (for
    /// example serialization or editor binding). It exposes the same order as <see cref="All"/>.
    /// </remarks>
    public IReadOnlyList<T> Items => _items;

    /// <summary>Gets one definition by identity.</summary>
    /// <param name="id">The identity to look up.</param>
    /// <returns>The matching definition.</returns>
    /// <exception cref="KeyNotFoundException">No definition has the requested identity.</exception>
    public T Get(ContentId<T> id) =>
        _byId.TryGetValue(id, out var definition)
            ? definition
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No {typeof(T).Name} with id '{id.Value:D}' exists in the catalog.")
            );

    /// <summary>Attempts to get one definition by identity.</summary>
    /// <param name="id">The identity to look up.</param>
    /// <param name="definition">The matching definition, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the identity exists.</returns>
    public bool TryGet(ContentId<T> id, [MaybeNullWhen(false)] out T definition) =>
        _byId.TryGetValue(id, out definition);
}
