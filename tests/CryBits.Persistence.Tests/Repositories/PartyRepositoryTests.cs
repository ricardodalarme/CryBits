using CryBits.Persistence.Models;
using CryBits.Persistence.Tests.Repositories.Fakes;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies durable party membership and the one-party-per-character rule.</summary>
public sealed class PartyRepositoryTests
{
    /// <summary>Every member can resolve the party after creation.</summary>
    [Fact]
    public async Task Created_party_is_reachable_from_every_member()
    {
        var repository = new InMemoryPartyRepository();
        var party = TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]);

        var created = await repository.CreateAsync(party, TestContext.Current.CancellationToken);
        var byLeader = await repository.GetByCharacterAsync(TestData.CharacterId, TestContext.Current.CancellationToken);
        var byMember = await repository.GetByCharacterAsync(TestData.OtherCharacterId, TestContext.Current.CancellationToken);

        Assert.True(created.IsSuccess);
        Assert.Equal(party, byLeader.Value);
        Assert.Equal(party, byMember.Value);
        Assert.Single(party.MemberCharacterIds.Where(party.IsLeader));
    }

    /// <summary>A character can belong to only one party.</summary>
    [Fact]
    public async Task One_party_per_character_is_enforced()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);

        var second = await repository.CreateAsync(
            TestData.Party(
                id: Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
                leader: TestData.OtherCharacterId,
                members: [TestData.OtherCharacterId, TestData.ThirdCharacterId]), TestContext.Current.CancellationToken);

        Assert.True(second.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, second.Error.Code);
    }

    /// <summary>Adding a member updates the party and registers the character's single party.</summary>
    [Fact]
    public async Task Add_member_updates_membership()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(), TestContext.Current.CancellationToken);

        var added = await repository.AddMemberAsync(
            TestData.PartyId, TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);
        var lookup = await repository.GetByCharacterAsync(TestData.OtherCharacterId, TestContext.Current.CancellationToken);

        Assert.True(added.IsSuccess);
        Assert.Equal(2, added.Value.MemberCount);
        Assert.Equal(1, added.Value.Version);
        Assert.Equal(TestData.PartyId, lookup.Value.Id);
    }

    /// <summary>Adding a character that already has a party returns duplicate.</summary>
    [Fact]
    public async Task Add_member_for_a_character_in_another_party_returns_duplicate()
    {
        var repository = new InMemoryPartyRepository();
        var otherPartyId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);
        await repository.CreateAsync(
            TestData.Party(id: otherPartyId, leader: TestData.ThirdCharacterId, members: [TestData.ThirdCharacterId]), TestContext.Current.CancellationToken);

        var added = await repository.AddMemberAsync(
            otherPartyId, TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);

        Assert.True(added.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, added.Error.Code);
    }

    /// <summary>Adding a character twice returns duplicate.</summary>
    [Fact]
    public async Task Duplicate_member_add_returns_duplicate()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);

        var added = await repository.AddMemberAsync(
            TestData.PartyId, TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);

        Assert.True(added.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, added.Error.Code);
    }

    /// <summary>An empty member or a missing party is rejected without throwing.</summary>
    [Fact]
    public async Task Invalid_member_and_missing_party_are_result_failures()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(), TestContext.Current.CancellationToken);

        var emptyMember = await repository.AddMemberAsync(
            TestData.PartyId, Guid.Empty, 0, TestContext.Current.CancellationToken);
        var missingParty = await repository.AddMemberAsync(
            Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.InvalidState, emptyMember.Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, missingParty.Error.Code);
    }

    /// <summary>The leader cannot be removed; a regular member can.</summary>
    [Fact]
    public async Task Remove_member_respects_the_leader_invariant()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);

        var leaderRemoval = await repository.RemoveMemberAsync(TestData.PartyId, TestData.CharacterId, TestContext.Current.CancellationToken);
        Assert.True(leaderRemoval.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, leaderRemoval.Error.Code);

        var removed = await repository.RemoveMemberAsync(TestData.PartyId, TestData.OtherCharacterId, TestContext.Current.CancellationToken);
        Assert.True(removed.IsSuccess);
        Assert.Single(removed.Value.MemberCharacterIds);
        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetByCharacterAsync(TestData.OtherCharacterId, TestContext.Current.CancellationToken)).Error.Code);

        var absent = await repository.RemoveMemberAsync(TestData.PartyId, TestData.ThirdCharacterId, TestContext.Current.CancellationToken);
        Assert.Equal(PersistenceErrors.NotFound, absent.Error.Code);
    }

    /// <summary>Deleting a party frees every member and reports not-found afterwards.</summary>
    [Fact]
    public async Task Delete_frees_membership()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);

        var deleted = await repository.DeleteAsync(TestData.PartyId, TestContext.Current.CancellationToken);
        Assert.True(deleted.IsSuccess);

        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetByCharacterAsync(TestData.CharacterId, TestContext.Current.CancellationToken)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await repository.DeleteAsync(TestData.PartyId, TestContext.Current.CancellationToken)).Error.Code);
    }

    /// <summary>Two concurrent joins at the same version accept exactly one member.</summary>
    [Fact]
    public async Task Concurrent_joins_accept_only_one_member()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(), TestContext.Current.CancellationToken);

        var first = repository.AddMemberAsync(
            TestData.PartyId, TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);
        var second = repository.AddMemberAsync(
            TestData.PartyId, TestData.ThirdCharacterId, 0, TestContext.Current.CancellationToken);
        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result.IsSuccess);
        Assert.Single(results, result => result.IsFailure && result.Error.Code == PersistenceErrors.Conflict);

        var stored = await repository.GetByCharacterAsync(TestData.CharacterId, TestContext.Current.CancellationToken);
        Assert.Equal(2, stored.Value.MemberCount);
        Assert.Equal(1, stored.Value.Version);
    }

    /// <summary>A stale expected version is a conflict and does not add the member.</summary>
    [Fact]
    public async Task Stale_join_returns_conflict_and_does_not_add()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(), TestContext.Current.CancellationToken);
        await repository.AddMemberAsync(
            TestData.PartyId, TestData.OtherCharacterId, 0, TestContext.Current.CancellationToken);

        var stale = await repository.AddMemberAsync(
            TestData.PartyId, TestData.ThirdCharacterId, 0, TestContext.Current.CancellationToken);
        var negative = await repository.AddMemberAsync(
            TestData.PartyId, TestData.ThirdCharacterId, -1, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.Conflict, stale.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, negative.Error.Code);
        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetByCharacterAsync(TestData.ThirdCharacterId, TestContext.Current.CancellationToken)).Error.Code);
    }

    /// <summary>The roster round-trips in the deterministic order defined by the record.</summary>
    [Fact]
    public async Task Roster_round_trips_in_deterministic_order()
    {
        var repository = new InMemoryPartyRepository();
        var party = TestData.Party(
            members: [TestData.ThirdCharacterId, TestData.CharacterId, TestData.OtherCharacterId]);

        await repository.CreateAsync(party, TestContext.Current.CancellationToken);
        var loaded = await repository.GetByCharacterAsync(TestData.CharacterId, TestContext.Current.CancellationToken);

        Assert.Equal(party.MemberCharacterIds, loaded.Value.MemberCharacterIds);
        Assert.Equal(
            loaded.Value.MemberCharacterIds.OrderBy(member => member),
            loaded.Value.MemberCharacterIds);
    }

    /// <summary>A collision on a later member stores no party and no partial membership.</summary>
    [Fact]
    public async Task Create_collision_on_a_later_member_leaves_no_partial_party()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(
            TestData.Party(
                id: Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
                leader: TestData.OtherCharacterId,
                members: [TestData.OtherCharacterId]),
            TestContext.Current.CancellationToken);

        var collided = await repository.CreateAsync(
            TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]),
            TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.Duplicate, collided.Error.Code);
        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetByCharacterAsync(TestData.CharacterId, TestContext.Current.CancellationToken)).Error.Code);
        Assert.Equal(
            PersistenceErrors.NotFound,
            (await repository.GetByCharacterAsync(TestData.PartyId, TestContext.Current.CancellationToken)).Error.Code);
    }

    /// <summary>A pre-cancelled token cancels every party operation.</summary>
    [Fact]
    public async Task Cancelled_token_is_observed_on_every_member()
    {
        var repository = new InMemoryPartyRepository();
        var token = new CancellationToken(canceled: true);
        var party = TestData.Party();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.GetByCharacterAsync(TestData.CharacterId, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.CreateAsync(party, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.AddMemberAsync(TestData.PartyId, TestData.OtherCharacterId, 0, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.RemoveMemberAsync(TestData.PartyId, TestData.OtherCharacterId, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.DeleteAsync(TestData.PartyId, token));
    }
}
