using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Contracts.Dialogues;

/// <summary>A fact for one player: their conversation ended.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Tick">The tick at which it ended.</param>
public readonly record struct DialogueClosedEvent(EntityHandle Entity, Tick Tick);
