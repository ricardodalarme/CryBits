namespace CryBits.Client.Events;

/// <summary>
/// The audience a chat message is addressed to, as the user interface sees it.
/// </summary>
/// <remarks>
/// <para>
/// This is a deliberate mirror of the simulation contract enum, owned by the event contract so a UI or
/// audio project can consume <see cref="ClientEvent"/> without referencing
/// <c>CryBits.Contracts</c>. The runtime maps the contract value when it publishes the fact;
/// the numeric values are wire-adjacent and are pinned by a parity test.
/// </para>
/// <para>
/// The zero value is <see cref="Local"/> so a default value describes the smallest, most local
/// audience instead of an invalid channel. New members are appended, never inserted.
/// </para>
/// </remarks>
public enum ChatChannel : byte
{
    /// <summary>Players near the sender in the same zone.</summary>
    Local = 0,

    /// <summary>Every player connected to the server, in every zone.</summary>
    Global = 1,

    /// <summary>The sender's party.</summary>
    Party = 2,

    /// <summary>The participants of the sender's open trade session.</summary>
    Trade = 3,

    /// <summary>A single player.</summary>
    Private = 4,

    /// <summary>A server-authored notice.</summary>
    System = 5,
}

/// <summary>
/// The membership change described by a party event, as the user interface sees it.
/// </summary>
/// <remarks>
/// This mirrors the simulation contract enum so <see cref="ClientEvent"/> stays usable without the
/// simulation contracts. Values are wire data: never renumber an existing member, only append. The
/// numeric values are pinned by a parity test.
/// </remarks>
public enum PartyChangeKind : byte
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

/// <summary>
/// The stable reason a command was rejected, as the user interface sees it.
/// </summary>
/// <remarks>
/// This mirrors the simulation contract enum so the rejection can be explained without referencing
/// <c>CryBits.Contracts</c>. Values are wire data: never renumber an existing member, only
/// append. The numeric values are pinned by a parity test.
/// </remarks>
public enum CommandRejectionReason : byte
{
    /// <summary>The acting entity is not in a state that permits the command.</summary>
    InvalidState = 0,

    /// <summary>A coordinate, slot, or other value is outside the permitted range.</summary>
    OutOfRange = 1,

    /// <summary>The target is not visible to the acting entity.</summary>
    NotVisible = 2,

    /// <summary>The target is visible but beyond the range of the action.</summary>
    OutOfRangeTarget = 3,

    /// <summary>The action is still on cooldown.</summary>
    OnCooldown = 4,

    /// <summary>The acting entity does not have enough currency.</summary>
    NotEnoughCurrency = 5,

    /// <summary>The inventory has no room for the result.</summary>
    InventoryFull = 6,

    /// <summary>A reserved inventory slot or trade offer conflicts with the command.</summary>
    ReservationConflict = 7,

    /// <summary>The command arrived faster than the session's rate limit allows.</summary>
    RateLimited = 8,

    /// <summary>The session does not own the acting entity or may not use the action.</summary>
    Unauthorized = 9,

    /// <summary>The target identity does not resolve to a live entity.</summary>
    UnknownTarget = 10,

    /// <summary>The client sequence is zero or not monotonic.</summary>
    InvalidSequence = 11,

    /// <summary>The message body is unusable: empty, whitespace, or otherwise unfilterable text.</summary>
    InvalidMessage = 12,
}
