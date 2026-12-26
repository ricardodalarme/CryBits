using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// A request to open a trade session with another player.
/// </summary>
/// <remarks>
/// The trade system checks that neither player is already trading and that the target is eligible. The
/// session is ephemeral and is cancelled on disconnect or zone transfer.
/// </remarks>
public readonly record struct TradeInviteCommand
{
    /// <summary>Creates a trade invite request.</summary>
    /// <param name="actor">The player that sends the invite.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The player to trade with; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public TradeInviteCommand(EntityHandle actor, uint sequence, EntityHandle target)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(target, nameof(target));

        Actor = actor;
        Sequence = sequence;
        Target = target;
    }

    /// <summary>Gets the player that sends the invite.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the player to trade with.</summary>
    public EntityHandle Target { get; }
}
