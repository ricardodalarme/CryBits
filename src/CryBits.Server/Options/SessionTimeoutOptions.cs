namespace CryBits.Server.Options;

/// <summary>
/// Session lifecycle timeouts, expressed in monotonic milliseconds.
/// </summary>
/// <remarks>
/// The values are read through the injected server clock, never from the wall clock, so a test can
/// advance time deterministically. A zero value disables that deadline.
/// </remarks>
public sealed record SessionTimeoutOptions
{
    /// <summary>How long a transport may stay connected before opening the handshake.</summary>
    public int ConnectingMilliseconds { get; init; } = 10_000;

    /// <summary>How long authentication may take.</summary>
    public int AuthenticatingMilliseconds { get; init; } = 15_000;

    /// <summary>How long the character list may be shown before a selection is required.</summary>
    public int SelectingCharacterMilliseconds { get; init; } = 600_000;

    /// <summary>How long loading content and the character may take.</summary>
    public int LoadingContentMilliseconds { get; init; } = 30_000;

    /// <summary>How long entering the zone may take.</summary>
    public int EnteringZoneMilliseconds { get; init; } = 15_000;

    /// <summary>How long an active session may be silent before it is closed.</summary>
    public int ActiveIdleMilliseconds { get; init; } = 120_000;

    /// <summary>How long draining may take before the session is force-closed.</summary>
    public int DrainingMilliseconds { get; init; } = 10_000;
}
