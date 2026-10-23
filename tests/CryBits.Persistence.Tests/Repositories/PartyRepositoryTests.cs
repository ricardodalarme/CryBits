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

        var added = await repository.AddMemberAsync(TestData.PartyId, TestData.OtherCharacterId, TestContext.Current.CancellationToken);
        var lookup = await repository.GetByCharacterAsync(TestData.OtherCharacterId, TestContext.Current.CancellationToken);

        Assert.True(added.IsSuccess);
        Assert.Equal(2, added.Value.MemberCount);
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

        var added = await repository.AddMemberAsync(otherPartyId, TestData.OtherCharacterId, TestContext.Current.CancellationToken);

        Assert.True(added.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, added.Error.Code);
    }

    /// <summary>Adding a character twice returns duplicate.</summary>
    [Fact]
    public async Task Duplicate_member_add_returns_duplicate()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(members: [TestData.CharacterId, TestData.OtherCharacterId]), TestContext.Current.CancellationToken);

        var added = await repository.AddMemberAsync(TestData.PartyId, TestData.OtherCharacterId, TestContext.Current.CancellationToken);

        Assert.True(added.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, added.Error.Code);
    }

    /// <summary>An empty member or a missing party is rejected without throwing.</summary>
    [Fact]
    public async Task Invalid_member_and_missing_party_are_result_failures()
    {
        var repository = new InMemoryPartyRepository();
        await repository.CreateAsync(TestData.Party(), TestContext.Current.CancellationToken);

        var emptyMember = await repository.AddMemberAsync(TestData.PartyId, Guid.Empty, TestContext.Current.CancellationToken);
        var missingParty = await repository.AddMemberAsync(
            Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            TestData.OtherCharacterId, TestContext.Current.CancellationToken);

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
}
