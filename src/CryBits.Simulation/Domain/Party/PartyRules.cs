namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// The integer tunables that govern party membership.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CryBits.Content.Rules.GameRules"/> carries the party experience share percentage
/// (<see cref="CryBits.Content.Rules.ProgressionRules.PartySharePercent"/>) but has no party block yet:
/// it does not define a size limit, an invite lifetime, or a leader-offline grace period. Adding fields to
/// the content model is owned by a content package, so this simulation-owned value carries the three
/// missing bounds until a <c>PartyRules</c> content block replaces it. The experience split continues to
/// read the authored percentage from <see cref="CryBits.Content.Rules.GameRules"/>; no value is duplicated
/// here.
/// </para>
/// <para>
/// All three values are tick-based integers. There is no wall-clock deadline anywhere in the party domain.
/// </para>
/// </remarks>
public readonly record struct PartyRules
{
    /// <summary>
    /// The default party size limit: the leader plus three members.
    /// </summary>
    /// <remarks>
    /// The legacy host defaulted to three total members. The target aggregate bounds a party by a rule
    /// instead of a host configuration, and four is the smallest limit that still exercises a multi-member
    /// split with a spare slot. Content may author any positive limit up to
    /// <see cref="PartyRegistry.MaxMembers"/>.
    /// </remarks>
    public const int DefaultSizeLimit = 4;

    /// <summary>The default invite lifetime in ticks: thirty seconds at the 30 Hz authoritative rate.</summary>
    public const int DefaultInviteExpiryTicks = 30 * 30;

    /// <summary>The default leader-offline grace period in ticks: sixty seconds at the 30 Hz rate.</summary>
    public const int DefaultLeaderOfflineGraceTicks = 60 * 30;

    /// <summary>Creates party tunables.</summary>
    /// <param name="sizeLimit">
    /// The maximum number of members, including the leader. Must be at least two and at most
    /// <see cref="PartyRegistry.MaxMembers"/>.
    /// </param>
    /// <param name="inviteExpiryTicks">How long an unanswered invite stays acceptable. Must be positive.</param>
    /// <param name="leaderOfflineGraceTicks">
    /// How long a party survives with an offline leader. Zero dissolves it at the next maintenance tick.
    /// Must not be negative.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public PartyRules(int sizeLimit, int inviteExpiryTicks, int leaderOfflineGraceTicks)
    {
        if (sizeLimit is < 2 or > PartyRegistry.MaxMembers)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sizeLimit),
                sizeLimit,
                $"A party size limit must be between 2 and {PartyRegistry.MaxMembers}.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inviteExpiryTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(leaderOfflineGraceTicks);

        SizeLimit = sizeLimit;
        InviteExpiryTicks = inviteExpiryTicks;
        LeaderOfflineGraceTicks = leaderOfflineGraceTicks;
    }

    /// <summary>Gets the tunables a host uses when content does not carry a party block.</summary>
    public static PartyRules Default { get; } = new(
        DefaultSizeLimit,
        DefaultInviteExpiryTicks,
        DefaultLeaderOfflineGraceTicks);

    /// <summary>Gets the maximum number of members, including the leader.</summary>
    public int SizeLimit { get; }

    /// <summary>Gets how long an unanswered invite stays acceptable, in ticks.</summary>
    public int InviteExpiryTicks { get; }

    /// <summary>Gets how long a party survives with an offline leader, in ticks.</summary>
    public int LeaderOfflineGraceTicks { get; }
}
