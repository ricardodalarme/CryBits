namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The structured reason a trade mutation or commit was rejected.
/// </summary>
/// <remarks>
/// The value is internal scheduling data, not wire data. The hosting system maps it to a stable
/// <see cref="Contracts.Commands.CommandRejectionReason"/> before emitting a rejection.
/// </remarks>
public enum TradeFailure
{
    /// <summary>The mutation succeeded.</summary>
    None = 0,

    /// <summary>None of the two participants has an active session.</summary>
    NoSession,

    /// <summary>One participant already has an active session.</summary>
    AlreadyTrading,

    /// <summary>The target is the actor, empty, or otherwise not a valid trade partner.</summary>
    InvalidTarget,

    /// <summary>The registry holds no free session slot; the coordinator capacity is exhausted.</summary>
    RegistryFull,

    /// <summary>The invite expired before the trade began.</summary>
    InviteExpired,

    /// <summary>The open offer set expired before both sides confirmed it.</summary>
    OfferExpired,

    /// <summary>The session ended and accepts no further offers or confirmations.</summary>
    SessionClosed,

    /// <summary>The inventory slot is outside <see cref="Shared.Inventory.InventoryState.Capacity"/>.</summary>
    SlotOutOfRange,

    /// <summary>The requested amount is zero or negative.</summary>
    InvalidAmount,

    /// <summary>The addressed slot is empty.</summary>
    EmptySlot,

    /// <summary>The addressed slot no longer holds the offered item or enough of it.</summary>
    OfferChanged,

    /// <summary>The slot already has an offer from the same participant.</summary>
    SlotAlreadyOffered,

    /// <summary>Both sides have not confirmed the current offer version.</summary>
    NotConfirmed,

    /// <summary>Both sides confirmed an empty trade; nothing was offered to commit.</summary>
    NoOffers,

    /// <summary>The receiver has no unreserved room for an incoming stack.</summary>
    InventoryFull,

    /// <summary>The durability journal rejected the commit, so nothing moved.</summary>
    JournalRejected,

    /// <summary>The invited player has not accepted yet, or someone else tried to accept.</summary>
    NotAccepted,
}
