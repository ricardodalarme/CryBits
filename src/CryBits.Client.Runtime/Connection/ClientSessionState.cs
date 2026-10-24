namespace CryBits.Client.Runtime.Connection;

/// <summary>
/// The lifecycle states of a client session.
/// </summary>
/// <remarks>
/// <para>
/// The state machine is transport-free and clock-free. The host drives it with explicit events and a
/// caller-supplied clock value, so a test, a replay, or a headless harness observes exactly the same
/// transitions as the game loop.
/// </para>
/// <para>
/// The sequence is deliberate: content is loaded and verified before the player enters a zone, and a
/// zone is entered before commands may be sent. A session that is <see cref="Active"/> is the only
/// state in which the input pipeline generates commands and the only state that may apply the
/// steady-state snapshot stream.
/// </para>
/// </remarks>
public enum ClientSessionState : byte
{
    /// <summary>No session exists. This is the initial and the terminal state.</summary>
    Disconnected = 0,

    /// <summary>The transport connection is being established.</summary>
    Connecting = 1,

    /// <summary>The protocol handshake is running.</summary>
    Handshaking = 2,

    /// <summary>Credentials are being verified.</summary>
    Authenticating = 3,

    /// <summary>The player is choosing a character.</summary>
    CharacterSelect = 4,

    /// <summary>The content revision is being fetched and verified.</summary>
    LoadingContent = 5,

    /// <summary>The selected character is entering the zone.</summary>
    EnteringZone = 6,

    /// <summary>The session is live: commands flow and snapshots apply.</summary>
    Active = 7,

    /// <summary>The session is flushing its reliable work before closing.</summary>
    Draining = 8,
}

/// <summary>
/// The events a host raises to drive the client session state machine.
/// </summary>
public enum ClientSessionEvent : byte
{
    /// <summary>The player asked to connect.</summary>
    Connect = 0,

    /// <summary>The transport connection is established.</summary>
    Connected = 1,

    /// <summary>The protocol handshake completed.</summary>
    HandshakeSucceeded = 2,

    /// <summary>Credentials were accepted and the character list is available.</summary>
    Authenticated = 3,

    /// <summary>The player chose a character.</summary>
    CharacterChosen = 4,

    /// <summary>The content revision is fetched, verified, and active.</summary>
    ContentLoaded = 5,

    /// <summary>The character is placed in the zone.</summary>
    ZoneEntered = 6,

    /// <summary>The player asked to disconnect.</summary>
    Disconnect = 7,

    /// <summary>The reliable work has been flushed.</summary>
    Drained = 8,

    /// <summary>The transport failed or was closed by the peer.</summary>
    ConnectionLost = 9,
}

/// <summary>
/// Why a session transition did not happen, or what ended the session.
/// </summary>
public enum ClientSessionError : byte
{
    /// <summary>No error; the transition succeeded.</summary>
    None = 0,

    /// <summary>The event is not valid in the current state.</summary>
    InvalidTransition = 1,

    /// <summary>The current state outlived its caller-supplied deadline.</summary>
    Timeout = 2,

    /// <summary>The transport failed or the peer closed the session.</summary>
    ConnectionLost = 3,
}

/// <summary>
/// The outcome of offering one event to the client session.
/// </summary>
/// <param name="Succeeded">Whether the state changed.</param>
/// <param name="From">The state before the event.</param>
/// <param name="To">The state after the event; equal to <paramref name="From"/> on failure.</param>
/// <param name="Event">The event that was offered, or <see langword="null"/> for a timeout check.</param>
/// <param name="Error">Why the transition did not happen, or <see cref="ClientSessionError.None"/>.</param>
public readonly record struct ClientSessionTransition(
    bool Succeeded,
    ClientSessionState From,
    ClientSessionState To,
    ClientSessionEvent? Event,
    ClientSessionError Error)
{
    /// <summary>Creates a successful transition.</summary>
    /// <param name="from">The state before the event.</param>
    /// <param name="to">The state after the event.</param>
    /// <param name="event">The event that was applied.</param>
    /// <returns>A successful transition value.</returns>
    public static ClientSessionTransition Success(
        ClientSessionState from,
        ClientSessionState to,
        ClientSessionEvent @event) => new(true, from, to, @event, ClientSessionError.None);

    /// <summary>Creates a failed transition that leaves the state unchanged.</summary>
    /// <param name="state">The current state.</param>
    /// <param name="event">The event that was refused.</param>
    /// <param name="error">Why the event was refused.</param>
    /// <returns>A failed transition value.</returns>
    public static ClientSessionTransition Failure(
        ClientSessionState state,
        ClientSessionEvent @event,
        ClientSessionError error) => new(false, state, state, @event, error);
}
