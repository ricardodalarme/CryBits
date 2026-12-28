using System.Diagnostics;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Variables;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// The events waiting to run for a player because of something that happened to them rather than a place
/// they stand on.
/// </summary>
/// <remarks>
/// The list is kept in the character's variables, so it is saved in the same snapshot as what caused it and
/// as what the event gives: a lost connection or a restart neither repeats nor forgets an occurrence.
/// </remarks>
public static class EventTriggers
{
    // Text variables are short, so each waiting event has its own. Past this many, new ones are dropped.
    private const int Capacity = 32;
    private const int HeldCapacity = 8;

    private const string Head = "rpg.q.head";
    private const string Count = "rpg.q.count";
    private const string HeldCount = "rpg.q.held";
    private const string Seen = "rpg.t.seen";

    // Set when a player joins, until the event system has noted it.
    internal const string Fresh = "rpg.q.fresh";

    private static readonly string[] Slots = Names("rpg.q.", Capacity);
    private static readonly string[] Held = Names("rpg.q.held.", HeldCapacity);

    /// <summary>Records that a player joined the game, and the first time they ever did.</summary>
    /// <param name="variables">Where the character's variables are.</param>
    /// <param name="content">The loaded content.</param>
    /// <param name="character">The character.</param>
    /// <param name="isNew">Whether the character has never played.</param>
    public static void LoggedIn(VariableStore variables, ContentSnapshot content, EntityKey character, bool isNew)
    {
        ArgumentNullException.ThrowIfNull(variables);
        ArgumentNullException.ThrowIfNull(content);

        variables.SetSwitch(VariableScope.Character, character.Value, Fresh, true);
        if (!variables.GetSwitch(VariableScope.Character, character.Value, Seen))
        {
            variables.SetSwitch(VariableScope.Character, character.Value, Seen, true);
            if (isNew)
            {
                Happened(variables, content, character, EventTrigger.FirstLogin, string.Empty);
            }
        }

        Happened(variables, content, character, EventTrigger.Login, string.Empty);
    }

    /// <summary>Whether a page waits for something that happens to a player rather than for a place.</summary>
    internal static bool IsPlaceless(this EventTrigger trigger) => trigger >= EventTrigger.FirstLogin;

    /// <summary>Whether a page is about what happened.</summary>
    internal static bool Matches(this EventPage page, EventTrigger trigger, string about) =>
        page.Trigger == trigger
        && (page.About.Length == 0 || string.Equals(page.About, about, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts every event that waits for this on the player's list.</summary>
    internal static void Happened(
        VariableStore variables,
        ContentSnapshot content,
        EntityKey character,
        EventTrigger trigger,
        string about
    )
    {
        foreach (var definition in content.Definitions.Events.All)
        {
            foreach (var page in definition.Pages)
            {
                if (page.Matches(trigger, about))
                {
                    Add(
                        variables,
                        character,
                        string.Create(CultureInfo.InvariantCulture, $"t:{definition.Id.Value:N}:{(int)trigger}:{about}")
                    );
                    break;
                }
            }
        }
    }

    internal static bool TryReadOccurrence(string text, out Guid definition, out EventTrigger trigger, out string about)
    {
        definition = default;
        trigger = default;
        about = string.Empty;
        var parts = text.Split(':', 4);
        if (
            parts.Length != 4
            || parts[0] != "t"
            || !Guid.TryParse(parts[1], out definition)
            || !byte.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var kind)
        )
        {
            return false;
        }

        trigger = (EventTrigger)kind;
        about = parts[3];
        return true;
    }

    /// <summary>The oldest waiting entry, without taking it.</summary>
    internal static bool TryPeek(VariableStore variables, EntityKey character, out string entry)
    {
        entry = string.Empty;
        if (variables.GetCharacterNumber(character, Count) <= 0)
        {
            return false;
        }

        entry = variables.GetText(VariableScope.Character, character.Value, Slots[HeadSlot(variables, character)]);
        return true;
    }

    /// <summary>Takes the oldest waiting entry off the list.</summary>
    internal static void Pop(VariableStore variables, EntityKey character)
    {
        var count = variables.GetCharacterNumber(character, Count);
        if (count <= 0)
        {
            return;
        }

        var head = HeadSlot(variables, character);
        variables.SetText(VariableScope.Character, character.Value, Slots[head], string.Empty);
        variables.SetNumber(VariableScope.Character, character.Value, Head, (head + 1) % Capacity);
        variables.SetNumber(VariableScope.Character, character.Value, Count, count - 1);
    }

    /// <summary>Keeps a run that was refused, to try it again when the player's bag changes.</summary>
    internal static void Hold(VariableStore variables, EntityKey character, string run)
    {
        var held = variables.GetCharacterNumber(character, HeldCount);
        if (held is >= 0 and < HeldCapacity)
        {
            variables.SetText(VariableScope.Character, character.Value, Held[held], run);
            variables.SetNumber(VariableScope.Character, character.Value, HeldCount, held + 1);
        }
        else
        {
            Dropped(character, run, "too many are waiting for room");
        }
    }

    /// <summary>Puts what was held back on the list, as far as the list has room.</summary>
    internal static void Retry(VariableStore variables, EntityKey character)
    {
        var held = Math.Min(variables.GetCharacterNumber(character, HeldCount), HeldCapacity);
        if (held <= 0)
        {
            return;
        }

        var moved = 0;
        while (moved < held && variables.GetCharacterNumber(character, Count) < Capacity)
        {
            Add(variables, character, variables.GetText(VariableScope.Character, character.Value, Held[moved++]));
        }

        for (var index = 0; index < held; index++)
        {
            var rest =
                index + moved < held
                    ? variables.GetText(VariableScope.Character, character.Value, Held[index + moved])
                    : string.Empty;
            variables.SetText(VariableScope.Character, character.Value, Held[index], rest);
        }

        variables.SetNumber(VariableScope.Character, character.Value, HeldCount, held - moved);
    }

    /// <summary>Tells whoever watches the server that something a player was due will not happen.</summary>
    internal static void Dropped(EntityKey character, string entry, string reason) =>
        Trace.TraceWarning(
            FormattableString.Invariant($"The event '{entry}' of character {character.Value} was dropped: {reason}.")
        );

    private static void Add(VariableStore variables, EntityKey character, string entry)
    {
        var count = variables.GetCharacterNumber(character, Count);
        if (count is < 0 or >= Capacity)
        {
            Dropped(character, entry, "too many are waiting");
            return;
        }

        var slot = (HeadSlot(variables, character) + count) % Capacity;
        variables.SetText(VariableScope.Character, character.Value, Slots[slot], entry);
        variables.SetNumber(VariableScope.Character, character.Value, Count, count + 1);
    }

    private static int HeadSlot(VariableStore variables, EntityKey character) =>
        (int)((ulong)variables.GetCharacterNumber(character, Head) % Capacity);

    private static string[] Names(string prefix, int count) =>
        [.. Enumerable.Range(0, count).Select(index => prefix + index.ToString(CultureInfo.InvariantCulture))];
}
