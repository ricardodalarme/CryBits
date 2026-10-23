using CryBits.Content.Compiler.Diagnostics;
using CryBits.Content.Localization;
using System.Collections.Immutable;

namespace CryBits.Content.Compiler.Authoring;

/// <summary>
/// Maps localized text documents to the immutable localization set.
/// </summary>
/// <remarks>
/// <para>
/// One file describes one locale. A locale may be split across files only when the keys do not
/// overlap; two definitions of the same key are a duplicate diagnostic. Entries are stored in ordinal
/// key order by <see cref="LocalizationCatalog"/> itself, so file order never reaches the bundle.
/// </para>
/// <para>
/// Every localized string contributes its codepoints to the font coverage set, which is how the font
/// pipeline learns which non-ASCII glyphs the content actually displays.
/// </para>
/// </remarks>
internal static class LocalizationMapper
{
    /// <summary>The localization set and the text codepoints it uses.</summary>
    /// <param name="Set">The mapped set.</param>
    /// <param name="Codepoints">The distinct codepoints used by authored text.</param>
    internal readonly record struct MappedLocalization(
        LocalizationSet Set,
        ImmutableArray<int> Codepoints);

    /// <summary>Maps every localization document.</summary>
    /// <param name="documents">The parsed documents with their root-relative paths.</param>
    /// <param name="fallbackLocale">The fallback locale code from the rules document.</param>
    /// <param name="diagnostics">The compile diagnostic bag.</param>
    /// <returns>The mapped localization set.</returns>
    internal static MappedLocalization Map(
        IEnumerable<(string Path, LocalizationDocumentDto Document)> documents,
        string fallbackLocale,
        CompileDiagnosticBag diagnostics)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(diagnostics);

        var locales = new Dictionary<string, Dictionary<LocalizationKey, string>>(StringComparer.Ordinal);
        var codepoints = new HashSet<int>();

        foreach (var (relativePath, document) in documents)
        {
            var source = CompileSources.Document(relativePath);
            var locale = AuthoringValues.OptionalText(document.Locale);
            if (locale is null)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidDocument,
                    "A localization document requires a locale code.",
                    source,
                    "Add a non-empty 'locale' such as 'en'.");
                continue;
            }

            if (!locales.TryGetValue(locale, out var entries))
            {
                entries = new Dictionary<LocalizationKey, string>();
                locales.Add(locale, entries);
            }

            if (document.Entries is not { } documentEntries)
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.InvalidDocument,
                    FormattableString.Invariant($"The locale '{locale}' has no entries object."),
                    source,
                    "Add an 'entries' object keyed by localization key.");
                continue;
            }

            foreach (var pair in documentEntries)
            {
                var key = new LocalizationKey(pair.Key);
                if (key.IsEmpty)
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidDocument,
                        "A localization entry has an empty key.",
                        source,
                        "Give the entry a non-empty key.");
                    continue;
                }

                if (pair.Value is null)
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.InvalidDocument,
                        FormattableString.Invariant($"The key '{pair.Key}' has null text in locale '{locale}'."),
                        source,
                        "Set the entry to a string value.");
                    continue;
                }

                if (!entries.TryAdd(key, pair.Value))
                {
                    diagnostics.Error(
                        CompileDiagnosticCodes.DuplicateId,
                        FormattableString.Invariant(
                            $"The key '{pair.Key}' is defined twice in locale '{locale}'."),
                        source,
                        "Keep one definition of the key.");
                    continue;
                }

                AddCodepoints(pair.Value, codepoints);
            }
        }

        var builder = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>(StringComparer.Ordinal);
        foreach (var pair in locales)
        {
            var catalogEntries = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
            foreach (var entry in pair.Value)
            {
                catalogEntries.Add(entry.Key, entry.Value);
            }

            builder.Add(pair.Key, new LocalizationCatalog(pair.Key, catalogEntries.ToImmutable()));
        }

        LocalizationSet set;
        try
        {
            set = new LocalizationSet(builder.ToImmutable(), fallbackLocale);
        }
        catch (ArgumentException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                FormattableString.Invariant($"The localization set is invalid: {exception.Message}"),
                CompileSources.Document("localization"),
                FormattableString.Invariant($"Add a catalog for the fallback locale '{fallbackLocale}'."));
            set = LocalizationSet.Empty;
        }

        var ordered = new int[codepoints.Count];
        codepoints.CopyTo(ordered);
        Array.Sort(ordered);

        return new MappedLocalization(set, ImmutableArray.Create(ordered));
    }

    /// <summary>Adds the Unicode scalar values of a string to a sorted-on-build set.</summary>
    /// <param name="text">The text to scan.</param>
    /// <param name="codepoints">The codepoint set.</param>
    internal static void AddCodepoints(string text, HashSet<int> codepoints)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            codepoints.Add(rune.Value);
        }
    }
}
