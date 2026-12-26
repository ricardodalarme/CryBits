using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Dialogues;

/// <summary>A fact for one player: their conversation ended.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Tick">The tick at which it ended.</param>
[Event("rpg.dialogue_stopped")]
public readonly partial record struct DialogueClosedEvent(EntityHandle Entity, Tick Tick);
