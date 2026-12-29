using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Dialogues;

/// <summary>A fact for one player: an NPC says something to them.</summary>
/// <param name="Entity">The player that is talked to.</param>
/// <param name="Speaker">The NPC that talks.</param>
/// <param name="Dialogue">The conversation, or empty for the single line of the NPC.</param>
/// <param name="Node">The index of the node in the conversation.</param>
/// <param name="Choices">One bit for each choice of the node the player is offered.</param>
/// <param name="Tick">The tick at which it was said.</param>
[Event("rpg.dialogue_shown")]
public readonly partial record struct DialogueShownEvent(
    EntityHandle Entity,
    ContentId<NpcDefinition> Speaker,
    ContentId<DialogueDefinition> Dialogue,
    int Node,
    int Choices,
    Tick Tick
);
