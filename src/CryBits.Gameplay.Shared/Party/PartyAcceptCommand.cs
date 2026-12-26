using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// A request to accept a party invite from a leader.
/// </summary>
/// <remarks>
/// The party system checks that the invite is still outstanding and that the accepting player is not
/// already in a party.
/// </remarks>
public readonly record struct PartyAcceptCommand
{
    /// <summary>Creates a party accept request.</summary>
    /// <param name="actor">The player that accepts the invite.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="leader">The player that sent the invite; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="leader"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public PartyAcceptCommand(EntityHandle actor, uint sequence, EntityHandle leader)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Required(leader, nameof(leader));

        Actor = actor;
        Sequence = sequence;
        Leader = leader;
    }

    /// <summary>Gets the player that accepts the invite.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the player that sent the invite.</summary>
    public EntityHandle Leader { get; }
}
