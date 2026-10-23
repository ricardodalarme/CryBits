using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies party membership invariants and change semantics.</summary>
public sealed class PartyRecordTests
{
    /// <summary>Construction preserves membership and exposes the single leader.</summary>
    [Fact]
    public void Construction_preserves_membership()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        Assert.Equal(TestData.PartyId, party.Id);
        Assert.Equal(TestData.CharacterId, party.LeaderCharacterId);
        Assert.Equal(2, party.MemberCount);
        Assert.True(party.IsLeader(TestData.CharacterId));
        Assert.True(party.IsMember(TestData.OtherCharacterId));
        Assert.False(party.IsLeader(TestData.OtherCharacterId));
        Assert.False(party.IsMember(TestData.ThirdCharacterId));
        Assert.Equal(TestData.Created, party.CreatedAt);
    }

    /// <summary>A party always has exactly one leader, which is a member.</summary>
    [Fact]
    public void Leader_is_a_single_member()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var leaders = party.MemberCharacterIds.Where(party.IsLeader).ToArray();
        Assert.Single(leaders);
        Assert.Equal(party.LeaderCharacterId, leaders[0]);
    }

    /// <summary>Membership is unique, non-empty, and always contains the leader.</summary>
    [Fact]
    public void Membership_invariants_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => TestData.Party(members: []));
        Assert.Throws<ArgumentException>(() =>
            TestData.Party(members: [TestData.CharacterId, TestData.CharacterId]));
        Assert.Throws<ArgumentException>(() => TestData.Party(members: [TestData.OtherCharacterId]));
        Assert.Throws<ArgumentException>(() => TestData.Party(members: [Guid.Empty]));
        Assert.Throws<ArgumentException>(() => TestData.Party(leader: Guid.Empty));
        Assert.Throws<ArgumentException>(() => TestData.Party(id: Guid.Empty));
    }

    /// <summary>Adding an existing member is a duplicate failure and leaves the party unchanged.</summary>
    [Fact]
    public void Duplicate_member_is_a_duplicate_failure()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var result = party.AddMember(TestData.OtherCharacterId);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, result.Error.Code);
        Assert.Equal(2, party.MemberCount);
    }

    /// <summary>Adding a new member returns a new party without mutating the original.</summary>
    [Fact]
    public void Add_member_returns_a_new_party()
    {
        var party = TestData.Party();

        var result = party.AddMember(TestData.OtherCharacterId);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.MemberCount);
        Assert.True(result.Value.IsMember(TestData.OtherCharacterId));
        Assert.Single(party.MemberCharacterIds);
        Assert.NotSame(party, result.Value);
    }

    /// <summary>An empty character identity is an invalid membership request.</summary>
    [Fact]
    public void Add_empty_member_is_invalid_state()
    {
        var result = TestData.Party().AddMember(Guid.Empty);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    /// <summary>The leader cannot be removed while the party exists.</summary>
    [Fact]
    public void Removing_the_leader_is_invalid_state()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var result = party.RemoveMember(TestData.CharacterId);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
        Assert.Equal(2, party.MemberCount);
    }

    /// <summary>Removing a non-member is a not-found failure; removing a member succeeds.</summary>
    [Fact]
    public void Removing_members_respects_membership()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var absent = party.RemoveMember(TestData.ThirdCharacterId);
        Assert.True(absent.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, absent.Error.Code);

        var removed = party.RemoveMember(TestData.OtherCharacterId);
        Assert.True(removed.IsSuccess);
        Assert.Equal(1, removed.Value.MemberCount);
        Assert.True(removed.Value.IsLeader(TestData.CharacterId));
        Assert.Equal(2, party.MemberCount);
    }

    /// <summary>A with expression cannot install a leader who is not a member.</summary>
    [Fact]
    public void Leader_must_remain_a_member_through_with()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        Assert.Throws<ArgumentException>(() => party with { LeaderCharacterId = TestData.ThirdCharacterId });
        Assert.Throws<ArgumentException>(() => party with { MemberCharacterIds = [TestData.OtherCharacterId] });
        Assert.Equal(TestData.CharacterId, party.LeaderCharacterId);
    }

    /// <summary>Leadership changes go through TransferLeadership and only accept members.</summary>
    [Fact]
    public void Transfer_leadership_requires_a_member()
    {
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var nonMember = party.TransferLeadership(TestData.ThirdCharacterId);
        var empty = party.TransferLeadership(Guid.Empty);
        var transferred = party.TransferLeadership(TestData.OtherCharacterId);
        var repeated = transferred.Value.TransferLeadership(TestData.OtherCharacterId);

        Assert.Equal(PersistenceErrors.InvalidState, nonMember.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, empty.Error.Code);
        Assert.True(transferred.IsSuccess);
        Assert.True(transferred.Value.IsLeader(TestData.OtherCharacterId));
        Assert.Equal(TestData.CharacterId, party.LeaderCharacterId);
        Assert.Equal(0, transferred.Value.Version);
        Assert.Same(transferred.Value, repeated.Value);
    }

    /// <summary>The roster is normalized to a deterministic order and round-trips by content.</summary>
    [Fact]
    public void Roster_order_is_deterministic_and_structural_comparison_is_content_based()
    {
        var ascending = TestData.Party(
            members: [TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId]);
        var descending = TestData.Party(
            members: [TestData.ThirdCharacterId, TestData.OtherCharacterId, TestData.CharacterId]);

        Assert.Equal(ascending.MemberCharacterIds, descending.MemberCharacterIds);
        Assert.Equal(
            ascending.MemberCharacterIds.OrderBy(member => member),
            ascending.MemberCharacterIds);
        Assert.NotEqual(ascending, TestData.Party(
            members: [TestData.CharacterId, TestData.OtherCharacterId, TestData.ThirdCharacterId]));
        Assert.True(ascending.ContentEquals(TestData.Party(
            members: [TestData.ThirdCharacterId, TestData.OtherCharacterId, TestData.CharacterId])));
    }

    /// <summary>Adding a member preserves the normalized roster order.</summary>
    [Fact]
    public void Added_members_keep_the_roster_ordered()
    {
        var party = TestData.Party();
        var withOther = party.AddMember(TestData.OtherCharacterId).Value;
        var withThird = withOther.AddMember(TestData.ThirdCharacterId).Value;

        Assert.Equal(
            withThird.MemberCharacterIds.OrderBy(member => member),
            withThird.MemberCharacterIds);
        Assert.Equal(0, withThird.Version);
    }

    /// <summary>The version token cannot be negative.</summary>
    [Fact]
    public void Negative_version_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Party(version: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TestData.Party() with { Version = -1 });
    }
}
