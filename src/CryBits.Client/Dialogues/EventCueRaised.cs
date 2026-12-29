using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;

namespace CryBits.Client.Dialogues;

/// <summary>A map event showed or played something.</summary>
public sealed record EventCueRaised : ClientEvent
{
    /// <summary>Creates an event cue. <c>Message</c> is the event, <c>Amount</c> the page and <c>Detail</c> the step.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="player">The player it is for.</param>
    /// <param name="eventId">The event identity.</param>
    /// <param name="page">The page that runs.</param>
    /// <param name="step">The step of the compiled page.</param>
    /// <param name="values">The values of the text codes in the words of the command.</param>
    /// <returns>The event.</returns>
    public static EventCueRaised Create(
        ulong serverTick,
        EntityKey player,
        Guid eventId,
        int page,
        int step,
        ImmutableArray<string> values
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = player,
            EventId = eventId,
            Page = page,
            Step = step,
            TextValues = values,
        };

    /// <summary>The event identity.</summary>
    public Guid EventId { get; init; }

    /// <summary>The page that runs.</summary>
    public int Page { get; init; }

    /// <summary>The step of the compiled page.</summary>
    public int Step { get; init; }

    /// <summary>The values of the text codes in the words of the command.</summary>
    public ImmutableArray<string> TextValues { get; init; }

    /// <summary>The command a cue names, or <see langword="null"/> when the content does not have it.</summary>
    /// <param name="content">The loaded content.</param>
    /// <returns>The command.</returns>
    public EventCommand? CueCommand(ContentSnapshot content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (
            !content.Definitions.Events.TryGet(new ContentId<EventDefinition>(EventId), out var definition)
            || (uint)Page >= (uint)definition.Pages.Length
        )
        {
            return null;
        }

        var program = EventProgram.Compile(definition.Pages[Page].Commands, content.Definitions.Events);
        return (uint)Step < (uint)program.Length ? program[Step].Command : null;
    }
}
