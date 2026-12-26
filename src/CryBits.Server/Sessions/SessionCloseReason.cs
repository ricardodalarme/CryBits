namespace CryBits.Server.Sessions;

/// <summary>
/// Why a session stopped.
/// </summary>
/// <remarks>
/// The reason is stable diagnostic data. It never carries peer detail; a peer rejection is summarized
/// by its numeric code and a bounded excerpt in the rejection record.
/// </remarks>
public enum SessionCloseReason
{
    /// <summary>The session has not closed.</summary>
    None = 0,

    /// <summary>The client asked to disconnect.</summary>
    ClientRequest = 1,

    /// <summary>The server is shutting down.</summary>
    ServerShutdown = 2,

    /// <summary>A local deadline expired.</summary>
    Timeout = 3,

    /// <summary>A locally detected protocol violation.</summary>
    ProtocolViolation = 4,

    /// <summary>The peer reported a terminal protocol error.</summary>
    PeerProtocolError = 5,

    /// <summary>The transport closed without a session-level request.</summary>
    TransportClosed = 6,

    /// <summary>The drain steps completed.</summary>
    Drained = 7,

    /// <summary>A local invariant failed.</summary>
    InternalError = 8,

    /// <summary>The credentials were refused.</summary>
    AuthenticationRejected = 9,

    /// <summary>The session is not ready for the requested operation.</summary>
    NotReady = 10,

    /// <summary>The account's credentials or existence changed; every session of the account ends.</summary>
    AccountSecurityChanged = 11,

    /// <summary>An administrator kicked the session.</summary>
    Kicked = 12,

    /// <summary>The account, character or address was banned by an administrator.</summary>
    Banned = 13,

    /// <summary>The server's content changed; the player joins again to get it.</summary>
    ContentChanged = 14,
}
