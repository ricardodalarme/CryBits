namespace CryBits.Networking.Abstractions;

/// <summary>
/// A transport failure that a caller is expected to handle.
/// </summary>
/// <param name="Code">The failure class.</param>
/// <param name="Message">A human-readable description for diagnostics.</param>
public readonly record struct TransportError(TransportErrorCode Code, string Message);

/// <summary>
/// The failure classes a transport reports.
/// </summary>
public enum TransportErrorCode
{
    /// <summary>No failure.</summary>
    None = 0,

    /// <summary>The session or listener is closed and no longer accepts work.</summary>
    Closed = 1,

    /// <summary>The operation did not complete within its deadline.</summary>
    Timeout = 2,

    /// <summary>The bounded queue is full and the channel policy rejects the payload.</summary>
    Backpressure = 3,

    /// <summary>The bytes could not be framed or addressed as sent.</summary>
    Malformed = 4,

    /// <summary>The transport does not support the request.</summary>
    Unsupported = 5,

    /// <summary>An unexpected transport fault occurred.</summary>
    Internal = 6,

    /// <summary>A connect token, handshake record or encrypted envelope was refused.</summary>
    Security = 7,
}
