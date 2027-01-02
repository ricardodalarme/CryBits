namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The lifecycle state of one trade session.
/// </summary>
/// <remarks>
/// <para>
/// The legal transitions are:
/// </para>
/// <code>
/// Inviting --accept--> Offering --both confirm--> Confirmed --commit--> Committing --> Committed
///    |                    |                          |                        |
///    +--------------------+--------------------------+------------------------+--> Cancelled
/// </code>
/// <para>
/// <see cref="Committing"/> is observable only inside one commit attempt: the registry moves through it
/// while it journals the transfer, and leaves it for <see cref="Committed"/> or <see cref="Cancelled"/>
/// before the tick returns. It exists so the state machine names the durability gate instead of hiding it.
/// </para>
/// <para>
/// A slot is reserved while a session is <see cref="Offering"/>, <see cref="Confirmed"/>, or
/// <see cref="Committing"/>. <see cref="Committed"/> and <see cref="Cancelled"/> release every reservation.
/// </para>
/// </remarks>
public enum TradeState
{
    /// <summary>The invited player has not accepted yet; nothing can be offered or confirmed.</summary>
    Inviting = 0,

    /// <summary>The invite was accepted; offers reserve their slots.</summary>
    Offering = 1,

    /// <summary>Both sides confirmed the current offer version.</summary>
    Confirmed = 2,

    /// <summary>The registry is validating, transferring, and journaling the commit.</summary>
    Committing = 3,

    /// <summary>The transfer is journaled and both inventories hold their new stacks.</summary>
    Committed = 4,

    /// <summary>The session was cancelled; every reservation is released and both inventories are unchanged.</summary>
    Cancelled = 5,
}
