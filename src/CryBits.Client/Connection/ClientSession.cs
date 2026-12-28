using System.Collections.Immutable;

namespace CryBits.Client.Connection;

/// <summary>
/// The client session lifecycle as an explicit, clock-free state machine.
/// </summary>
/// <remarks>
/// <para>
/// The happy path is
/// <c>Disconnected → Connecting → Handshaking → Authenticating → CharacterSelect →
/// LoadingContent → EnteringZone → Active → Draining → Disconnected</c>.
/// </para>
/// <para>
/// Transitions are explicit and total: every (state, event) pair either moves the machine or returns a
/// failure that leaves it exactly where it was. An invalid transition is a caller defect or a
/// duplicated network callback, not a reason to tear the session down, so the state is never changed
/// by a refused event.
/// </para>
/// <para>
/// Two events are accepted from more than one state on purpose:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <see cref="ClientSessionEvent.Disconnect"/> in <see cref="ClientSessionState.Active"/> drains
/// first, because the reliable channels may still hold a command; in any transitional state it closes
/// immediately, because there is nothing worth flushing.
/// </description></item>
/// <item><description>
/// <see cref="ClientSessionEvent.ConnectionLost"/> closes the session from every state except
/// <see cref="ClientSessionState.Disconnected"/>, which is already closed.
/// </description></item>
/// </list>
/// <para>
/// Time is caller-supplied. Entering a transitional state stamps
/// <see cref="Deadline"/> as <c>now + TransitionTimeoutUnits</c>; <see cref="Advance"/> and every
/// event check compare the caller's value against it. <see cref="ClientSessionState.Active"/> and
/// <see cref="ClientSessionState.CharacterSelect"/> carry no deadline because they wait for the player.
/// </para>
/// </remarks>
public sealed class ClientSession
{
    private static readonly ImmutableArray<ClientSessionState> TransitionalStates =
    [
        ClientSessionState.Connecting,
        ClientSessionState.Handshaking,
        ClientSessionState.Authenticating,
        ClientSessionState.LoadingContent,
        ClientSessionState.EnteringZone,
        ClientSessionState.Draining,
    ];

    private readonly long _transitionTimeoutUnits;

    /// <summary>Creates a session in <see cref="ClientSessionState.Disconnected"/>.</summary>
    /// <param name="options">Session options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentOutOfRangeException">The transition timeout is negative.</exception>
    public ClientSession(ClientSessionOptions? options = null)
    {
        Options = options ?? new ClientSessionOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(Options.TransitionTimeoutUnits);

        _transitionTimeoutUnits = Options.TransitionTimeoutUnits;
        State = ClientSessionState.Disconnected;
    }

    /// <summary>The options the session was created with.</summary>
    public ClientSessionOptions Options { get; }

    /// <summary>The current state.</summary>
    public ClientSessionState State { get; private set; }

    /// <summary>
    /// The caller-clock value after which the current state times out, or <see langword="null"/> when
    /// the state has no deadline.
    /// </summary>
    public long? Deadline { get; private set; }

    /// <summary>The error that ended the session, or <see cref="ClientSessionError.None"/>.</summary>
    public ClientSessionError LastError { get; private set; }

    /// <summary>Returns whether the session is live.</summary>
    public bool IsActive => State == ClientSessionState.Active;

    /// <summary>Returns whether the input pipeline may emit commands.</summary>
    public bool CanSendCommands => State == ClientSessionState.Active;

    /// <summary>Returns whether the steady-state snapshot stream may be applied.</summary>
    /// <remarks>
    /// <see cref="ClientSessionState.EnteringZone"/> may already receive the first keyframe, which is
    /// applied before the character is announced as placed.
    /// </remarks>
    public bool CanApplySnapshots => State is ClientSessionState.EnteringZone or ClientSessionState.Active;

    /// <summary>Returns whether the session is closed and may be reconnected.</summary>
    public bool IsClosed => State == ClientSessionState.Disconnected;

    /// <summary>Returns whether a state has a timeout deadline.</summary>
    /// <param name="state">The state to test.</param>
    /// <returns><see langword="true"/> for a transitional state.</returns>
    public static bool IsTransitional(ClientSessionState state) => TransitionalStates.Contains(state);

    /// <summary>Offers one event to the state machine.</summary>
    /// <param name="event">The event to apply.</param>
    /// <param name="nowUnits">The current caller clock value; must not be negative.</param>
    /// <returns>The transition, successful or refused.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nowUnits"/> is negative.</exception>
    /// <remarks>
    /// An event offered after the current state's deadline is answered with a
    /// <see cref="ClientSessionError.Timeout"/> failure and closes the session, because the state it
    /// was waiting on can no longer be trusted. Call <see cref="Advance"/> each frame to observe the
    /// timeout without an event.
    /// </remarks>
    public ClientSessionTransition Fire(ClientSessionEvent @event, long nowUnits)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nowUnits);

        if (HasExpired(nowUnits))
        {
            return FailTimeout(nowUnits);
        }

        if (@event == ClientSessionEvent.ConnectionLost)
        {
            return Close(ClientSessionError.ConnectionLost, @event, nowUnits);
        }

        var from = State;
        ClientSessionState? to = @event switch
        {
            ClientSessionEvent.Connect when from == ClientSessionState.Disconnected => ClientSessionState.Connecting,
            ClientSessionEvent.Connected when from == ClientSessionState.Connecting => ClientSessionState.Handshaking,
            ClientSessionEvent.HandshakeSucceeded when from == ClientSessionState.Handshaking =>
                ClientSessionState.Authenticating,
            ClientSessionEvent.Authenticated when from == ClientSessionState.Authenticating =>
                ClientSessionState.CharacterSelect,
            ClientSessionEvent.CharacterChosen when from == ClientSessionState.CharacterSelect =>
                ClientSessionState.LoadingContent,
            ClientSessionEvent.ContentLoaded when from == ClientSessionState.LoadingContent =>
                ClientSessionState.EnteringZone,
            ClientSessionEvent.ZoneEntered when from == ClientSessionState.EnteringZone => ClientSessionState.Active,
            ClientSessionEvent.Disconnect when from == ClientSessionState.Active => ClientSessionState.Draining,
            ClientSessionEvent.Disconnect when from != ClientSessionState.Disconnected =>
                ClientSessionState.Disconnected,
            ClientSessionEvent.Drained when from == ClientSessionState.Draining => ClientSessionState.Disconnected,
            _ => null,
        };

        if (to is not { } next)
        {
            return ClientSessionTransition.Failure(from, @event, ClientSessionError.InvalidTransition);
        }

        Enter(next, nowUnits);
        return ClientSessionTransition.Success(from, next, @event);
    }

    /// <summary>Checks the current state's deadline against the caller clock.</summary>
    /// <param name="nowUnits">The current caller clock value; must not be negative.</param>
    /// <returns><see langword="true"/> when this call closed the session on its deadline.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nowUnits"/> is negative.</exception>
    /// <remarks>
    /// A timeout closes the session with <see cref="ClientSessionError.Timeout"/>. A state without a
    /// deadline never times out, so an idle character select or a live session is left alone. The return
    /// value reports that the state moved, which matches the terminal-transition semantics of
    /// <see cref="ClientSessionTransition.Succeeded"/>.
    /// </remarks>
    public bool Advance(long nowUnits)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nowUnits);

        if (!HasExpired(nowUnits))
        {
            return false;
        }

        FailTimeout(nowUnits);
        return true;
    }

    /// <summary>Forgets the session and returns to <see cref="ClientSessionState.Disconnected"/>.</summary>
    /// <remarks>
    /// Reset is for a reconnect or a test setup. It clears the recorded error and the deadline; it does
    /// not touch any transport, replica, or prediction state, which the host resets alongside it.
    /// </remarks>
    public void Reset()
    {
        State = ClientSessionState.Disconnected;
        Deadline = null;
        LastError = ClientSessionError.None;
    }

    private bool HasExpired(long nowUnits) => Deadline is { } deadline && nowUnits > deadline;

    private ClientSessionTransition FailTimeout(long nowUnits)
    {
        var from = State;
        Enter(ClientSessionState.Disconnected, nowUnits);
        LastError = ClientSessionError.Timeout;

        return ClientSessionTransition.Terminal(from, @event: null, ClientSessionError.Timeout);
    }

    private ClientSessionTransition Close(ClientSessionError error, ClientSessionEvent @event, long nowUnits)
    {
        if (State == ClientSessionState.Disconnected)
        {
            return ClientSessionTransition.Failure(
                ClientSessionState.Disconnected,
                @event,
                ClientSessionError.InvalidTransition
            );
        }

        var from = State;
        Enter(ClientSessionState.Disconnected, nowUnits);
        LastError = error;
        return ClientSessionTransition.Terminal(from, @event, error);
    }

    private void Enter(ClientSessionState next, long nowUnits)
    {
        // A reconnect is a fresh attempt: the previous attempt's terminal error is history, not state the
        // new attempt should inherit.
        if (next == ClientSessionState.Connecting)
        {
            LastError = ClientSessionError.None;
        }

        State = next;
        Deadline = IsTransitional(next) ? nowUnits + _transitionTimeoutUnits : null;
    }
}
