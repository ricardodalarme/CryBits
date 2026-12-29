using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;

namespace CryBits.Client.Chat;

/// <summary>How a chat line reads.</summary>
internal static class ChatFormat
{
    public static readonly LookTint PrivateColor = new(230, 140, 230, 255);

    /// <summary>The words of a line: item links become names, and what a player typed cannot colour them.</summary>
    public static string Words(ScreenContext context, string message, bool filtered = false)
    {
        var words = new StringBuilder();
        foreach (var (text, item) in ChatText.Parts(message))
        {
            if (item == Guid.Empty)
            {
                // Angle brackets are what a link looks like, so typed ones are not kept.
                var plain = TypedLink.Replace(text.Replace('[', '(').Replace(']', ')'), "($1)");
                words.Append(
                    filtered && !context.Options.Current.UnfilteredChat
                        ? Masked(plain, context.Texts.Local("ui.chat.blocked_words", string.Empty))
                        : plain
                );
            }
            else
            {
                words
                    .Append('<')
                    .Append(
                        context.Content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(item), out var found)
                            ? context.Texts.Text(found.Name)
                            : "?"
                    )
                    .Append('>');
            }
        }

        return words.ToString();
    }

    private static readonly Regex TypedLink = new("<([^<>]*)>", RegexOptions.Compiled);

    // Whole words only, however they are capitalised.
    internal static string Masked(string text, string blocked)
    {
        foreach (var word in blocked.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            for (
                var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
                at >= 0;
                at = text.IndexOf(word, at + word.Length, StringComparison.OrdinalIgnoreCase)
            )
            {
                var end = at + word.Length;
                if (
                    (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
                    && (end == text.Length || !char.IsLetterOrDigit(text[end]))
                )
                {
                    text = string.Concat(text.AsSpan(0, at), new string('*', word.Length), text.AsSpan(end));
                }
            }
        }

        return text;
    }

    public static ChatChannelDefinition? Channel(ScreenContext context, in ChatRaised raised)
    {
        var command = raised.Command;
        return command.Length == 0
            ? null
            : ChatChannelDefinition.Of(context.Content).FirstOrDefault(c => c.Command == command);
    }

    public static string Line(
        ScreenContext context,
        in ChatRaised raised,
        ChatChannelDefinition? channel,
        string message,
        bool mine
    )
    {
        var name = raised.FromName.Length > 0 ? raised.FromName : context.Names.Of(raised.Subject);
        string line;
        if (raised.Channel == ChatChannel.Private)
        {
            line = mine
                ? context.Texts.Format("ui.chat.to", "To {0}: {1}", raised.ToName, message)
                : context.Texts.Format("ui.chat.from", "From {0}: {1}", name, message);
        }
        else
        {
            line = mine
                ? context.Texts.Format("ui.chat.you", "You: {0}", message)
                : context.Texts.Format("ui.chat.other", "{0}: {1}", name, message);
            // The nearby channel needs no tag; every other one is named, so colour is not the only sign.
            if (channel is { Range: not ChatRange.Near })
            {
                line = "(" + context.Texts.Text(channel.Name) + ") " + line;
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:HH:mm} {line}");
    }
}
