using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Contracts.Events;

/// <summary>An event showed or played something for its player without stopping.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Event">The event.</param>
/// <param name="Page">The page that runs.</param>
/// <param name="Step">The command, as a step of the compiled page.</param>
/// <param name="Tick">When it happened.</param>
public readonly record struct EventCueEvent(
    EntityHandle Entity,
    ContentId<EventDefinition> Event,
    int Page,
    int Step,
    Tick Tick);
