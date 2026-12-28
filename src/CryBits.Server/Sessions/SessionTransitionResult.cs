using CryBits.Networking.Errors;

namespace CryBits.Server.Sessions;

/// <summary>
/// The outcome of one state-machine transition.
/// </summary>
/// <param name="Success">Whether the trigger is legal in the current state.</param>
/// <param name="Previous">The state before the trigger.</param>
/// <param name="Current">The state after the trigger.</param>
/// <param name="ErrorCode">The protocol error code for an illegal transition, otherwise <see cref="ProtocolErrorCode.None"/>.</param>
/// <param name="Detail">A deterministic, non-sensitive explanation for a rejection.</param>
/// <remarks>
/// An illegal transition is a local protocol violation. The caller closes the session once and never
/// answers a peer rejection with another rejection.
/// </remarks>
public readonly record struct SessionTransitionResult(
    bool Success,
    SessionState Previous,
    SessionState Current,
    ProtocolErrorCode ErrorCode,
    string Detail
)
{
    /// <summary>Returns <see langword="true"/> when the trigger changed the state.</summary>
    public bool Changed => Success && Previous != Current;

    /// <summary>Returns <see langword="true"/> when the session is terminal.</summary>
    public bool IsClosed => Current == SessionState.Closed;
}
