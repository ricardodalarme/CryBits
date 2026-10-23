using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Localization;

/// <summary>
/// The immutable localization entries of one locale.
/// </summary>
/// <remarks>
/// A catalog only answers questions about its own locale. Locale fallback is the responsibility of
/// <see cref="LocalizationSet"/>.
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
    }

    /// <summary>The locale code of this catalog.</summary>
    public string Locale { get; }

    /// <summary>The localized text indexed by key.</summary>
    public ImmutableDictionary<LocalizationKey, string> Entries { get; }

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
                FormattableString.Invariant($"Locale '{Locale}' does not define the key '{key}'."));

    /// <summary>Attempts to get the text of a key in this locale.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <param name="value">The localized text, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when this locale defines the key.</returns>
    public bool TryGet(LocalizationKey key, [MaybeNullWhen(false)] out string value) =>
        Entries.TryGetValue(key, out value);
}
