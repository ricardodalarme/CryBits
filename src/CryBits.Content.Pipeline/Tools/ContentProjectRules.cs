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

/// <summary>Reads and changes rules and localization entries in a <see cref="ContentProject"/>.</summary>
internal sealed class ContentProjectRules
{
    private readonly ContentProject _project;

    public ContentProjectRules(ContentProject project)
    {
        _project = project;
    }

    public JsonObject ReadRules()
    {
        var snapshot = _project.Snapshot;
        return RulesDocument.Write(snapshot.Rules, snapshot.Localization.FallbackLocale);
    }

    public ContentEditResult ChangeRules(JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ContentDocumentCodec.RequireKnownRulesPatch(changes);

        var snapshot = _project.Snapshot;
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
        return _project.ApplyEdits([new SetRuleEdit(rules)]);
    }

    public IReadOnlyList<LocalizationEntry> ListLocalization(string? locale = null)
    {
        if (locale is not null)
        {
            RequireLocale(locale);
        }

        var localization = _project.Snapshot.Localization;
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

    public string ReadLocalization(string locale, string key)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        if (!_project.Snapshot.Localization.TryGet(localizationKey, locale, out var text))
        {
            throw new ContentToolException(
                "content.localization.not-found",
                FormattableString.Invariant($"Locale '{locale}' has no entry '{localizationKey.Value}'.")
            );
        }

        return text;
    }

    public ContentEditResult SetLocalization(string locale, string key, string text)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        ArgumentNullException.ThrowIfNull(text);
        return _project.ApplyEdits([new SetLocalizationEdit(locale, localizationKey, text)]);
    }

    public ContentEditResult DeleteLocalization(string locale, string key)
    {
        RequireLocale(locale);
        var localizationKey = RequireLocalizationKey(key);
        if (!_project.Snapshot.Localization.ContainsInLocale(localizationKey, locale))
        {
            throw new ContentToolException(
                "content.localization.not-found",
                FormattableString.Invariant($"Locale '{locale}' has no entry '{localizationKey.Value}'.")
            );
        }

        return _project.ApplyEdits([new SetLocalizationEdit(locale, localizationKey, null)]);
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
