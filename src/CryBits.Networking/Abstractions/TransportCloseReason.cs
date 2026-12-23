namespace CryBits.Networking.Abstractions;

/// <summary>
/// Why a session or listener stopped accepting work.
/// </summary>
public enum TransportCloseReason
{
    /// <summary>The owner closed the session in an orderly way.</summary>
    Normal = 0,

    /// <summary>The peer stopped answering within the transport's deadline.</summary>
    Timeout = 1,

    /// <summary>The peer violated the protocol.</summary>
    ProtocolError = 2,

    /// <summary>The server is shutting down and is draining its sessions.</summary>
    ServerShutdown = 3,

    /// <summary>The underlying network failed.</summary>
    NetworkError = 4,

    /// <summary>A connect token was missing, expired, reused or bound to another address.</summary>
    TokenRejected = 5,

    /// <summary>A per-direction key reached its frame, byte or age limit.</summary>
    KeyLimit = 6,

    /// <summary>The account's credentials or existence changed; the session ends.</summary>
    AccountSecurityChanged = 7,

    /// <summary>An envelope or handshake record failed authentication or replay checks.</summary>
    SecurityViolation = 8,
}
