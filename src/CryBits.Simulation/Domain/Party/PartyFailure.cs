namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// The structured reason a party mutation was rejected.
/// </summary>
/// <remarks>
/// The value is internal scheduling data, not wire data. The hosting system maps it to a stable
/// <see cref="CryBits.Simulation.Contracts.Commands.CommandRejectionReason"/> before emitting a rejection,
/// so a client never depends on this numbering.
/// </remarks>
public enum PartyFailure
{
    /// <summary>The mutation succeeded.</summary>
    None = 0,

    /// <summary>The acting member does not belong to a party.</summary>
    NotInParty,

    /// <summary>The acting member does not lead the party.</summary>
    NotLeader,

    /// <summary>The target already belongs to a party.</summary>
    TargetInParty,

    /// <summary>The party already holds the maximum number of members.</summary>
    PartyFull,

    /// <summary>The target already has an outstanding invite.</summary>
    InvitePending,

    /// <summary>The invite expired before it was accepted.</summary>
    InviteExpired,

    /// <summary>No invite matches the leader and target pair.</summary>
    NoInvite,

    /// <summary>The target is the acting member, empty, or not eligible.</summary>
    InvalidTarget,

    /// <summary>The target is not a member of the party the actor leads.</summary>
    UnknownMember,

    /// <summary>The registry holds no free party slot; the coordinator capacity is exhausted.</summary>
    RegistryFull,
}
