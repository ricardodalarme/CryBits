using CryBits.Core.Results;
using System.Collections.Immutable;

namespace CryBits.Persistence.Models;

/// <summary>
/// The durable membership of one party.
/// </summary>
/// <remarks>
/// <para>
/// Party membership survives a restart; a trade session does not. The record enforces the three
/// membership invariants the provider also enforces with keys:
/// </para>
/// <list type="bullet">
///   <item><description>exactly one leader, who is always a member;</description></item>
///   <item><description>members are unique inside the party;</description></item>
///   <item><description>a character is a member of at most one party (enforced by the repository).</description></item>
/// </list>
/// <para>
/// Membership changes return a new record. Expected refusals (duplicate member, missing member,
/// leader removal) are <see cref="Result{T}"/> failures with stable persistence codes, never
/// exceptions.
/// </para>
/// <para>
/// <see cref="MemberCharacterIds"/> is normalized to ascending <see cref="Guid"/> order, so a roster
/// written and reloaded in any insertion order round-trips to the same durable value. Leadership is
/// validated against the member list even through a <c>with</c> expression; the supported change is
/// <see cref="TransferLeadership"/>.
/// </para>
/// <para>
/// <see cref="Version"/> is the optimistic concurrency token. Record operations leave it unchanged;
/// the repository owns the increment, so a member change cites the version it read and a concurrent
/// join fails with <c>persistence.conflict</c> instead of losing a member.
/// </para>
/// </remarks>
/// <param name="Id">The party identity.</param>
/// <param name="LeaderCharacterId">The character that leads the party. Must be a member.</param>
/// <param name="CreatedAt">When the party was created.</param>
/// <param name="MemberCharacterIds">The member characters, including the leader, in ascending identity order.</param>
/// <param name="Version">The optimistic concurrency token.</param>
public sealed record PartyRecord(
    Guid Id,
    Guid LeaderCharacterId,
    DateTimeOffset CreatedAt,
    ImmutableArray<Guid> MemberCharacterIds,
    long Version = 0)
{
    private readonly Guid _id = ModelValidation.RequireId(Id, nameof(Id));
    private readonly Guid _leaderCharacterId = ModelValidation.RequireId(LeaderCharacterId, nameof(LeaderCharacterId));
    private readonly ImmutableArray<Guid> _memberCharacterIds =
        NormalizeMembers(MemberCharacterIds, LeaderCharacterId);
    private readonly long _version = ValidateVersion(Version);

    /// <summary>The party identity.</summary>
    /// <exception cref="ArgumentException">The identity is empty.</exception>
    public Guid Id
    {
        get => _id;
        init => _id = ModelValidation.RequireId(value, nameof(Id));
    }

    /// <summary>The character that leads the party.</summary>
    /// <exception cref="ArgumentException">The identity is empty or is not one of the party members.</exception>
    public Guid LeaderCharacterId
    {
        get => _leaderCharacterId;
        init
        {
            var leader = ModelValidation.RequireId(value, nameof(LeaderCharacterId));
            if (!_memberCharacterIds.IsDefault && !_memberCharacterIds.Contains(leader))
            {
                throw new ArgumentException(
                    "The party leader must be one of the party members.",
                    nameof(LeaderCharacterId));
            }

            _leaderCharacterId = leader;
        }
    }

    /// <summary>The member characters, including the leader, in ascending identity order.</summary>
    /// <exception cref="ArgumentException">
    /// The collection is empty, contains an empty identity, repeats a character, or omits the leader.
    /// </exception>
    public ImmutableArray<Guid> MemberCharacterIds
    {
        get => _memberCharacterIds;
        init => _memberCharacterIds = NormalizeMembers(value, LeaderCharacterId);
    }

    /// <summary>The optimistic concurrency token.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long Version
    {
        get => _version;
        init => _version = ValidateVersion(value);
    }

    /// <summary>The number of members, including the leader.</summary>
    public int MemberCount => MemberCharacterIds.Length;

    /// <summary>Returns <see langword="true"/> when the character is a member.</summary>
    /// <param name="characterId">The character to look up.</param>
    /// <returns><see langword="true"/> when the party contains the character.</returns>
    public bool IsMember(Guid characterId) => MemberCharacterIds.Contains(characterId);

    /// <summary>Returns <see langword="true"/> when the character leads the party.</summary>
    /// <param name="characterId">The character to look up.</param>
    /// <returns><see langword="true"/> when the character is the leader.</returns>
    public bool IsLeader(Guid characterId) => LeaderCharacterId == characterId;

    /// <summary>Adds a member and returns a new party.</summary>
    /// <param name="characterId">The character to add.</param>
    /// <returns>The updated party, or a failure with a stable code.</returns>
    public Result<PartyRecord> AddMember(Guid characterId)
    {
        if (characterId == Guid.Empty)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("A party member identity must not be empty."));
        }

        return IsMember(characterId)
            ? Result<PartyRecord>.Fail(
                PersistenceErrors.DuplicateError("The character is already a member of the party."))
            : Result<PartyRecord>.Ok(
                this with { MemberCharacterIds = MemberCharacterIds.Add(characterId) });
    }

    /// <summary>Removes a member and returns a new party.</summary>
    /// <param name="characterId">The character to remove.</param>
    /// <returns>The updated party, or a failure with a stable code.</returns>
    /// <remarks>
    /// The leader cannot be removed: leadership must be transferred or the party deleted first, so a
    /// party never ends up without its leader.
    /// </remarks>
    public Result<PartyRecord> RemoveMember(Guid characterId)
    {
        if (!IsMember(characterId))
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.NotFoundError("The character is not a member of the party."));
        }

        return IsLeader(characterId)
            ? Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("The party leader cannot be removed from the party."))
            : Result<PartyRecord>.Ok(
                this with { MemberCharacterIds = MemberCharacterIds.Remove(characterId) });
    }

    /// <summary>Transfers leadership to an existing member and returns a new party.</summary>
    /// <param name="newLeader">The member that becomes the leader.</param>
    /// <returns>The updated party, or a failure with a stable code.</returns>
    /// <remarks>
    /// This is the only supported way to change <see cref="LeaderCharacterId"/>; the leader must
    /// already be a member, and transferring to the current leader is an idempotent success.
    /// </remarks>
    public Result<PartyRecord> TransferLeadership(Guid newLeader)
    {
        if (newLeader == Guid.Empty)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("A party leader identity must not be empty."));
        }

        if (!IsMember(newLeader))
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    "The new party leader must already be a member of the party."));
        }

        return Result<PartyRecord>.Ok(
            IsLeader(newLeader) ? this : this with { LeaderCharacterId = newLeader });
    }

    /// <summary>
    /// Compares two parties by content, including the member roster.
    /// </summary>
    /// <param name="other">The party to compare with.</param>
    /// <returns><see langword="true"/> when every durable field and the ordered roster are equal.</returns>
    /// <remarks>
    /// Record equality (<c>==</c>) compares <see cref="ImmutableArray{T}"/> values by reference, so it
    /// must never be used for dirty or skip-save checks. Use this method instead.
    /// </remarks>
    public bool ContentEquals(PartyRecord? other) =>
        other is not null
        && Id == other.Id
        && LeaderCharacterId == other.LeaderCharacterId
        && CreatedAt == other.CreatedAt
        && Version == other.Version
        && MemberCharacterIds.SequenceEqual(other.MemberCharacterIds);

    private static ImmutableArray<Guid> NormalizeMembers(
        ImmutableArray<Guid> value,
        Guid leaderCharacterId)
    {
        var members = value.IsDefault ? ImmutableArray<Guid>.Empty : value;
        if (members.IsEmpty)
        {
            throw new ArgumentException("A party must have at least its leader as a member.", nameof(MemberCharacterIds));
        }

        var seen = new HashSet<Guid>();
        foreach (var member in members)
        {
            if (member == Guid.Empty)
            {
                throw new ArgumentException("A party member identity must not be empty.", nameof(MemberCharacterIds));
            }

            if (!seen.Add(member))
            {
                throw new ArgumentException(
                    $"Character {member} appears more than once in the party.",
                    nameof(MemberCharacterIds));
            }
        }

        return seen.Contains(leaderCharacterId)
            ? members.OrderBy(member => member).ToImmutableArray()
            : throw new ArgumentException(
                "The party leader must be one of the party members.",
                nameof(MemberCharacterIds));
    }

    private static long ValidateVersion(long value) =>
        value < 0
            ? throw new ArgumentOutOfRangeException(nameof(Version), value, "The version must not be negative.")
            : value;
}
