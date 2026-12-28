using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace CryBits.Content.Localization;

/// <summary>
/// All localization catalogs of a content snapshot, with a defined fallback order.
/// </summary>
/// <remarks>
/// <para>
/// Resolution order is the requested locale, then the fallback locale, then the key text. Missing
/// keys are never silently replaced with an empty string: the key itself is visible so content
/// validation can report it.
/// </para>
/// <para>
/// A non-empty set must contain a catalog for <see cref="FallbackLocale"/>; otherwise a key could be
/// resolved only in some locales and content validation would be ambiguous. An empty set is the one
/// allowed exception, so <see cref="Empty"/> remains valid. Construction throws
/// <see cref="ArgumentException"/> when the rule is violated.
/// </para>
/// <para>
/// Locale codes are compared ordinally and the set holds no mutable state.
/// <see cref="SortedLocales"/> is the deterministic iteration order; serialize bundles in that order.
/// </para>
/// </remarks>
public sealed record LocalizationSet
{
    /// <summary>A set with no catalogs whose fallback locale is <c>en</c>.</summary>
    /// <remarks>Resolution against the empty set always returns the key text.</remarks>
    public static LocalizationSet Empty { get; } = new([], "en");

    /// <summary>Creates a localization set.</summary>
    /// <param name="locales">The catalogs indexed by locale code.</param>
    /// <param name="fallbackLocale">The locale consulted when the requested locale misses a key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="locales"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="fallbackLocale"/> is empty or whitespace, a catalog is <see langword="null"/>,
    /// a catalog locale differs from its dictionary key, or a non-empty set has no catalog for
    /// <paramref name="fallbackLocale"/>.
    /// </exception>
    public LocalizationSet(ImmutableDictionary<string, LocalizationCatalog> locales, string fallbackLocale)
    {
        ArgumentNullException.ThrowIfNull(locales);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackLocale);

        foreach (var pair in locales)
        {
            if (pair.Value is null)
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The catalog for locale '{pair.Key}' is null."),
                    nameof(locales)
                );
            }

            if (!string.Equals(pair.Key, pair.Value.Locale, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The catalog locale '{pair.Value.Locale}' does not match its key '{pair.Key}'."
                    ),
                    nameof(locales)
                );
            }
        }

        if (locales.Count > 0 && !locales.ContainsKey(fallbackLocale))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The fallback locale '{fallbackLocale}' must exist in a non-empty localization set."
                ),
                nameof(fallbackLocale)
            );
        }

        var localeCodes = new string[locales.Count];
        var index = 0;
        foreach (var locale in locales.Keys)
        {
            localeCodes[index++] = locale;
        }

        Array.Sort(localeCodes, StringComparer.Ordinal);

        Locales = locales;
        FallbackLocale = fallbackLocale;
        SortedLocales = ImmutableArray.Create(localeCodes);
    }

    /// <summary>The catalogs indexed by locale code.</summary>
    public ImmutableDictionary<string, LocalizationCatalog> Locales { get; }

    /// <summary>The locale consulted when the requested locale misses a key.</summary>
    public string FallbackLocale { get; }

    /// <summary>The locale codes in deterministic ordinal order.</summary>
    /// <remarks>Use this order when serializing a localization bundle.</remarks>
    public ImmutableArray<string> SortedLocales { get; }

    /// <summary>Gets localized text using the fallback locale as the requested locale.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <returns>
    /// The text from <see cref="FallbackLocale"/>, or the key text when no locale defines the key.
    /// </returns>
    public string Get(LocalizationKey key) => Get(key, FallbackLocale);

    /// <summary>Gets localized text with locale fallback.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <param name="locale">The preferred locale code.</param>
    /// <returns>
    /// The text from <paramref name="locale"/>, then from <see cref="FallbackLocale"/>, then the key
    /// text when neither locale defines the key.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="locale"/> is <see langword="null"/>.</exception>
    public string Get(LocalizationKey key, string locale) =>
        TryGet(key, locale, out var value) ? value : key.ToString();

    /// <summary>Attempts to resolve localized text using the fallback locale as the requested locale.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <param name="value">The resolved text, or <see langword="null"/> when no locale defines the key.</param>
    /// <returns><see langword="true"/> when a locale defines the key.</returns>
    public bool TryGet(LocalizationKey key, [MaybeNullWhen(false)] out string value) =>
        TryGet(key, FallbackLocale, out value);

    /// <summary>Attempts to resolve localized text with locale fallback.</summary>
    /// <param name="key">The key to resolve.</param>
    /// <param name="locale">The preferred locale code.</param>
    /// <param name="value">The resolved text, or <see langword="null"/> when no locale defines the key.</param>
    /// <returns><see langword="true"/> when the requested or fallback locale defines the key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="locale"/> is <see langword="null"/>.</exception>
    public bool TryGet(LocalizationKey key, string locale, [MaybeNullWhen(false)] out string value)
    {
        ArgumentNullException.ThrowIfNull(locale);

        if (Locales.TryGetValue(locale, out var catalog) && catalog.TryGet(key, out value))
        {
            return true;
        }

        if (
            !string.Equals(locale, FallbackLocale, StringComparison.Ordinal)
            && Locales.TryGetValue(FallbackLocale, out var fallback)
            && fallback.TryGet(key, out value)
        )
        {
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Returns <see langword="true"/> when the fallback locale defines the key.</summary>
    /// <param name="key">The key to check.</param>
    /// <returns><see langword="true"/> when the <see cref="FallbackLocale"/> catalog contains the key.</returns>
    /// <remarks>
    /// <para>
    /// This is the completeness check content validation uses: every definition name and description
    /// must exist in the fallback locale, because that locale is the one every other locale falls back
    /// to. A key that exists only in a non-fallback locale is therefore not complete.
    /// </para>
    /// <para>
    /// Use <see cref="ContainsInLocale"/> when a specific locale must be checked instead, and
    /// <see cref="TryGet(LocalizationKey, string, out string)"/> when fallback resolution is wanted.
    /// </para>
    /// </remarks>
    public bool HasKey(LocalizationKey key) =>
        Locales.TryGetValue(FallbackLocale, out var fallback) && fallback.Contains(key);

    /// <summary>Returns <see langword="true"/> when a specific locale defines the key.</summary>
    /// <param name="key">The key to check.</param>
    /// <param name="locale">The locale code to inspect. No fallback is applied.</param>
    /// <returns><see langword="true"/> when that locale exists and defines the key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="locale"/> is <see langword="null"/>.</exception>
    public bool ContainsInLocale(LocalizationKey key, string locale)
    {
        ArgumentNullException.ThrowIfNull(locale);

        return Locales.TryGetValue(locale, out var catalog) && catalog.Contains(key);
    }
}
