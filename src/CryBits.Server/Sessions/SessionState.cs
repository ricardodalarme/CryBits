namespace CryBits.Server.Sessions;

/// <summary>
/// The lifecycle of one server session.
/// </summary>
/// <remarks>
/// A session advances through one linear path and leaves it only through <see cref="Draining"/> or
/// <see cref="Closed"/>. The state belongs to the session actor alone; no transport callback mutates it.
/// </remarks>
public enum SessionState
{
    /// <summary>The transport is accepted and the opening handshake has not started.</summary>
    Connecting = 0,

    /// <summary>Credentials are being verified off-tick.</summary>
    Authenticating = 1,

    /// <summary>The account is authenticated and the character list may be shown.</summary>
    Authenticated = 2,

    /// <summary>The client is choosing a character.</summary>
    SelectingCharacter = 3,

    /// <summary>The character and its content are loading.</summary>
    LoadingContent = 4,

    /// <summary>The character is ready to enter its zone.</summary>
    EnteringZone = 5,

    /// <summary>The session observes and commands a zone.</summary>
    Active = 6,

    /// <summary>The session is flushing state and releasing world reservations.</summary>
    Draining = 7,

    /// <summary>The session is terminal and its resources are released.</summary>
    Closed = 8,
}
