using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Localization;

/// <summary>
/// Extracts and compares the <c>{0}</c> and <c>{name}</c> placeholders in localized text.
/// </summary>
/// <remarks>
/// A translation must keep the placeholder set of the fallback locale: a missing argument renders a broken
/// format string and an extra argument is almost always a copy/paste mistake. Escaped braces (<c>{{</c> and
/// <c>}}</c>) are literal text and are not placeholders.
/// </remarks>
public static class LocalizationPlaceholders
{
    /// <summary>Extracts the distinct placeholders in deterministic ordinal order.</summary>
    /// <param name="text">The localized text, or <see langword="null"/> for empty text.</param>
    /// <returns>The placeholder tokens, each including its braces, such as <c>{0}</c> or <c>{name}</c>.</returns>
    public static ImmutableArray<string> Extract(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new SortedSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '{')
            {
                if (index + 1 < text.Length && text[index + 1] == '{')
                {
                    index++;
                    continue;
                }

                int close = text.IndexOf('}', index + 1);
                if (close <= index + 1)
                {
                    continue;
                }

                ReadOnlySpan<char> inner = text.AsSpan(index + 1, close - index - 1);
                var valid = true;
                foreach (char part in inner)
                {
                    if (!char.IsAsciiLetterOrDigit(part) && part is not ('_' or '-' or '.'))
                    {
                        valid = false;
                        break;
                    }
                }

                if (valid)
                {
                    found.Add("{" + inner.ToString() + "}");
                }

                index = close;
            }
            else if (character == '}' && index + 1 < text.Length && text[index + 1] == '}')
            {
                index++;
            }
        }

        return [.. found];
    }

    /// <summary>Compares the placeholder sets of a fallback text and a translation.</summary>
    /// <param name="fallbackText">The fallback-locale text.</param>
    /// <param name="translationText">The translated text.</param>
    /// <param name="missing">Placeholders present in the fallback but absent from the translation.</param>
    /// <param name="extra">Placeholders present in the translation but absent from the fallback.</param>
    /// <returns><see langword="true"/> when the placeholder sets differ.</returns>
    public static bool Mismatch(
        string? fallbackText,
        string? translationText,
        out ImmutableArray<string> missing,
        out ImmutableArray<string> extra)
    {
        ImmutableArray<string> expected = Extract(fallbackText);
        ImmutableArray<string> actual = Extract(translationText);

        missing = [.. expected.Where(placeholder => !actual.Contains(placeholder, StringComparer.Ordinal))];
        extra = [.. actual.Where(placeholder => !expected.Contains(placeholder, StringComparer.Ordinal))];
        return !missing.IsDefaultOrEmpty || !extra.IsDefaultOrEmpty;
    }
}
