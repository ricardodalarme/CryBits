using CryBits.Networking.Errors;
using CryBits.Server.Options;

namespace CryBits.Server.Sessions;

/// <summary>
/// The explicit session lifecycle table.
/// </summary>
/// <remarks>
/// <para>
/// The machine is transport-free and clock-free: the caller supplies a monotonic time in milliseconds
/// and the machine only computes deadlines. Every wait has a deadline from
/// <see cref="SessionTimeoutOptions"/>; a zero timeout disables that wait.
/// </para>
/// <para>
/// An illegal trigger is a local protocol violation: it produces
/// <see cref="ProtocolErrorCode.InvalidState"/> and leaves the state unchanged. The actor decides how to
/// close, so the machine never performs I/O.
/// </para>
/// </remarks>
public sealed class SessionStateMachine
{
    private readonly SessionTimeoutOptions _timeouts;

    /// <summary>Creates a machine in <see cref="SessionState.Connecting"/>.</summary>
    /// <param name="timeouts">The lifecycle timeouts.</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeouts"/> is <see langword="null"/>.</exception>
    public SessionStateMachine(SessionTimeoutOptions timeouts)
    {
        _timeouts = timeouts ?? throw new ArgumentNullException(nameof(timeouts));
        State = SessionState.Connecting;
        Deadline = long.MaxValue;
    }

    // Volatile: other threads read the state and then what was published before it, such as the close reason.
    private volatile SessionState _state;

    /// <summary>The current state.</summary>
    public SessionState State
    {
        get => _state;
        private set => _state = value;
    }

    /// <summary>
    /// The monotonic deadline of the current wait in milliseconds, or <see cref="long.MaxValue"/> when no
    /// deadline applies.
    /// </summary>
    public long Deadline { get; private set; }

    /// <summary>Returns <see langword="true"/> when the current wait has a deadline.</summary>
    public bool HasDeadline => Deadline != long.MaxValue;

    /// <summary>Applies one trigger.</summary>
    /// <param name="trigger">The lifecycle fact.</param>
    /// <param name="now">The current monotonic time in milliseconds.</param>
    /// <returns>The transition outcome.</returns>
    public SessionTransitionResult Apply(SessionTrigger trigger, long now)
    {
        var previous = State;

        if (State == SessionState.Closed)
        {
            return Invalid(previous, trigger);
        }

        if (trigger == SessionTrigger.PeerProtocolError)
        {
            // A peer rejection is terminal in every open state, including Active. The actor records the
            // reason and closes without replying.
            State = SessionState.Closed;
            Deadline = long.MaxValue;
            return new SessionTransitionResult(true, previous, State, ProtocolErrorCode.None, "");
        }

        if (trigger is SessionTrigger.Close or SessionTrigger.Timeout or SessionTrigger.ProtocolViolation)
        {
            State = SessionState.Closed;
            Deadline = long.MaxValue;
            return new SessionTransitionResult(true, previous, State, ProtocolErrorCode.None, "");
        }

        if (trigger == SessionTrigger.BeginDrain)
        {
            State = SessionState.Draining;
            Deadline = ComputeDeadline(_timeouts.DrainingMilliseconds, now);
            return new SessionTransitionResult(true, previous, State, ProtocolErrorCode.None, "");
        }

        var next = Next(State, trigger);
        if (!next.HasValue)
        {
            return Invalid(previous, trigger);
        }

        State = next.Value;
        Deadline = ComputeDeadline(TimeoutFor(State), now);
        return new SessionTransitionResult(true, previous, State, ProtocolErrorCode.None, "");
    }

    /// <summary>Returns whether a trigger is legal in a state without applying it.</summary>
    /// <param name="state">The state to test.</param>
    /// <param name="trigger">The lifecycle fact.</param>
    /// <returns><see langword="true"/> when the trigger changes or confirms the state.</returns>
    public static bool IsLegal(SessionState state, SessionTrigger trigger)
    {
        if (state == SessionState.Closed)
        {
            return false;
        }

        if (
            trigger
            is SessionTrigger.PeerProtocolError
                or SessionTrigger.Close
                or SessionTrigger.Timeout
                or SessionTrigger.ProtocolViolation
        )
        {
            return true;
        }

        if (trigger == SessionTrigger.BeginDrain)
        {
            return true;
        }

        return Next(state, trigger).HasValue;
    }

    /// <summary>Returns whether the current wait expired at <paramref name="now"/>.</summary>
    /// <param name="now">The current monotonic time in milliseconds.</param>
    /// <returns><see langword="true"/> when the state has a deadline that has passed.</returns>
    public bool IsExpired(long now) => HasDeadline && now >= Deadline;

    /// <summary>Refreshes the idle deadline after valid activity.</summary>
    /// <param name="now">The current monotonic time in milliseconds.</param>
    /// <remarks>
    /// Only <see cref="SessionState.Active"/> has an idle deadline. A command or acknowledgement from a
    /// live peer pushes it forward, so an active session is never closed for inactivity while it is
    /// still sending valid input.
    /// </remarks>
    public void Touch(long now)
    {
        if (State == SessionState.Active)
        {
            Deadline = ComputeDeadline(_timeouts.ActiveIdleMilliseconds, now);
        }
    }

    private int TimeoutFor(SessionState state) =>
        state switch
        {
            SessionState.Connecting => _timeouts.ConnectingMilliseconds,
            SessionState.Authenticating => _timeouts.AuthenticatingMilliseconds,
            SessionState.Authenticated => _timeouts.SelectingCharacterMilliseconds,
            SessionState.SelectingCharacter => _timeouts.SelectingCharacterMilliseconds,
            SessionState.LoadingContent => _timeouts.LoadingContentMilliseconds,
            SessionState.EnteringZone => _timeouts.EnteringZoneMilliseconds,
            SessionState.Active => _timeouts.ActiveIdleMilliseconds,
            SessionState.Draining => _timeouts.DrainingMilliseconds,
            _ => 0,
        };

    private static long ComputeDeadline(int timeoutMilliseconds, long now)
    {
        if (timeoutMilliseconds <= 0)
        {
            return long.MaxValue;
        }

        var deadline = now + timeoutMilliseconds;
        return deadline < now ? long.MaxValue : deadline;
    }

    private static SessionState? Next(SessionState state, SessionTrigger trigger) =>
        (state, trigger) switch
        {
            (SessionState.Connecting, SessionTrigger.TransportAccepted) => SessionState.Authenticating,
            (SessionState.Authenticating, SessionTrigger.AuthenticationStarted) => SessionState.Authenticating,
            (SessionState.Authenticating, SessionTrigger.AuthenticationSucceeded) => SessionState.Authenticated,
            (SessionState.Authenticating, SessionTrigger.AuthenticationFailed) => SessionState.Closed,
            (SessionState.Authenticated, SessionTrigger.CharacterSelectionStarted) => SessionState.SelectingCharacter,
            (SessionState.SelectingCharacter, SessionTrigger.CharacterSelected) => SessionState.LoadingContent,
            (SessionState.LoadingContent, SessionTrigger.ContentLoadCompleted) => SessionState.EnteringZone,
            (SessionState.EnteringZone, SessionTrigger.ZoneEntered) => SessionState.Active,
            (SessionState.Draining, SessionTrigger.DrainCompleted) => SessionState.Closed,
            _ => null,
        };

    private static SessionTransitionResult Invalid(SessionState state, SessionTrigger trigger) =>
        new(
            false,
            state,
            state,
            ProtocolErrorCode.InvalidState,
            $"The session trigger {trigger} is not valid in state {state}."
        );
}
