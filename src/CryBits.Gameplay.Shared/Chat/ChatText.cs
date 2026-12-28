using System.Globalization;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>What a chat line holds beside plain words: links to items and notices in the reader's language.</summary>
public static class ChatText
{
    /// <summary>What a player types to link what lies in a bag slot: <c>{bag:3}</c>.</summary>
    public const string BagPrefix = "{bag:";

    /// <summary>What an accepted link to an item starts with: <c>{item:id}</c>.</summary>
    public const string ItemPrefix = "{item:";

    /// <summary>What a server notice starts with when it names a text of the game, then <c>|</c> and a value.</summary>
    public const char NoticeMark = '@';

    /// <summary>The token of a link to a bag slot.</summary>
    /// <param name="slot">The slot.</param>
    public static string BagLink(int slot) => string.Create(CultureInfo.InvariantCulture, $"{BagPrefix}{slot}}}");

    /// <summary>The token of an accepted link to an item.</summary>
    /// <param name="item">The item definition.</param>
    public static string ItemLink(Guid item) => string.Create(CultureInfo.InvariantCulture, $"{ItemPrefix}{item:N}}}");

    /// <summary>Splits a line into its words and its item links.</summary>
    /// <param name="message">The accepted text.</param>
    public static IEnumerable<(string Text, Guid Item)> Parts(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var from = 0;
        for (
            var at = message.IndexOf(ItemPrefix, StringComparison.Ordinal);
            at >= 0;
            at = message.IndexOf(ItemPrefix, at + 1, StringComparison.Ordinal)
        )
        {
            var start = at + ItemPrefix.Length;
            var end = start + 32;
            if (
                end >= message.Length
                || message[end] != '}'
                || !Guid.TryParseExact(message.AsSpan(start, 32), "N", out var item)
            )
            {
                continue;
            }

            if (at > from)
            {
                yield return (message[from..at], Guid.Empty);
            }

            from = end + 1;
            yield return (string.Empty, item);
        }

        if (from < message.Length)
        {
            yield return (message[from..], Guid.Empty);
        }
    }
}
