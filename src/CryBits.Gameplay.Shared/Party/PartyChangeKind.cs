namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// The membership change described by a <see cref="PartyChangedEvent"/>.
/// </summary>
/// <remarks>
/// Values are wire data: never renumber an existing member, only append.
/// </remarks>
public enum PartyChangeKind
{
    /// <summary>The entity invited another player.</summary>
    Invited = 0,

    /// <summary>The entity joined a party.</summary>
    Joined = 1,

    /// <summary>The entity left a party on its own.</summary>
    Left = 2,

    /// <summary>The entity was removed from a party.</summary>
    Kicked = 3,

    /// <summary>The party leader changed.</summary>
    LeaderChanged = 4,

    /// <summary>The party was dissolved.</summary>
    Disbanded = 5,

    /// <summary>The invited player declined the invitation.</summary>
    Declined = 6,
}
