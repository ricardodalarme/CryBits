using CryBits.Contracts.Common;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// A request to invite another player into the actor's party.
/// </summary>
/// <remarks>
/// The party system checks that neither player is already in a party, that no invite is outstanding,
/// and that the target is eligible.
/// </remarks>
public readonly record struct PartyInviteCommand
{
    /// <summary>Creates a party invite request.</summary>
    /// <param name="actor">The player that sends the invite.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="target">The player to invite; must be a concrete handle.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, or <paramref name="actor"/> or <paramref name="target"/> is
    /// <see cref="EntityHandle.None"/>.
    /// </exception>
    public PartyInviteCommand(EntityHandle actor, uint sequence, EntityHandle target)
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

    /// <summary>Gets the player to invite.</summary>
    public EntityHandle Target { get; }
}
