namespace CryBits.Gameplay.Shared.Trade;

/// <summary>
/// The kind of change described by a <see cref="TradeUpdatedEvent"/>.
/// </summary>
/// <remarks>
/// Values are wire data: never renumber an existing member, only append.
/// </remarks>
public enum TradeChangeKind : byte
{
    /// <summary>A session was opened and the other player was invited.</summary>
    Invited = 0,

    /// <summary>A participant changed the offer set.</summary>
    OfferChanged = 1,

    /// <summary>A participant confirmed the current offer version.</summary>
    Confirmed = 2,

    /// <summary>A participant cancelled the session.</summary>
    Cancelled = 3,

    /// <summary>The invite or the open offer set expired.</summary>
    Expired = 4,

    /// <summary>A death, a disconnect, a zone change or a restart closed the session.</summary>
    Closed = 5,

    /// <summary>The invited player accepted, so both sides can offer.</summary>
    Accepted = 6,
}
