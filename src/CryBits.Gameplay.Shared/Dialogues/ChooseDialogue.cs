using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Dialogues;

/// <summary>Answer the open conversation node, or leave it with choice -1.</summary>
/// <param name="Node">The node.</param>
/// <param name="Choice">The choice.</param>
[Command("rpg.dialogue_choose")]
public readonly partial record struct ChooseDialogue(int Node, int Choice)
{
    /// <summary>The choice that ends the conversation.</summary>
    public const int Leave = -1;
}
