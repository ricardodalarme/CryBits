using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Dialogues;

/// <summary>A request to answer the conversation the actor is in, or to leave it.</summary>
public readonly record struct DialogueChooseCommand
{
    /// <summary>The choice that ends the conversation.</summary>
    public const int Leave = -1;

    /// <summary>Creates an answer.</summary>
    /// <param name="actor">The entity that answers.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="node">The node being answered, so a late answer is refused.</param>
    /// <param name="choice">The index of the choice in the node, or <see cref="Leave"/>.</param>
    public DialogueChooseCommand(EntityHandle actor, uint sequence, int node, int choice)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));

        Actor = actor;
        Sequence = sequence;
        Node = node;
        Choice = choice;
    }

    /// <summary>Gets the entity that answers.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the node being answered.</summary>
    public int Node { get; }

    /// <summary>Gets the chosen answer.</summary>
    public int Choice { get; }
}
