using CryBits.Core.Ids;
using System.Runtime.CompilerServices;

namespace CryBits.Simulation.Domain.Party;

/// <summary>
/// An immutable, allocation-free snapshot of one party roster.
/// </summary>
/// <remarks>
/// The view copies the roster into inline storage, so it stays valid after the registry mutates or
/// dissolves the party it came from. Members are listed in join order, which is the deterministic order
/// the registry adds and removes them in; a leader change never reorders the roster.
/// </remarks>
public readonly struct PartyView
{
    private readonly PartyMemberKeyBuffer _members;

    /// <summary>Creates a view over a roster.</summary>
    /// <param name="id">The party identity.</param>
    /// <param name="leader">The durable identity of the leader.</param>
    /// <param name="members">
    /// The members in join order. More than <see cref="PartyRegistry.MaxMembers"/> entries are ignored.
    /// </param>
    public PartyView(PartyId id, EntityKey leader, ReadOnlySpan<EntityKey> members)
    {
        var count = Math.Min(members.Length, PartyRegistry.MaxMembers);
        PartyMemberKeyBuffer buffer = default;

        for (var index = 0; index < count; index++)
        {
            buffer[index] = members[index];
        }

        this = default;
        _members = buffer;
        Id = id;
        Leader = leader;
        MemberCount = count;
    }

    /// <summary>Gets the party identity.</summary>
    public PartyId Id { get; }

    /// <summary>Gets the durable identity of the leader.</summary>
    public EntityKey Leader { get; }

    /// <summary>Gets the number of members, including the leader.</summary>
    public int MemberCount { get; }

    /// <summary>Gets a value indicating whether this view names a real party.</summary>
    public bool Exists => !Id.IsEmpty && MemberCount > 0;

    /// <summary>Gets the member at one roster position.</summary>
    /// <param name="index">The zero-based position in join order.</param>
    /// <returns>The member identity.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not a roster position.</exception>
    public EntityKey MemberAt(int index)
    {
        if ((uint)index >= (uint)MemberCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"The roster holds {MemberCount} members.");
        }

        return _members[index];
    }

    /// <summary>Determines whether a durable identity belongs to this party.</summary>
    /// <param name="member">The member identity to test.</param>
    /// <returns><see langword="true"/> when the member is on the roster.</returns>
    public bool Contains(EntityKey member)
    {
        for (var index = 0; index < MemberCount; index++)
        {
            if (_members[index].Equals(member))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The inline roster storage behind <see cref="PartyView"/> and the registry.</summary>
[InlineArray(PartyRegistry.MaxMembers)]
internal struct PartyMemberKeyBuffer
{
    private EntityKey _element0;
}
