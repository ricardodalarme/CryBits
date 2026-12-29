using CryBits.Content.Definitions.Dialogues;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Dialogues;

/// <summary>The conversation an entity is in. Server only, and never saved.</summary>
/// <param name="Speaker">The NPC that talks.</param>
/// <param name="Dialogue">The conversation, or empty when there is none.</param>
/// <param name="Node">The index of the node being said.</param>
/// <param name="Roll">
/// Seeds the chance conditions of the choices, so a choice that was offered is still allowed when answered.
/// </param>
[Component("rpg.dialogue_session")]
public readonly record struct DialogueSession(
    EntityHandle Speaker,
    ContentId<DialogueDefinition> Dialogue,
    int Node,
    uint Roll = 0
) : IPlaceBound<DialogueSession>
{
    /// <inheritdoc />
    public static DialogueSession AtNewPlace(DialogueSession value) => value with { Speaker = EntityHandle.None };

    /// <summary>Gets a value indicating whether a conversation is open.</summary>
    public bool IsOpen => !Dialogue.IsEmpty;
}
