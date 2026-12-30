using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Localization;

/// <summary>Every key of every locale, seen from one locale.</summary>
internal static class LocalizationTable
{
    public static SortedSet<LocalizationKey> Keys(LocalizationSet set)
    {
        var keys = new SortedSet<LocalizationKey>();
        foreach (var locale in set.SortedLocales)
        {
            keys.UnionWith(set.Locales[locale].SortedKeys);
        }

        return keys;
    }

    public static IReadOnlyList<LocalizationEntryRow> Rows(LocalizationSet set, string locale) =>
        [
            .. Keys(set)
                .Select(key =>
                {
                    var hasValue = set.ContainsInLocale(key, locale);
                    var hasFallback = set.ContainsInLocale(key, set.FallbackLocale);
                    return new LocalizationEntryRow(
                        key,
                        locale,
                        hasValue,
                        hasValue ? set.Locales[locale].Get(key) : string.Empty,
                        hasFallback,
                        hasFallback ? set.Locales[set.FallbackLocale].Get(key) : string.Empty
                    );
                }),
        ];
}
