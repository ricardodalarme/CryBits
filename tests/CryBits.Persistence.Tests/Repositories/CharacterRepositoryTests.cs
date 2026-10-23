using CryBits.Persistence.Models;
using CryBits.Persistence.Tests.Repositories.Fakes;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies the character repository contract through an in-memory fake.</summary>
public sealed class CharacterRepositoryTests
{
    /// <summary>The state document round-trips without losing versioned data.</summary>
    [Fact]
    public async Task State_round_trips_through_the_repository()
    {
        var repository = new InMemoryCharacterRepository();
        var state = TestData.State(partyId: TestData.PartyId);
        var character = TestData.Character(state);

        var created = await repository.CreateAsync(character, TestContext.Current.CancellationToken);
        var loaded = await repository.GetAsync(character.Id, TestContext.Current.CancellationToken);

        Assert.True(created.IsSuccess);
        Assert.True(loaded.IsSuccess);
        var stored = loaded.Value;
        Assert.Equal(TestData.CharacterId, stored.Id);
        Assert.Equal(TestData.AccountId, stored.AccountId);
        Assert.Equal("aria", stored.NameNormalized);
        Assert.Equal("Aria", stored.NameDisplay);
        Assert.Equal(0, stored.Version);
        Assert.Equal(CharacterState.CurrentSchemaVersion, stored.State.SchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, stored.StateSchemaVersion);
        Assert.Equal(state.Level, stored.State.Level);
        Assert.Equal(state.Experience, stored.State.Experience);
        Assert.Equal(state.Tile, stored.State.Tile);
        Assert.Equal(state.World, stored.State.World);
        Assert.Equal(state.Facing, stored.State.Facing);
        Assert.Equal(state.Vitals, stored.State.Vitals);
        Assert.Equal(state.AllocatedStats, stored.State.AllocatedStats);
        Assert.Equal(state.PartyId, stored.State.PartyId);
        Assert.Equal(state.PlayedTicks, stored.State.PlayedTicks);
        Assert.Equal<InventorySlotState>(state.Inventory, stored.State.Inventory);
        Assert.Equal<EquipmentSlotState>(state.Equipment, stored.State.Equipment);
        Assert.Equal<HotbarSlotState>(state.Hotbar, stored.State.Hotbar);
        Assert.Equal(TestData.Revision, stored.ContentRevision);
    }

    /// <summary>An update stores version + 1 and keeps the document schema version.</summary>
    [Fact]
    public async Task Update_increments_version_and_preserves_schema_version()
    {
        var repository = new InMemoryCharacterRepository();
        var character = TestData.Character();
        await repository.CreateAsync(character, TestContext.Current.CancellationToken);

        var nextState = character.State with { Level = 6 };
        var updated = await repository.UpdateAsync(
            character.WithState(nextState, TestData.Revision, TestData.Updated, TestData.Updated),
            0, TestContext.Current.CancellationToken);

        Assert.True(updated.IsSuccess);
        Assert.Equal(1, updated.Value.Version);
        Assert.Equal(6, updated.Value.State.Level);
        Assert.Equal(CharacterState.CurrentSchemaVersion, updated.Value.StateSchemaVersion);
        Assert.Equal(CharacterState.CurrentSchemaVersion, updated.Value.State.SchemaVersion);
        Assert.Equal(TestData.Updated, updated.Value.LastSeenAt);

        var reloaded = await repository.GetAsync(character.Id, TestContext.Current.CancellationToken);
        Assert.Equal(1, reloaded.Value.Version);
        Assert.Equal(CharacterState.CurrentSchemaVersion, reloaded.Value.StateSchemaVersion);
    }

    /// <summary>A stale version returns a conflict and never overwrites the newer state.</summary>
    [Fact]
    public async Task Stale_update_returns_conflict_and_does_not_overwrite()
    {
        var repository = new InMemoryCharacterRepository();
        var character = TestData.Character();
        await repository.CreateAsync(character, TestContext.Current.CancellationToken);

        var accepted = await repository.UpdateAsync(
            character.WithState(character.State with { Level = 6 }, TestData.Revision, TestData.Updated, null),
            0, TestContext.Current.CancellationToken);
        Assert.Equal(1, accepted.Value.Version);

        var stale = await repository.UpdateAsync(
            character.WithState(character.State with { Level = 99 }, TestData.Revision, TestData.Updated, null),
            0, TestContext.Current.CancellationToken);

        Assert.True(stale.IsFailure);
        Assert.Equal(PersistenceErrors.Conflict, stale.Error.Code);

        var stored = await repository.GetAsync(character.Id, TestContext.Current.CancellationToken);
        Assert.Equal(1, stored.Value.Version);
        Assert.Equal(6, stored.Value.State.Level);
    }

    /// <summary>A normalized character name is unique across all characters.</summary>
    [Fact]
    public async Task Duplicate_normalized_name_returns_duplicate()
    {
        var repository = new InMemoryCharacterRepository();
        await repository.CreateAsync(TestData.Character(), TestContext.Current.CancellationToken);

        var duplicate = await repository.CreateAsync(
            TestData.Character(
                id: TestData.OtherCharacterId,
                accountId: TestData.OtherAccountId,
                nameNormalized: "aria",
                nameDisplay: "Aria II"), TestContext.Current.CancellationToken);

        Assert.True(duplicate.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
    }

    /// <summary>Renaming a character onto another character's name is a duplicate.</summary>
    [Fact]
    public async Task Renaming_onto_a_taken_name_returns_duplicate()
    {
        var repository = new InMemoryCharacterRepository();
        var first = TestData.Character();
        var second = TestData.Character(
            id: TestData.OtherCharacterId,
            nameNormalized: "bran",
            nameDisplay: "Bran");
        await repository.CreateAsync(first, TestContext.Current.CancellationToken);
        await repository.CreateAsync(second, TestContext.Current.CancellationToken);

        var renamed = await repository.UpdateAsync(
            second.WithState(
                second.State with { DisplayName = first.NameDisplay },
                TestData.Revision,
                TestData.Updated,
                null) with
            {
                NameNormalized = first.NameNormalized,
            },
            second.Version, TestContext.Current.CancellationToken);

        Assert.True(renamed.IsFailure);
        Assert.Equal(PersistenceErrors.Duplicate, renamed.Error.Code);
        Assert.Equal("bran", (await repository.GetAsync(TestData.OtherCharacterId, TestContext.Current.CancellationToken)).Value.NameNormalized);
    }

    /// <summary>Missing characters report not-found for read, update, and delete.</summary>
    [Fact]
    public async Task Missing_character_reports_not_found()
    {
        var repository = new InMemoryCharacterRepository();
        var missingId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

        var get = await repository.GetAsync(missingId, TestContext.Current.CancellationToken);
        Assert.Equal(PersistenceErrors.NotFound, get.Error.Code);

        var update = await repository.UpdateAsync(TestData.Character(id: missingId), 0, TestContext.Current.CancellationToken);
        Assert.Equal(PersistenceErrors.NotFound, update.Error.Code);

        var delete = await repository.DeleteAsync(missingId, TestContext.Current.CancellationToken);
        Assert.Equal(PersistenceErrors.NotFound, delete.Error.Code);
    }

    /// <summary>Listing by account only returns the owned characters, ordered by normalized name.</summary>
    [Fact]
    public async Task List_by_account_filters_and_orders()
    {
        var repository = new InMemoryCharacterRepository();
        await repository.CreateAsync(TestData.Character(id: TestData.CharacterId, nameNormalized: "zara", nameDisplay: "Zara"), TestContext.Current.CancellationToken);
        await repository.CreateAsync(TestData.Character(id: TestData.OtherCharacterId, nameNormalized: "aria", nameDisplay: "Aria"), TestContext.Current.CancellationToken);
        await repository.CreateAsync(
            TestData.Character(
                id: TestData.ThirdCharacterId,
                accountId: TestData.OtherAccountId,
                nameNormalized: "bran",
                nameDisplay: "Bran"), TestContext.Current.CancellationToken);

        var listed = await repository.ListByAccountAsync(TestData.AccountId, TestContext.Current.CancellationToken);

        Assert.True(listed.IsSuccess);
        Assert.Equal(2, listed.Value.Length);
        Assert.Equal("aria", listed.Value[0].NameNormalized);
        Assert.Equal("zara", listed.Value[1].NameNormalized);

        var empty = await repository.ListByAccountAsync(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), TestContext.Current.CancellationToken);
        Assert.True(empty.IsSuccess);
        Assert.Empty(empty.Value);
    }

    /// <summary>Deleting a character frees its name and makes a repeated delete not-found.</summary>
    [Fact]
    public async Task Delete_removes_the_character()
    {
        var repository = new InMemoryCharacterRepository();
        await repository.CreateAsync(TestData.Character(), TestContext.Current.CancellationToken);

        var deleted = await repository.DeleteAsync(TestData.CharacterId, TestContext.Current.CancellationToken);
        Assert.True(deleted.IsSuccess);

        Assert.Equal(PersistenceErrors.NotFound, (await repository.GetAsync(TestData.CharacterId, TestContext.Current.CancellationToken)).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await repository.DeleteAsync(TestData.CharacterId, TestContext.Current.CancellationToken)).Error.Code);

        var reuse = await repository.CreateAsync(
            TestData.Character(id: TestData.OtherCharacterId, nameDisplay: "Aria Again"), TestContext.Current.CancellationToken);
        Assert.True(reuse.IsSuccess);
    }

    /// <summary>The repository owns the version increment; a mismatched record version is rejected.</summary>
    [Fact]
    public async Task Inconsistent_or_negative_version_is_invalid_state()
    {
        var repository = new InMemoryCharacterRepository();
        var character = TestData.Character();
        await repository.CreateAsync(character, TestContext.Current.CancellationToken);

        var inconsistent = await repository.UpdateAsync(character with { Version = 1 }, 0, TestContext.Current.CancellationToken);
        var negative = await repository.UpdateAsync(character, -1, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.InvalidState, inconsistent.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, negative.Error.Code);
        Assert.Equal(0, (await repository.GetAsync(TestData.CharacterId, TestContext.Current.CancellationToken)).Value.Version);
    }

    /// <summary>The stored record is the only source of the next version.</summary>
    [Fact]
    public async Task Repeated_updates_advance_the_repository_version()
    {
        var repository = new InMemoryCharacterRepository();
        var character = TestData.Character();
        await repository.CreateAsync(character, TestContext.Current.CancellationToken);

        for (var expected = 0; expected < 3; expected++)
        {
            var next = character.WithState(
                character.State with { Level = character.State.Level + 1 },
                TestData.Revision,
                TestData.Updated,
                null);
            var updated = await repository.UpdateAsync(next, expected, TestContext.Current.CancellationToken);

            Assert.True(updated.IsSuccess);
            Assert.Equal(expected + 1, updated.Value.Version);
            character = updated.Value;
        }
    }

    /// <summary>A pre-cancelled token cancels every character operation before any storage work.</summary>
    [Fact]
    public async Task Cancelled_token_is_observed_on_every_member()
    {
        var repository = new InMemoryCharacterRepository();
        var token = new CancellationToken(canceled: true);
        var character = TestData.Character();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.GetAsync(character.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.ListByAccountAsync(TestData.AccountId, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.CreateAsync(character, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.UpdateAsync(character, 0, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repository.DeleteAsync(character.Id, token));
    }
}
