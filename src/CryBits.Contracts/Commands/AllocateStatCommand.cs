using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to spend one unspent stat point on one primary attribute.
/// </summary>
/// <remarks>Whether the entity is a living player with a point to spend is decided by the leveling system.</remarks>
public readonly record struct AllocateStatCommand
{
    /// <summary>Creates a stat allocation request.</summary>
    /// <param name="actor">The entity that spends the point.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="attribute">The attribute that receives the point.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is <see cref="EntityHandle.None"/>, or
    /// <paramref name="attribute"/> is not a declared attribute.
    /// </exception>
    public AllocateStatCommand(EntityHandle actor, uint sequence, AttributeKind attribute)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Defined(attribute, nameof(attribute));

        Actor = actor;
        Sequence = sequence;
        Attribute = attribute;
    }

    /// <summary>Gets the entity that spends the point.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the attribute that receives the point.</summary>
    public AttributeKind Attribute { get; }
}
