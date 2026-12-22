namespace CryBits.Client.Runtime.Connection;

/// <summary>
/// Configuration of the client session state machine.
/// </summary>
/// <remarks>
/// <para>
/// Every timeout is expressed in caller clock units. The session never reads a wall clock, so the host
/// decides whether a unit is a millisecond, a frame, or a test counter, and a deterministic harness
/// can advance time without sleeping.
/// </para>
/// <para>
/// A timeout applies to the transitional states only. <see cref="ClientSessionState.CharacterSelect"/>
/// and <see cref="ClientSessionState.Active"/> wait for the player, not for the network, and therefore
/// carry no deadline.
/// </para>
/// </remarks>
public sealed record ClientSessionOptions
{
    /// <summary>The default timeout of a transitional state, in caller clock units.</summary>
    public const long DefaultTransitionTimeoutUnits = 30_000;

    /// <summary>How long a transitional state may last, in caller clock units.</summary>
    public long TransitionTimeoutUnits { get; init; } = DefaultTransitionTimeoutUnits;
}
