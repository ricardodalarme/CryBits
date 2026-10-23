using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request for the acting entity to attack a target.
/// </summary>
/// <remarks>
/// Range, line of sight, cooldown, and the combat state are judged by the combat system, which answers
/// with a <c>DamageDealtEvent</c> or a <c>CommandRejectedEvent</c>.
/// </remarks>
public readonly record struct AttackCommand
{
    /// <summary>Creates an attack request.</summary>
    /// <param name="actor">The attacking entity.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The entity to attack; must be a concrete handle.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public AttackCommand(EntityHandle actor, uint sequence, EntityHandle target)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));

        Actor = actor;
        Sequence = sequence;
        Target = target;
    }

    /// <summary>Gets the attacking entity.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the entity to attack.</summary>
    public EntityHandle Target { get; }
}
