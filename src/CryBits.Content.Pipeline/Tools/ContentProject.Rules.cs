using System.Text.Json.Nodes;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>One localization entry as text.</summary>
/// <param name="Locale">The locale code.</param>
/// <param name="Key">The localization key.</param>
/// <param name="Text">The localized text.</param>
public sealed record LocalizationEntry(string Locale, string Key, string Text);

public sealed partial class ContentProject
{
    /// <summary>Reads the full rules document.</summary>
    /// <returns>
    /// The rules as authoring JSON, including <c>fallbackLocale</c> and every rule group.
    /// </returns>
    public JsonObject ReadRules()
    {
        var snapshot = Snapshot;
        return RulesDocument.Write(snapshot.Rules, snapshot.Localization.FallbackLocale);
    }

    /// <summary>Changes some rule tunables from a partial JSON object.</summary>
    /// <param name="changes">The fields to change; nested groups are merged per field.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The changed rules are invalid or the patch is unknown.</exception>
    public ContentEditResult ChangeRules(JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ContentDocumentCodec.RequireKnownRulesPatch(changes);

        var snapshot = Snapshot;
        if (changes["fallbackLocale"] is { } fallbackNode)
        {
            var requested = fallbackNode.GetValue<string>();
            if (!string.Equals(requested, snapshot.Localization.FallbackLocale, StringComparison.Ordinal))
            {
                throw new ContentToolException(
                    "content.rules.fallback-locale",
                    FormattableString.Invariant(
                        $"The fallback locale is '{snapshot.Localization.FallbackLocale}' and changing it is not supported by this tool."
                    )
                );
            }
        }

        var current = RulesDocument.Write(snapshot.Rules, snapshot.Localization.FallbackLocale);
        ContentDocumentCodec.ApplyPatch(current, changes);
        var rules = ContentDocumentCodec.ParseRules(current, "tool/rules.json");
        return ApplyEdits([new SetRuleEdit(rules)]);
    }

    /// <summary>Lists localization entries, optionally for one locale.</summary>
    /// <param name="locale">The locale to list, or <see langword="null"/> for every locale.</param>
    /// <returns>The entries in locale and key order.</returns>
    /// <exception cref="ContentToolException">The locale code is invalid.</exception>
    public IReadOnlyList<LocalizationEntry> ListLocalization(string? locale = null)
    {
        if (locale is not null)
        {
            RequireLocale(locale);
        }

        var localization = Snapshot.Localization;
        var rows = new List<LocalizationEntry>();
        foreach (var code in localization.SortedLocales)
        {
            if (locale is not null && !string.Equals(code, locale, StringComparison.Ordinal))
            {
                continue;
            }

            var catalog = localization.Locales[code];
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                rows.Add(new LocalizationEntry(code, entry.Key.Value, entry.Value));
            }
        }

        return rows;
    }

    /// <summary>Reads one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <returns>The localized text.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid or the entry is absent.</exception>
    public string ReadLocalization(string locale, string key)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        if (!Snapshot.Localization.TryGet(localizationKey, locale, out var text))
        {
            throw new ContentToolException(
                "content.localization.not-found",
                FormattableString.Invariant($"Locale '{locale}' has no entry '{localizationKey.Value}'.")
            );
        }

        return text;
    }

    /// <summary>Creates or changes one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <param name="text">The localized text.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid.</exception>
    public ContentEditResult SetLocalization(string locale, string key, string text)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        ArgumentNullException.ThrowIfNull(text);
        return ApplyEdits([new SetLocalizationEdit(locale, localizationKey, text)]);
    }

    /// <summary>Deletes one localization entry.</summary>
    /// <param name="locale">The locale code.</param>
    /// <param name="key">The localization key.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The locale or key is invalid or the entry is absent.</exception>
    public ContentEditResult DeleteLocalization(string locale, string key)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        if (!Snapshot.Localization.ContainsInLocale(localizationKey, locale))
        {
            throw new ContentToolException(
                "content.localization.not-found",
                FormattableString.Invariant($"Locale '{locale}' has no entry '{localizationKey.Value}'.")
            );
        }

        return ApplyEdits([new SetLocalizationEdit(locale, localizationKey, null)]);
    }

    private static void RequireLocale(string locale)
    {
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > 32)
        {
            throw InvalidLocale(locale, "a locale code is 1 to 32 letters, digits, '-' or '_'");
        }

        var previousSeparator = true;
        for (var index = 0; index < locale.Length; index++)
        {
            var character = locale[index];
            if (char.IsAsciiLetterOrDigit(character))
            {
                previousSeparator = false;
                continue;
            }

            if (character is '-' or '_' && !previousSeparator && index < locale.Length - 1)
            {
                previousSeparator = true;
                continue;
            }

            throw InvalidLocale(
                locale,
                "a locale code must start with a letter or digit and use single '-' or '_' separators"
            );
        }
    }

    private static ContentToolException InvalidLocale(string locale, string reason) =>
        new("content.locale.invalid", FormattableString.Invariant($"'{locale}' is not a safe locale code: {reason}."));

    private static LocalizationKey RequireLocalizationKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 512)
        {
            throw new ContentToolException(
                "content.localization.invalid-key",
                "A localization key must be non-empty and at most 512 characters."
            );
        }

        foreach (var character in key)
        {
            if (char.IsControl(character))
            {
                throw new ContentToolException(
                    "content.localization.invalid-key",
                    "A localization key must not contain control characters."
                );
            }
        }

        return new LocalizationKey(key);
    }
}
