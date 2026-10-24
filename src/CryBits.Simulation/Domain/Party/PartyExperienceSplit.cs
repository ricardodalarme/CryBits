using CryBits.Core.Ids;

namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// The deterministic integer arithmetic of a party experience award.
/// </summary>
/// <remarks>
/// <para>
/// The award is split once, at the source: the killer's award forms a party pool of
/// <c>award * PartySharePercent / 100</c>, and each eligible member receives an equal part of that pool.
/// There is no per-member component, no recursive share intent, and no second pass that would split a
/// share again.
/// </para>
/// <para>
/// The rules are integer-only and truncate toward zero:
/// </para>
/// <list type="bullet">
/// <item><description><see cref="PartyPool"/> rounds the authored percentage down, so a party can never mint experience.</description></item>
/// <item><description><see cref="ShareOfPool"/> rounds the equal share down; the remainder is not awarded.</description></item>
/// <item><description>Duplicate or empty member identities are ignored, so a corrupted roster cannot pay one member twice.</description></item>
/// </list>
/// <para>
/// Dropping the division remainder is deliberate: an award is conserved, never inflated, and every host
/// that evaluates the same award with the same roster observes the same per-member numbers.
/// </para>
/// </remarks>
public static class PartyExperienceSplit
{
    /// <summary>The per-hundred denominator of the authored party share percentage.</summary>
    public const int PercentDenominator = 100;

    /// <summary>Computes the part of an award the party shares, rounding down.</summary>
    /// <param name="award">The experience the source awarded; a non-positive value yields no pool.</param>
    /// <param name="sharePercent">The authored party share percentage, from zero to one hundred.</param>
    /// <returns>The experience the party pool distributes; never more than the award.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sharePercent"/> is outside 0..100.</exception>
    public static long PartyPool(long award, int sharePercent)
    {
        if (sharePercent is < 0 or > PercentDenominator)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sharePercent),
                sharePercent,
                "The party share percentage must be between 0 and 100.");
        }

        if (award <= 0 || sharePercent == 0)
        {
            return 0;
        }

        // (award * percent) / 100 evaluated without overflowing a 64-bit award.
        var whole = award / PercentDenominator * sharePercent;
        var fractional = award % PercentDenominator * sharePercent / PercentDenominator;
        return whole + fractional;
    }

    /// <summary>Computes one member's equal share of a pool, rounding down.</summary>
    /// <param name="pool">The party pool, as computed by <see cref="PartyPool"/>.</param>
    /// <param name="memberCount">The number of eligible members; must be at least one.</param>
    /// <returns>The share of one member; zero when the pool is empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="memberCount"/> is not positive.</exception>
    public static long ShareOfPool(long pool, int memberCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(memberCount);
        return pool <= 0 ? 0 : pool / memberCount;
    }

    /// <summary>Splits one award across eligible members and writes each member's share.</summary>
    /// <param name="award">The experience the source awarded; a non-positive value awards nothing.</param>
    /// <param name="sharePercent">The authored party share percentage, from zero to one hundred.</param>
    /// <param name="members">
    /// The eligible member identities, in the party's join order. Empty or duplicate identities are
    /// ignored.
    /// </param>
    /// <param name="shares">
    /// The buffer that receives one share per eligible member, in the same order. It may be shorter than
    /// <paramref name="members"/>; the extra members are then ignored.
    /// </param>
    /// <returns>The number of shares written, which is the number of eligible members paid.</returns>
    /// <remarks>
    /// The caller filters eligibility (liveness, zone, level range) before calling: this method performs no
    /// world access and knows nothing about components or zones.
    /// </remarks>
    public static int Split(
        long award,
        int sharePercent,
        ReadOnlySpan<EntityKey> members,
        Span<long> shares)
    {
        var pool = PartyPool(award, sharePercent);
        var limit = Math.Min(members.Length, shares.Length);
        var eligible = 0;

        for (var index = 0; index < limit; index++)
        {
            if (!IsDuplicate(members, index))
            {
                eligible++;
            }
        }

        if (eligible == 0)
        {
            return 0;
        }

        var share = ShareOfPool(pool, eligible);
        var written = 0;

        for (var index = 0; index < limit; index++)
        {
            if (IsDuplicate(members, index))
            {
                continue;
            }

            shares[written] = share;
            written++;
        }

        return written;
    }

    /// <summary>Determines whether the identity at one position is empty or appeared earlier.</summary>
    private static bool IsDuplicate(ReadOnlySpan<EntityKey> members, int index)
    {
        var member = members[index];
        if (member.IsEmpty)
        {
            return true;
        }

        for (var earlier = 0; earlier < index; earlier++)
        {
            if (members[earlier].Equals(member))
            {
                return true;
            }
        }

        return false;
    }
}
