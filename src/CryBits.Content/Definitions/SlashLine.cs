using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;

namespace CryBits.Content.Definitions;

/// <summary>
/// What a chat line that starts with <c>/</c> names. A game's own commands come before everything else; what
/// they do not claim is left to the player's animations and then to ordinary chat.
/// </summary>
public static class SlashLine
{
    /// <summary>The command that lists the others.</summary>
    public const string Help = "help";

    /// <summary>Splits a line such as <c>/pay 5 Bruna</c> into its name and what follows.</summary>
    /// <param name="line">The chat line.</param>
    /// <param name="name">The name, in small letters.</param>
    /// <param name="rest">What follows the name.</param>
    public static bool TryRead(string line, out string name, out string rest)
    {
        ArgumentNullException.ThrowIfNull(line);
        var text = line.Trim();
        name = string.Empty;
        rest = string.Empty;
        if (text.Length < 2 || text[0] != '/')
        {
            return false;
        }

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        name = (space < 0 ? text[1..] : text[1..space]).ToLowerInvariant();
        rest = space < 0 ? string.Empty : text[(space + 1)..].Trim();
        return name.Length > 0;
    }

    /// <summary>Whether a line is one of the game's commands, or asks for the list of them.</summary>
    /// <param name="content">The loaded content.</param>
    /// <param name="line">The chat line.</param>
    public static bool IsCommand(ContentSnapshot content, string line)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!TryRead(line, out var name, out _))
        {
            return false;
        }

        foreach (var definition in content.Definitions.Events.All)
        {
            foreach (var page in definition.Pages)
            {
                if (page.Trigger == EventTrigger.ChatCommand && (page.About == name || name == Help))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
