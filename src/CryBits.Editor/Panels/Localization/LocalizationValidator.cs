using System.Collections.Immutable;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;

namespace CryBits.Editor.Panels.Localization;

/// <summary>
/// Reports missing keys (a key only in another locale, or a fallback key a locale has not translated) and
/// <c>{0}</c>/<c>{name}</c> placeholder mismatches against the fallback locale.
/// </summary>
/// <remarks>
/// Diagnostics use <c>localization/{locale}/{key}</c> sources so the shell can navigate to the exact locale
/// and key. Empty-text warnings stay with <c>ContentValidator</c>.
/// </remarks>
internal static class LocalizationValidator
{
    private const string Prefix = "localization/";

    public static ImmutableArray<Diagnostic> Diagnose(LocalizationSet set)
    {
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        var fallback = set.FallbackLocale;
        foreach (var key in LocalizationTable.Keys(set))
        {
            if (!set.ContainsInLocale(key, fallback))
            {
                diagnostics.Add(
                    new Diagnostic(
                        LocalizationDiagnosticCodes.MissingFallbackKey,
                        DiagnosticSeverity.Error,
                        FormattableString.Invariant(
                            $"The fallback locale '{fallback}' does not define the key '{key.Value}'."
                        ),
                        Source(fallback, key)
                    )
                );
                continue;
            }

            var fallbackText = set.Locales[fallback].Get(key);
            foreach (var locale in set.SortedLocales.Where(locale => locale != fallback))
            {
                if (!set.ContainsInLocale(key, locale))
                {
                    diagnostics.Add(
                        new Diagnostic(
                            LocalizationDiagnosticCodes.MissingTranslation,
                            DiagnosticSeverity.Warning,
                            FormattableString.Invariant(
                                $"The locale '{locale}' does not translate the key '{key.Value}'."
                            ),
                            Source(locale, key)
                        )
                    );
                }
                else if (Placeholders(fallbackText, set.Locales[locale].Get(key)) is { } differences)
                {
                    diagnostics.Add(
                        new Diagnostic(
                            LocalizationDiagnosticCodes.PlaceholderMismatch,
                            DiagnosticSeverity.Error,
                            FormattableString.Invariant(
                                $"The translation for '{key.Value}' in '{locale}' differs from '{fallback}' placeholders: {differences}."
                            ),
                            Source(locale, key)
                        )
                    );
                }
            }
        }

        return diagnostics.ToImmutable();
    }

    /// <summary>The locale and key a diagnostic source of this editor names.</summary>
    public static bool TryResolve(string? source, out DocumentPath path)
    {
        path = default;
        if (source is null || !source.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var remainder = source[Prefix.Length..];
        var slash = remainder.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0 || slash == remainder.Length - 1)
        {
            return false;
        }

        path = DocumentPath.Localization(remainder[..slash], new LocalizationKey(remainder[(slash + 1)..]));
        return true;
    }

    private static string? Placeholders(string fallbackText, string translation)
    {
        if (!LocalizationPlaceholders.Mismatch(fallbackText, translation, out var missing, out var extra))
        {
            return null;
        }

        var differences = new List<string>(2);
        if (!missing.IsDefaultOrEmpty)
        {
            differences.Add("missing " + string.Join(", ", missing));
        }

        if (!extra.IsDefaultOrEmpty)
        {
            differences.Add("unexpected " + string.Join(", ", extra));
        }

        return string.Join("; ", differences);
    }

    private static string Source(string locale, LocalizationKey key) =>
        FormattableString.Invariant($"{Prefix}{locale}/{key.Value}");
}
