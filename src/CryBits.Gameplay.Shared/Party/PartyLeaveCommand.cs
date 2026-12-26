using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// A request to leave the actor's current party.
/// </summary>
/// <remarks>
/// The party system removes the member, transfers leadership when the leader leaves, and disbands a
/// party that would be left with fewer than two members.
/// </remarks>
public readonly record struct PartyLeaveCommand
{
    /// <summary>Creates a party leave request.</summary>
    /// <param name="actor">The player that leaves the party.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero or <paramref name="actor"/> is <see cref="EntityHandle.None"/>.
    /// </exception>
    public PartyLeaveCommand(EntityHandle actor, uint sequence)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));

        Actor = actor;
        Sequence = sequence;
    }

    /// <summary>Gets the player that leaves the party.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }
}
