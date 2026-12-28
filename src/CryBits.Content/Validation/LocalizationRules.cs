using CryBits.Content.Catalogs;
using CryBits.Content.Localization;

namespace CryBits.Content.Validation;

/// <summary>
/// Localization rules: every referenced key resolves in the fallback locale and no translation is
/// empty.
/// </summary>
/// <remarks>
/// <para>
/// The fallback locale is the completeness baseline: a key that exists only in another locale cannot
/// be resolved from every client, so it counts as missing. Missing keys are reported once per key,
/// after a deterministic sweep of definitions and maps, because the fix is one catalog entry.
/// </para>
/// <para>
/// An empty or whitespace translation is a warning, not an error: the key exists and the content can
/// still be validated, but the rendered text is blank. Whether a warning blocks publishing is the
/// W2-H publish policy's decision; this validator only records the defect and never decides
/// publishability from a warning.
/// </para>
/// </remarks>
internal static class LocalizationRules
{
    /// <summary>Runs the localization rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        ValidateTranslations(context);

        foreach (var key in CollectReferencedKeys(context))
        {
            if (!context.Localization.HasKey(key))
            {
                context.Error(
                    ValidationCodes.MissingKey,
                    FormattableString.Invariant(
                        $"The fallback locale '{context.Localization.FallbackLocale}' does not define the key '{key.Value}'."
                    ),
                    key.Value
                );
            }
        }
    }

    private static void ValidateTranslations(ValidationContext context)
    {
        foreach (var locale in context.Localization.SortedLocales)
        {
            var catalog = context.Localization.Locales[locale];
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                if (!string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                context.Warning(
                    ValidationCodes.EmptyTranslation,
                    FormattableString.Invariant(
                        $"The locale '{locale}' defines the key '{entry.Key.Value}' with empty text."
                    ),
                    entry.Key.Value
                );
            }
        }
    }

    private static List<LocalizationKey> CollectReferencedKeys(ValidationContext context)
    {
        var keys = new List<LocalizationKey>();
        var seen = new HashSet<LocalizationKey>();
        var roots = context
            .Definitions.Catalogs.SelectMany(static catalog => catalog.Definitions)
            .Concat(context.Maps.Items.Select(static map => (object)map.Definition));

        foreach (var root in roots)
        {
            foreach (var (_, key, _) in ContentWalk.Find<LocalizationKey>(root))
            {
                if (!key.IsEmpty && seen.Add(key))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }
}
