using CryBits.Core.Ids;

namespace CryBits.Simulation.Contracts.Commands;

/// <summary>
/// A request to confirm the actor's side of a trade.
/// </summary>
/// <remarks>
/// The trade commits only when both participants have confirmed. Changing an offer after confirming
/// clears both confirmations.
/// </remarks>
public readonly record struct TradeConfirmCommand
{
    /// <summary>Creates a trade confirm request.</summary>
    /// <param name="actor">The player that confirms the trade.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The other participant; must be a concrete handle.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public TradeConfirmCommand(EntityHandle actor, uint sequence, EntityHandle target)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));

        Actor = actor;
        Sequence = sequence;
        Target = target;
    }

    /// <summary>Gets the player that confirms the trade.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the other participant.</summary>
    public EntityHandle Target { get; }
}
