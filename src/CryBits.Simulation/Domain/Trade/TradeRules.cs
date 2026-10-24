namespace CryBits.Simulation.Domain.Trade;

/// <summary>
/// The integer tunables that govern trade sessions.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CryBits.Content.Rules.GameRules"/> has no trade block yet, so this simulation-owned value
/// carries the two bounds the domain needs. A content package can replace it later without touching the
/// state machine.
/// </para>
/// <para>
/// Invitation lifetimes are measured in ticks, never in wall-clock seconds, so two hosts reject the same
/// stale handshake on the same tick.
/// </para>
/// </remarks>
public readonly record struct TradeRules
{
    /// <summary>The default invite lifetime in ticks: thirty seconds at the 30 Hz authoritative rate.</summary>
    public const int DefaultInviteExpiryTicks = 30 * 30;

    /// <summary>Creates trade tunables.</summary>
    /// <param name="inviteExpiryTicks">How long an unanswered trade invite stays acceptable. Must be positive.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="inviteExpiryTicks"/> is not positive.</exception>
    public TradeRules(int inviteExpiryTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inviteExpiryTicks);
        InviteExpiryTicks = inviteExpiryTicks;
    }

    /// <summary>Gets the tunables a host uses when content does not carry a trade block.</summary>
    public static TradeRules Default { get; } = new(DefaultInviteExpiryTicks);

    /// <summary>Gets how long an unanswered trade invite stays acceptable, in ticks.</summary>
    public int InviteExpiryTicks { get; }
}
