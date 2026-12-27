using CryBits.Core.Time;
namespace CryBits.Gameplay.Server.Trade;

/// <summary>
/// The integer tunables that govern one zone's trade sessions.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CryBits.Content.Rules.GameRules"/> has no trade block yet, so this simulation-owned value
/// carries the bounds the domain needs. A content package can replace it later without touching the state
/// machine.
/// </para>
/// <para>
/// Every lifetime is measured in ticks, never in wall-clock seconds, so two hosts reject the same stale
/// handshake or offer on the same tick. The finished-session retention bounds the fixed pool: a cancelled
/// or committed session stays readable for that many ticks, then the maintenance pass recycles its slot.
/// </para>
/// </remarks>
public readonly record struct TradeRules
{
    /// <summary>The default invite lifetime in ticks: thirty seconds at the 30 Hz authoritative rate.</summary>
    public const int DefaultInviteExpiryTicks = 30 * TickRate.DefaultHertz;

    /// <summary>The default offer/confirmation lifetime in ticks: thirty seconds at the 30 Hz rate.</summary>
    public const int DefaultOfferTimeoutTicks = 30 * TickRate.DefaultHertz;

    /// <summary>The default retention of a finished session in ticks: ten seconds at the 30 Hz rate.</summary>
    public const int DefaultFinishedRetentionTicks = 10 * TickRate.DefaultHertz;

    /// <summary>Creates trade tunables.</summary>
    /// <param name="inviteExpiryTicks">How long an unanswered trade invite stays acceptable. Must be positive.</param>
    /// <param name="offerTimeoutTicks">
    /// How long an open offer set stays confirmable after its last offer or confirmation. Must be positive.
    /// </param>
    /// <param name="finishedRetentionTicks">
    /// How long a committed or cancelled session stays readable before its pool slot is recycled. Zero
    /// recycles it at the next maintenance pass. Must not be negative.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public TradeRules(
        int inviteExpiryTicks,
        int offerTimeoutTicks = DefaultOfferTimeoutTicks,
        int finishedRetentionTicks = DefaultFinishedRetentionTicks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inviteExpiryTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(offerTimeoutTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(finishedRetentionTicks);

        InviteExpiryTicks = inviteExpiryTicks;
        OfferTimeoutTicks = offerTimeoutTicks;
        FinishedRetentionTicks = finishedRetentionTicks;
    }

    /// <summary>Gets the tunables a host uses when content does not carry a trade block.</summary>
    public static TradeRules Default { get; } = new(
        DefaultInviteExpiryTicks,
        DefaultOfferTimeoutTicks,
        DefaultFinishedRetentionTicks);

    /// <summary>Gets how long an unanswered trade invite stays acceptable, in ticks.</summary>
    public int InviteExpiryTicks { get; }

    /// <summary>Gets how long an open offer set stays confirmable after its last activity, in ticks.</summary>
    public int OfferTimeoutTicks { get; }

    /// <summary>Gets how long a finished session stays readable before its slot is recycled, in ticks.</summary>
    public int FinishedRetentionTicks { get; }
}
