using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Localization;

/// <summary>
/// The immutable localization entries of one locale.
/// </summary>
/// <remarks>
/// <para>
/// A catalog only answers questions about its own locale. Locale fallback is the responsibility of
/// <see cref="LocalizationSet"/>.
/// </para>
/// <para>
/// Bundle serialization must iterate <see cref="EntriesSortedByKey"/> (or <see cref="SortedKeys"/>)
/// rather than the raw dictionary, so the emitted entry order is identical in every process.
/// </para>
/// </remarks>
public sealed record LocalizationCatalog
{
    /// <summary>Creates a locale catalog.</summary>
    /// <param name="locale">The locale code, such as <c>en</c> or <c>pt-BR</c>.</param>
    /// <param name="entries">The localized text indexed by key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="locale"/> or <paramref name="entries"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="locale"/> is empty or whitespace.</exception>
    public LocalizationCatalog(string locale, ImmutableDictionary<LocalizationKey, string> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentNullException.ThrowIfNull(entries);

        Locale = locale;
        Entries = entries;

        var keys = new LocalizationKey[entries.Count];
        var index = 0;
        foreach (var key in entries.Keys)
        {
            keys[index++] = key;
        }

        Array.Sort(keys, static (left, right) => left.CompareTo(right));
        SortedKeys = ImmutableArray.Create(keys);

        var sortedEntries = ImmutableArray.CreateBuilder<KeyValuePair<LocalizationKey, string>>(keys.Length);
        foreach (var key in keys)
        {
            sortedEntries.Add(new KeyValuePair<LocalizationKey, string>(key, entries[key]));
        }

        EntriesSortedByKey = sortedEntries.MoveToImmutable();
    }

    /// <summary>The locale code of this catalog.</summary>
    public string Locale { get; }

    /// <summary>The localized text indexed by key.</summary>
    public ImmutableDictionary<LocalizationKey, string> Entries { get; }

    /// <summary>The keys in deterministic ordinal order.</summary>
    /// <remarks>Use this order when serializing a localization bundle.</remarks>
    public ImmutableArray<LocalizationKey> SortedKeys { get; }

    /// <summary>The entries in deterministic key order.</summary>
    /// <remarks>Use this order when serializing a localization bundle.</remarks>
    public ImmutableArray<KeyValuePair<LocalizationKey, string>> EntriesSortedByKey { get; }

    /// <summary>The number of entries in the catalog.</summary>
    public int Count => Entries.Count;

    /// <summary>Returns <see langword="true"/> when this locale defines the key.</summary>
    /// <param name="key">The key to check.</param>
    /// <returns><see langword="true"/> when the key is present in this locale only.</returns>
    public bool Contains(LocalizationKey key) => Entries.ContainsKey(key);

    /// <summary>Gets the text of a key in this locale.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <returns>The localized text.</returns>
    /// <exception cref="KeyNotFoundException">This locale does not define the key.</exception>
    public string Get(LocalizationKey key) =>
        Entries.TryGetValue(key, out var value)
            ? value
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"Locale '{Locale}' does not define the key '{key}'.")
            );

    /// <summary>Attempts to get the text of a key in this locale.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <param name="value">The localized text, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when this locale defines the key.</returns>
    public bool TryGet(LocalizationKey key, [MaybeNullWhen(false)] out string value) =>
        Entries.TryGetValue(key, out value);
}
