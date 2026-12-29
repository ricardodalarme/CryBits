using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>
/// An event showed or played something for its player without stopping, or a command is listed for who
/// asked what they may type.
/// </summary>
/// <param name="Entity">The player.</param>
/// <param name="Event">The event.</param>
/// <param name="Page">The page that runs.</param>
/// <param name="Step">The command, as a step of the compiled page.</param>
/// <param name="Tick">When it happened.</param>
/// <param name="Values">
/// The values of the text codes in the words of the command. They travel with the cue, so a later line
/// cannot replace them.
/// </param>
public readonly record struct EventCueEvent(
    EntityHandle Entity,
    ContentId<EventDefinition> Event,
    int Page,
    int Step,
    Tick Tick,
    TextValues Values = default
)
{
    /// <summary>The <see cref="Step"/> of a cue that lists the page's chat command for <c>/help</c>.</summary>
    public const int CommandListed = -1;
}
