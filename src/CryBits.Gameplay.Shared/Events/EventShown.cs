using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>An <see cref="EventCueEvent"/> as its player receives it.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Event">The map event.</param>
/// <param name="Page">The page that runs.</param>
/// <param name="Step">The step of the compiled page.</param>
/// <param name="Tick">When.</param>
/// <param name="Values">The values of the text codes.</param>
[Event("rpg.event_cue")]
public readonly partial record struct EventShown(
    EntityHandle Entity,
    ContentId<EventDefinition> Event,
    int Page,
    int Step,
    Tick Tick,
    ImmutableArray<string> Values
);
