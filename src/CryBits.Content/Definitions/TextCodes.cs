using System.Collections.Immutable;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;

namespace CryBits.Content.Definitions;

/// <summary>
/// The codes a writer puts in an event's words: <c>{name}</c>, <c>{time}</c>, <c>{var.key}</c> and
/// <c>{world.key}</c>. The server sends the values and the game window puts them in.
/// </summary>
public static class TextCodes
{
    /// <summary>The most codes besides <c>{name}</c> that one question with its answers can use.</summary>
    public const int MaxCodes = 8;

    /// <summary>The words a command shows: a line, a notice, or a question and its answers.</summary>
    /// <param name="command">The command.</param>
    public static ImmutableArray<LocalizationKey> Keys(EventCommand? command) =>
        command switch
        {
            SayCommand say => [say.Text],
            NoticeCommand notice => [notice.Text],
            ChoicesCommand question => [question.Text, .. question.Choices.Select(static choice => choice.Text)],
            _ => [],
        };

    /// <summary>The words of one node of a conversation and its answers.</summary>
    /// <param name="node">The node.</param>
    public static ImmutableArray<LocalizationKey> Keys(DialogueNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return
        [
            node.Text,
            .. node.Choices.Select(static choice => choice.Text),
            .. node
                .Choices.Where(static choice => !choice.LockedText.IsEmpty)
                .Select(static choice => choice.LockedText),
        ];
    }

    /// <summary>
    /// The codes some words use in any language, without <c>{name}</c>, in a fixed order both sides agree on.
    /// </summary>
    /// <param name="words">The game's words.</param>
    /// <param name="keys">The words shown together.</param>
    public static ImmutableArray<string> Of(LocalizationSet words, IEnumerable<LocalizationKey> keys)
    {
        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            foreach (var locale in words.SortedLocales)
            {
                if (words.Locales[locale].Entries.TryGetValue(key, out var text))
                {
                    Collect(text, codes);
                }
            }
        }

        return [.. codes.Take(MaxCodes)];
    }

    /// <summary>Puts the values where their codes are written.</summary>
    /// <param name="text">The words.</param>
    /// <param name="codes">The codes, as <see cref="Of"/> gave them.</param>
    /// <param name="values">One value for each code; a code without one is left as written.</param>
    public static string Fill(string text, ImmutableArray<string> codes, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(values);

        for (var index = 0; index < codes.Length && index < values.Count; index++)
        {
            text = text.Replace("{" + codes[index] + "}", values[index], StringComparison.Ordinal);
        }

        return text;
    }

    private static void Collect(string text, SortedSet<string> codes)
    {
        for (var open = text.IndexOf('{', StringComparison.Ordinal); open >= 0; )
        {
            var close = text.IndexOf('}', open + 1, StringComparison.Ordinal);
            if (close < 0)
            {
                return;
            }

            var code = text[(open + 1)..close];
            if (
                code == "time"
                || code.StartsWith("var.", StringComparison.Ordinal)
                || code.StartsWith("world.", StringComparison.Ordinal)
            )
            {
                codes.Add(code);
            }

            open = text.IndexOf('{', open + 1, StringComparison.Ordinal);
        }
    }
}
