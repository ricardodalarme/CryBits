namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The reason a trade session was cancelled.
/// </summary>
/// <remarks>
/// The reason is audit data carried on the session; it is not replicated and not interpreted by clients.
/// It exists so a host can distinguish a player request from the lifecycle cancellations that must never be
/// silently treated as a commit.
/// </remarks>
public enum TradeCancelReason
{
    /// <summary>A participant cancelled the trade explicitly.</summary>
    Command = 0,

    /// <summary>A participant disconnected, died, or its session began draining.</summary>
    Disconnect = 1,

    /// <summary>A participant started or failed a zone transfer.</summary>
    ZoneTransfer = 2,

    /// <summary>The host restarted and the ephemeral session cannot survive.</summary>
    Restart = 3,

    /// <summary>The invite expired before the trade began.</summary>
    InviteExpired = 4,
}
