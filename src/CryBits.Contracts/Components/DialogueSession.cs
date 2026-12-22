using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Components;

/// <summary>The conversation an entity is in. Server only, and never saved.</summary>
/// <param name="Speaker">The NPC that talks.</param>
/// <param name="Dialogue">The conversation, or empty when there is none.</param>
/// <param name="Node">The index of the node being said.</param>
public readonly record struct DialogueSession(EntityHandle Speaker, ContentId<DialogueDefinition> Dialogue, int Node)
{
    /// <summary>Gets a value indicating whether a conversation is open.</summary>
    public bool IsOpen => !Dialogue.IsEmpty;
}
