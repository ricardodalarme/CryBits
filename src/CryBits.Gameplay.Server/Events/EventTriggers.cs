using System.Diagnostics;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// The events waiting to run for a player because of something that happened to them rather than a place
/// they stand on.
/// </summary>
/// <remarks>
/// The list is kept in <see cref="EventStateStore"/>, so a lost connection or a restart neither repeats nor
/// forgets an occurrence.
/// </remarks>
public static class EventTriggers
{
    // Text entries are short, so each waiting event has its own. Past this many, new ones are dropped.
    private const int Capacity = 32;
    private const int HeldCapacity = 8;

    private const string Head = "q.head";
    private const string Count = "q.count";
    private const string HeldCount = "q.held";
    private const string Seen = "t.seen";

    // Set when a player joins, until the event system has noted it.
    internal const string Fresh = "q.fresh";

    private static readonly string[] Slots = Names("q.", Capacity);
    private static readonly string[] Held = Names("q.held.", HeldCapacity);

    /// <summary>Records that a player joined the game, and the first time they ever did.</summary>
    /// <param name="state">Where the character's event state is kept.</param>
    /// <param name="content">The loaded content.</param>
    /// <param name="character">The character.</param>
    /// <param name="isNew">Whether the character has never played.</param>
    public static void LoggedIn(EventStateStore state, ContentSnapshot content, EntityKey character, bool isNew)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(content);

        state.SetSwitch(character.Value, Fresh, true);
        if (!state.GetSwitch(character.Value, Seen))
        {
            state.SetSwitch(character.Value, Seen, true);
            if (isNew)
            {
                Happened(state, content, character, EventTrigger.FirstLogin, string.Empty);
            }
        }

        Happened(state, content, character, EventTrigger.Login, string.Empty);
    }

    /// <summary>Whether a page waits for something that happens to a player rather than for a place.</summary>
    internal static bool IsPlaceless(this EventTrigger trigger) => trigger >= EventTrigger.FirstLogin;

    /// <summary>Whether a page is about what happened.</summary>
    internal static bool Matches(this EventPage page, EventTrigger trigger, string about) =>
        page.Trigger == trigger
        && (page.About.Length == 0 || string.Equals(page.About, about, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts every event that waits for this on the player's list.</summary>
    internal static void Happened(
        EventStateStore state,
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
                        state,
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
    internal static bool TryPeek(EventStateStore state, EntityKey character, out string entry)
    {
        entry = string.Empty;
        if (state.GetNumber(character.Value, Count) <= 0)
        {
            return false;
        }

        entry = state.GetText(character.Value, Slots[HeadSlot(state, character)]);
        return true;
    }

    /// <summary>Takes the oldest waiting entry off the list.</summary>
    internal static void Pop(EventStateStore state, EntityKey character)
    {
        var count = state.GetNumber(character.Value, Count);
        if (count <= 0)
        {
            return;
        }

        var head = HeadSlot(state, character);
        state.Remove(character.Value, Slots[head]);
        state.SetNumber(character.Value, Head, (head + 1) % Capacity);
        state.SetNumber(character.Value, Count, count - 1);
    }

    /// <summary>Keeps a run that was refused, to try it again when the player's bag changes.</summary>
    internal static void Hold(EventStateStore state, EntityKey character, string run)
    {
        var held = state.GetNumber(character.Value, HeldCount);
        if (held is >= 0 and < HeldCapacity)
        {
            state.SetText(character.Value, Held[held], run);
            state.SetNumber(character.Value, HeldCount, held + 1);
        }
        else
        {
            Dropped(character, run, "too many are waiting for room");
        }
    }

    /// <summary>Puts what was held back on the list, as far as the list has room.</summary>
    internal static void Retry(EventStateStore state, EntityKey character)
    {
        var held = Math.Min(state.GetNumber(character.Value, HeldCount), HeldCapacity);
        if (held <= 0)
        {
            return;
        }

        var moved = 0;
        while (moved < held && state.GetNumber(character.Value, Count) < Capacity)
        {
            Add(state, character, state.GetText(character.Value, Held[moved++]));
        }

        for (var index = 0; index < held; index++)
        {
            var rest = index + moved < held ? state.GetText(character.Value, Held[index + moved]) : string.Empty;
            if (rest.Length == 0)
            {
                state.Remove(character.Value, Held[index]);
            }
            else
            {
                state.SetText(character.Value, Held[index], rest);
            }
        }

        state.SetNumber(character.Value, HeldCount, held - moved);
    }

    /// <summary>Tells whoever watches the server that something a player was due will not happen.</summary>
    internal static void Dropped(EntityKey character, string entry, string reason) =>
        Trace.TraceWarning(
            FormattableString.Invariant($"The event '{entry}' of character {character.Value} was dropped: {reason}.")
        );

    private static void Add(EventStateStore state, EntityKey character, string entry)
    {
        var count = state.GetNumber(character.Value, Count);
        if (count is < 0 or >= Capacity)
        {
            Dropped(character, entry, "too many are waiting");
            return;
        }

        var slot = (HeadSlot(state, character) + count) % Capacity;
        state.SetText(character.Value, Slots[slot], entry);
        state.SetNumber(character.Value, Count, count + 1);
    }

    private static int HeadSlot(EventStateStore state, EntityKey character) =>
        (int)((ulong)state.GetNumber(character.Value, Head) % Capacity);

    private static string[] Names(string prefix, int count) =>
        [.. Enumerable.Range(0, count).Select(index => prefix + index.ToString(CultureInfo.InvariantCulture))];
}
