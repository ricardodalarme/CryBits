using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Content revision history and the single-live invariant.
/// </summary>
public sealed class SqliteContentRevisionRepositoryTests
{
    [Fact]
    public async Task Get_And_List_RoundTripTheHistory()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var older = ProviderTestData.Revision(ProviderTestData.RevisionA, ContentRevisionStatus.Validated);
        var newer = ProviderTestData.Revision(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Published,
            TestData.Created.AddHours(1),
            parentId: ProviderTestData.RevisionA.Value);
        await database.SeedAsync(older);
        await database.SeedAsync(newer);

        await using var store = database.CreateStore();
        var byId = await store.ContentRevisions.GetAsync(ProviderTestData.RevisionA);
        Assert.True(byId.IsSuccess, Failure(byId));
        Assert.Equal(older, byId.Value);

        var all = await store.ContentRevisions.ListAsync(null);
        Assert.True(all.IsSuccess);
        Assert.Equal(
            [ProviderTestData.RevisionB.Value, ProviderTestData.RevisionA.Value],
            all.Value.Select(revision => revision.Id));

        var published = await store.ContentRevisions.ListAsync(ContentRevisionStatus.Published);
        Assert.True(published.IsSuccess);
        Assert.Single(published.Value);
        Assert.Equal(ProviderTestData.RevisionB.Value, published.Value[0].Id);
    }

    [Fact]
    public async Task List_RejectsAnUnknownStatusFilter()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.ContentRevisions.ListAsync("Bogus");

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Activate_PromotesTheTarget()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(ProviderTestData.RevisionA));

        await using var store = database.CreateStore();
        var result = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated);

        Assert.True(result.IsSuccess, Failure(result));
        Assert.True(result.Value.IsLive);
        Assert.Equal(TestData.Updated, result.Value.PromotedAt);
    }

    [Fact]
    public async Task Activate_ArchivesThePreviousLiveRevision()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Validated));
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Validated));

        await using var store = database.CreateStore();
        Assert.True((await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated)).IsSuccess);

        var second = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionB.Value,
            TestData.Updated.AddMinutes(1));
        Assert.True(second.IsSuccess, Failure(second));
        Assert.True(second.Value.IsLive);

        var all = await store.ContentRevisions.ListAsync(ContentRevisionStatus.Live);
        Assert.True(all.IsSuccess);
        Assert.Single(all.Value);
        Assert.Equal(ProviderTestData.RevisionB.Value, all.Value[0].Id);

        var previous = await store.ContentRevisions.GetAsync(ProviderTestData.RevisionA);
        Assert.True(previous.IsSuccess);
        Assert.Equal(ContentRevisionStatus.Archived, previous.Value.Status);
    }

    [Fact]
    public async Task Activate_IsIdempotentForTheLiveRevision()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Validated));

        await using var store = database.CreateStore();
        var first = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated);
        Assert.True(first.IsSuccess);

        var second = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated.AddMinutes(10));

        Assert.True(second.IsSuccess, Failure(second));
        Assert.Equal(first.Value, second.Value);
    }

    [Fact]
    public async Task Activate_RejectsADraft()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Draft));

        await using var store = database.CreateStore();
        var result = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Activate_MissingRevision_ReturnsNotFound()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        var result = await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task Promote_RejectsAnUnknownStatus()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(ProviderTestData.RevisionA));

        await using var store = database.CreateStore();
        var result = await store.ContentRevisions.PromoteAsync(
            ProviderTestData.RevisionA,
            "Bogus",
            TestData.Updated);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task Promote_RejectsDraftBecauseADraftCannotCarryAPromotion()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Archived));

        await using var store = database.CreateStore();
        var result = await store.ContentRevisions.PromoteAsync(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Draft,
            TestData.Updated);

        Assert.True(result.IsFailure);
        Assert.Equal(PersistenceErrors.InvalidState, result.Error.Code);
    }

    [Fact]
    public async Task PromoteToLive_ArchivesThePreviousLiveRevision()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Validated));
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Validated));

        await using var store = database.CreateStore();
        Assert.True((await store.ContentRevisions.ActivateAsync(
            ProviderTestData.RevisionA.Value,
            TestData.Updated)).IsSuccess);

        var promoted = await store.ContentRevisions.PromoteAsync(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Live,
            TestData.Updated.AddMinutes(1));
        Assert.True(promoted.IsSuccess, Failure(promoted));

        var live = await store.ContentRevisions.ListAsync(ContentRevisionStatus.Live);
        Assert.Single(live.Value);
        Assert.Equal(ProviderTestData.RevisionB.Value, live.Value[0].Id);

        var archived = await store.ContentRevisions.GetAsync(ProviderTestData.RevisionA);
        Assert.Equal(ContentRevisionStatus.Archived, archived.Value.Status);
    }

    [Fact]
    public async Task PromoteToLive_InAnAmbientTransaction_RollsBackTheArchiveWhenTheTargetUpdateFails()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Live));
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Validated));

        // Fail the target's promotion after the previous live revision has been archived.
        await database.ExecuteSqlAsync(
            """
            CREATE TRIGGER fail_promotion
            BEFORE UPDATE ON content_revisions
            WHEN NEW."Status" = 'Live'
            BEGIN
                SELECT RAISE(ABORT, 'forced promotion failure');
            END;
            """);

        await using var store = database.CreateStore();
        var transaction = await store.UnitOfWork.BeginTransactionAsync();
        Assert.True(transaction.IsSuccess, "The ambient transaction should open.");

        var result = await store.ContentRevisions.PromoteAsync(
            ProviderTestData.RevisionB,
            ContentRevisionStatus.Live,
            TestData.Updated.AddMinutes(1));

        Assert.True(result.IsFailure);
        Assert.True((await transaction.Value.CommitAsync()).IsSuccess);
        await transaction.Value.DisposeAsync();

        var previous = await store.ContentRevisions.GetAsync(ProviderTestData.RevisionA);
        Assert.True(previous.IsSuccess, Failure(previous));
        Assert.Equal(ContentRevisionStatus.Live, previous.Value.Status);

        var target = await store.ContentRevisions.GetAsync(ProviderTestData.RevisionB);
        Assert.True(target.IsSuccess, Failure(target));
        Assert.Equal(ContentRevisionStatus.Validated, target.Value.Status);
    }

    [Fact]
    public async Task TwoLiveRows_AreRejectedByTheIndex()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await database.SeedAsync(ProviderTestData.Revision(
            ProviderTestData.RevisionA,
            ContentRevisionStatus.Live));

        await using var context = database.CreateContext();
        context.ContentRevisions.Add(new ContentRevisionEntity
        {
            Id = ProviderTestData.RevisionB.Value,
            Status = ContentRevisionStatus.Live,
            SchemaHash = ProviderTestData.SchemaHash.ToHex(),
            ManifestHash = ProviderTestData.ManifestHash.ToHex(),
            BundleUri = "store://content/second",
            CreatedBy = TestData.AccountId,
            CreatedAt = TestData.Created.AddHours(1),
            PromotedAt = TestData.Created.AddHours(1),
        });

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private static string? Failure<T>(CryBits.Core.Results.Result<T> result) =>
        result.IsFailure ? result.Error.Message : null;
}
