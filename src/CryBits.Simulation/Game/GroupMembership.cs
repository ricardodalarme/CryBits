using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Game;

/// <summary>The groups that share map copies and widen each other's interest, such as parties.</summary>
public interface IGroupMembership : IMapCopyGroups
{
    /// <summary>Changes when any group's membership changes.</summary>
    int Revision { get; }

    /// <summary>The most members one group may have.</summary>
    int MaxMembers { get; }

    /// <summary>Copies the durable keys of a member's group into <paramref name="members"/>.</summary>
    /// <param name="member">The member to look up.</param>
    /// <param name="members">The destination buffer.</param>
    /// <returns>The number of members copied, or zero when the member is in no group.</returns>
    int CopyMembers(EntityKey member, Span<EntityKey> members);

    /// <summary>Removes a member from its group, if it has one.</summary>
    /// <param name="member">The member to remove.</param>
    /// <param name="tick">The authoritative tick of the removal.</param>
    /// <returns><see langword="true"/> when the member was in a group.</returns>
    bool Remove(EntityKey member, Tick tick);
}
