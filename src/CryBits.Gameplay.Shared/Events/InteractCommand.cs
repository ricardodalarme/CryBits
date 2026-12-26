using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>A request to talk to or use another entity, such as a shop keeper.</summary>
public readonly record struct InteractCommand
{
    /// <summary>Creates an interaction request.</summary>
    /// <param name="actor">The entity that interacts.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The entity to interact with; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public InteractCommand(EntityHandle actor, uint sequence, EntityHandle target)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));

        Actor = actor;
        Sequence = sequence;
        Target = target;
    }

    /// <summary>Gets the entity that interacts.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the entity to interact with.</summary>
    public EntityHandle Target { get; }
}
