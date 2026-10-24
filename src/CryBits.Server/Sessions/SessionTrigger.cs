namespace CryBits.Server.Sessions;

/// <summary>
/// A lifecycle event offered to <see cref="SessionStateMachine"/>.
/// </summary>
/// <remarks>
/// Triggers describe facts about the session, not transport payloads. A message that does not change
/// state (for example a command while <see cref="SessionState.Active"/>) is handled by the actor and
/// never reaches the transition table.
/// </remarks>
public enum SessionTrigger
{
    /// <summary>The transport accepted a connection.</summary>
    TransportAccepted = 0,

    /// <summary>An authentication attempt was accepted for off-tick processing.</summary>
    AuthenticationStarted = 1,

    /// <summary>The credentials were accepted.</summary>
    AuthenticationSucceeded = 2,

    /// <summary>The credentials were refused.</summary>
    AuthenticationFailed = 3,

    /// <summary>The client began choosing a character.</summary>
    CharacterSelectionStarted = 4,

    /// <summary>The client chose a character that belongs to its account.</summary>
    CharacterSelected = 5,

    /// <summary>The character and content finished loading.</summary>
    ContentLoadCompleted = 6,

    /// <summary>The character entered its zone with a content baseline.</summary>
    ZoneEntered = 7,

    /// <summary>A graceful drain started.</summary>
    BeginDrain = 8,

    /// <summary>The drain steps completed.</summary>
    DrainCompleted = 9,

    /// <summary>The session is closed for a local reason.</summary>
    Close = 10,

    /// <summary>A local deadline expired.</summary>
    Timeout = 11,

    /// <summary>The peer violated the protocol.</summary>
    ProtocolViolation = 12,

    /// <summary>The peer reported a terminal protocol error.</summary>
    PeerProtocolError = 13,
}
