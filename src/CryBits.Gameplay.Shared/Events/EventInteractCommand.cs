using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>A request to use the event the actor stands by.</summary>
public readonly record struct EventInteractCommand
{
    /// <summary>Creates a request.</summary>
    /// <param name="actor">The entity that uses it.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="placement">The index of the event in the actor's map.</param>
    public EventInteractCommand(EntityHandle actor, uint sequence, int placement)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));

        Actor = actor;
        Sequence = sequence;
        Placement = placement;
    }

    /// <summary>Gets the entity that uses it.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the index of the event in the actor's map.</summary>
    public int Placement { get; }
}
