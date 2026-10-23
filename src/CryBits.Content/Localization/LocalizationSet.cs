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
/// Locale codes are compared ordinally and the set holds no mutable state.
/// </para>
/// </remarks>
public sealed record LocalizationSet
{
    /// <summary>A set with no catalogs whose fallback locale is <c>en</c>.</summary>
    /// <remarks>Resolution against the empty set always returns the key text.</remarks>
    public static LocalizationSet Empty { get; } =
        new(ImmutableDictionary<string, LocalizationCatalog>.Empty, "en");

    /// <summary>Creates a localization set.</summary>
    /// <param name="locales">The catalogs indexed by locale code.</param>
    /// <param name="fallbackLocale">The locale consulted when the requested locale misses a key.</param>
    /// <exception cref="ArgumentNullException"><paramref name="locales"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="fallbackLocale"/> is empty or whitespace, a catalog is <see langword="null"/>,
    /// or a catalog locale differs from its dictionary key.
    /// </exception>
    public LocalizationSet(
        ImmutableDictionary<string, LocalizationCatalog> locales,
        string fallbackLocale)
    {
        ArgumentNullException.ThrowIfNull(locales);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackLocale);

        foreach (var pair in locales)
        {
            if (pair.Value is null)
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The catalog for locale '{pair.Key}' is null."),
                    nameof(locales));
            }

            if (!string.Equals(pair.Key, pair.Value.Locale, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    FormattableString.Invariant(
                        $"The catalog locale '{pair.Value.Locale}' does not match its key '{pair.Key}'."),
                    nameof(locales));
            }
        }

        Locales = locales;
        FallbackLocale = fallbackLocale;
    }

    /// <summary>The catalogs indexed by locale code.</summary>
    public ImmutableDictionary<string, LocalizationCatalog> Locales { get; }

    /// <summary>The locale consulted when the requested locale misses a key.</summary>
    public string FallbackLocale { get; }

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

        if (!string.Equals(locale, FallbackLocale, StringComparison.Ordinal) &&
            Locales.TryGetValue(FallbackLocale, out var fallback) &&
            fallback.TryGet(key, out value))
        {
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>Returns <see langword="true"/> when any locale defines the key.</summary>
    /// <param name="key">The key to check.</param>
    /// <returns><see langword="true"/> when at least one catalog contains the key.</returns>
    /// <remarks>
    /// This is the check content validation uses to report missing keys; it does not apply locale
    /// fallback because the question is whether the key exists at all.
    /// </remarks>
    public bool HasKey(LocalizationKey key)
    {
        foreach (var pair in Locales)
        {
            if (pair.Value.Contains(key))
            {
                return true;
            }
        }

        return false;
    }
}
