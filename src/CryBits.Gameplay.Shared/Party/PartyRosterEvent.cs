using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>
/// A fact: the authoritative roster of one party, including member names and vitals.
/// </summary>
/// <remarks>
/// The roster is pushed to every live member whenever membership, leadership, a member's name, or a
/// member's vitals change, so the party window never depends on the member being inside the observer's
/// area of interest to render names and health.
/// </remarks>
/// <param name="Party">The party identity value.</param>
/// <param name="Leader">The durable identity of the leader, or empty when the party dissolved.</param>
/// <param name="Members">The inline member storage, valid for the first <paramref name="MemberCount"/> entries.</param>
/// <param name="MemberCount">The number of members in <paramref name="Members"/>, in join order.</param>
/// <param name="Tick">The tick at which the roster was assembled.</param>
public readonly record struct PartyRosterEvent(
    ulong Party,
    EntityKey Leader,
    PartyMemberList Members,
    int MemberCount,
    Tick Tick
)
{
    /// <summary>The largest roster an event carries.</summary>
    public const int MaxMembers = 8;
}
