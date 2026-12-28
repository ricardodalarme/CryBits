using System.Text;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Text;

/// <summary>
/// The names and sentences a game maker types. The game stores them under keys, which the editor makes.
/// </summary>
internal static class GameText
{
    /// <summary>The text of a key in the game's main language, or the key itself when it has none.</summary>
    public static string Read(LocalizationSet text, LocalizationKey key) =>
        key.IsEmpty ? string.Empty
        : text.TryGet(key, out var value) ? value
        : key.Value;

    /// <summary>
    /// The key to store for <paramref name="value"/> and the edit that gives it that text. A key that
    /// already exists is kept, so renaming never breaks what refers to it.
    /// </summary>
    /// <returns>No key when the text is empty; no edit when the key already reads that way.</returns>
    public static (LocalizationKey Key, WorkspaceEdit? Edit) Write(
        LocalizationSet text,
        LocalizationKey current,
        string value,
        string prefix,
        string suffix
    )
    {
        value = value.Trim();
        if (value.Length == 0)
        {
            return (LocalizationKey.Empty, null);
        }

        var key = current;
        if (key.IsEmpty)
        {
            var stem = Slug(value, prefix);
            key = new LocalizationKey($"{prefix}.{stem}.{suffix}");
            for (var number = 2; Exists(text, key); number++)
            {
                key = new LocalizationKey($"{prefix}.{stem}-{number}.{suffix}");
            }
        }
        else if (Read(text, key) == value)
        {
            return (key, null);
        }

        return (key, new SetLocalizationEdit(text.FallbackLocale, key, value));
    }

    /// <summary>A short name fit for a key or a file.</summary>
    public static string Slug(string value, string fallback)
    {
        var slug = new StringBuilder();
        foreach (var letter in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(letter))
            {
                slug.Append(letter);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }

            if (slug.Length == 32)
            {
                break;
            }
        }

        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? fallback : result;
    }

    private static bool Exists(LocalizationSet text, LocalizationKey key) =>
        text.Locales.Values.Any(locale => locale.Entries.ContainsKey(key));
}
