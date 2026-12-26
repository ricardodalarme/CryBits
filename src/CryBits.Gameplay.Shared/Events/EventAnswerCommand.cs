using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>A request to go on from the line or question an event is showing.</summary>
public readonly record struct EventAnswerCommand
{
    /// <summary>The choice that only reads on.</summary>
    public const int Continue = -1;

    /// <summary>Creates an answer.</summary>
    /// <param name="actor">The entity that answers.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="step">The step being answered, so a late answer is refused.</param>
    /// <param name="choice">The index of the choice, or <see cref="Continue"/>.</param>
    public EventAnswerCommand(EntityHandle actor, uint sequence, int step, int choice)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));

        Actor = actor;
        Sequence = sequence;
        Step = step;
        Choice = choice;
    }

    /// <summary>Gets the entity that answers.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the step being answered.</summary>
    public int Step { get; }

    /// <summary>Gets the chosen answer.</summary>
    public int Choice { get; }
}
