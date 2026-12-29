using CryBits.Persistence.Records;
using CryBits.Persistence.Tests.Models;
using CryBits.Persistence.Tests.Repositories.Fakes;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies content revision lookup, filtering, and promotion.</summary>
public sealed class ContentRevisionRepositoryTests
{
    /// <summary>A seeded revision is readable by its typed identity.</summary>
    [Fact]
    public async Task Get_returns_the_seeded_revision()
    {
        var repository = new InMemoryContentRevisionRepository();
        var revision = TestData.RevisionRecord();
        repository.Seed(revision);

        var found = await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken);
        var missing = await repository.GetAsync(
            new Core.Ids.ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd")),
            TestContext.Current.CancellationToken
        );

        Assert.True(found.IsSuccess);
        Assert.Equal(revision, found.Value);
        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);
    }

    /// <summary>Listing optionally filters by status and rejects unknown filters.</summary>
    [Fact]
    public async Task List_filters_by_status()
    {
        var repository = new InMemoryContentRevisionRepository();
        var draft = TestData.RevisionRecord();
        var live = TestData.RevisionRecord(
            id: Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            status: ContentRevisionStatus.Live,
            promotedAt: TestData.Updated
        );
        repository.Seed(draft);
        repository.Seed(live);

        var all = await repository.ListAsync(null, TestContext.Current.CancellationToken);
        var liveOnly = await repository.ListAsync(ContentRevisionStatus.Live, TestContext.Current.CancellationToken);
        var unknown = await repository.ListAsync("Unknown", TestContext.Current.CancellationToken);

        Assert.Equal(2, all.Value.Length);
        Assert.Single(liveOnly.Value);
        Assert.Equal(live.Id, liveOnly.Value[0].Id);
        Assert.Equal(PersistenceErrors.InvalidState, unknown.Error.Code);
    }

    /// <summary>Promotion stores the new status and timestamp.</summary>
    [Fact]
    public async Task Promote_updates_status_and_timestamp()
    {
        var repository = new InMemoryContentRevisionRepository();
        repository.Seed(TestData.RevisionRecord());

        var promoted = await repository.PromoteAsync(
            TestData.Revision,
            ContentRevisionStatus.Live,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );

        Assert.True(promoted.IsSuccess);
        Assert.Equal(ContentRevisionStatus.Live, promoted.Value.Status);
        Assert.Equal(TestData.Updated, promoted.Value.PromotedAt);
        Assert.True(promoted.Value.IsLive);
        Assert.Equal(
            ContentRevisionStatus.Live,
            (await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken)).Value.Status
        );
    }

    /// <summary>Promoting a missing revision or an unknown status is a result failure.</summary>
    [Fact]
    public async Task Promote_failures_are_coded()
    {
        var repository = new InMemoryContentRevisionRepository();
        repository.Seed(TestData.RevisionRecord());
        var missing = new Core.Ids.ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));

        var missingRevision = await repository.PromoteAsync(
            missing,
            ContentRevisionStatus.Live,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var unknownStatus = await repository.PromoteAsync(
            TestData.Revision,
            "unknown",
            TestData.Updated,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(PersistenceErrors.NotFound, missingRevision.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, unknownStatus.Error.Code);
        Assert.Equal(
            ContentRevisionStatus.Draft,
            (await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken)).Value.Status
        );
    }

    /// <summary>Activation archives the previous live revision and promotes the new one atomically.</summary>
    [Fact]
    public async Task Activate_archives_the_old_live_revision()
    {
        var repository = new InMemoryContentRevisionRepository();
        var oldLive = TestData.RevisionRecord(status: ContentRevisionStatus.Live, promotedAt: TestData.Created);
        var nextId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var next = TestData.RevisionRecord(
            id: nextId,
            status: ContentRevisionStatus.Published,
            promotedAt: TestData.Created
        );
        repository.Seed(oldLive);
        repository.Seed(next);

        var activated = await repository.ActivateAsync(nextId, TestData.Updated, TestContext.Current.CancellationToken);
        var oldAfter = await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken);
        var live = await repository.ListAsync(ContentRevisionStatus.Live, TestContext.Current.CancellationToken);

        Assert.True(activated.IsSuccess);
        Assert.Equal(nextId, activated.Value.Id);
        Assert.Equal(ContentRevisionStatus.Live, activated.Value.Status);
        Assert.Equal(TestData.Updated, activated.Value.PromotedAt);
        Assert.Equal(ContentRevisionStatus.Archived, oldAfter.Value.Status);
        Assert.Single(live.Value);
        Assert.Equal(nextId, live.Value[0].Id);
    }

    /// <summary>Activating the current live revision is idempotent and never creates a second live row.</summary>
    [Fact]
    public async Task Activate_is_idempotent_for_the_live_revision()
    {
        var repository = new InMemoryContentRevisionRepository();
        var live = TestData.RevisionRecord(status: ContentRevisionStatus.Live, promotedAt: TestData.Created);
        repository.Seed(live);

        var activated = await repository.ActivateAsync(
            live.Id,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var allLive = await repository.ListAsync(ContentRevisionStatus.Live, TestContext.Current.CancellationToken);

        Assert.Same(live, activated.Value);
        Assert.Single(allLive.Value);
        Assert.Equal(TestData.Created, activated.Value.PromotedAt);
    }

    /// <summary>Promotion to live applies the same single-live rule, and draft promotion is rejected.</summary>
    [Fact]
    public async Task Promote_live_never_exposes_two_live_revisions()
    {
        var repository = new InMemoryContentRevisionRepository();
        var oldLive = TestData.RevisionRecord(status: ContentRevisionStatus.Live, promotedAt: TestData.Created);
        var nextId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        repository.Seed(oldLive);
        repository.Seed(TestData.RevisionRecord(id: nextId, status: ContentRevisionStatus.Published));

        var promoted = await repository.PromoteAsync(
            new Core.Ids.ContentRevision(nextId),
            ContentRevisionStatus.Live,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var live = await repository.ListAsync(ContentRevisionStatus.Live, TestContext.Current.CancellationToken);
        var draftPromotion = await repository.PromoteAsync(
            TestData.Revision,
            ContentRevisionStatus.Draft,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );

        Assert.True(promoted.IsSuccess);
        Assert.Single(live.Value);
        Assert.Equal(nextId, live.Value[0].Id);
        Assert.Equal(PersistenceErrors.InvalidState, draftPromotion.Error.Code);
    }

    /// <summary>Listing is ordered newest first with an identity tiebreak.</summary>
    [Fact]
    public async Task List_is_ordered_deterministically()
    {
        var repository = new InMemoryContentRevisionRepository();
        var lowId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var highId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        repository.Seed(TestData.RevisionRecord(id: highId));
        repository.Seed(TestData.RevisionRecord(id: lowId));
        repository.Seed(
            TestData.RevisionRecord(
                id: TestData.Revision.Value,
                status: ContentRevisionStatus.Published,
                promotedAt: TestData.Updated
            )
        );

        var listed = await repository.ListAsync(null, TestContext.Current.CancellationToken);

        Assert.Equal(3, listed.Value.Length);
        Assert.Equal(TestData.Revision.Value, listed.Value[0].Id);
        Assert.Equal(lowId, listed.Value[1].Id);
        Assert.Equal(highId, listed.Value[2].Id);
    }

    /// <summary>A missing revision and a cancelled token are result/exception failures.</summary>
    [Fact]
    public async Task Activate_missing_revision_and_cancellation_are_reported()
    {
        var repository = new InMemoryContentRevisionRepository();
        var missingId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var token = new CancellationToken(canceled: true);

        var missing = await repository.ActivateAsync(
            missingId,
            TestData.Updated,
            TestContext.Current.CancellationToken
        );
        var cancelledGet = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.GetAsync(TestData.Revision, token)
        );
        var cancelledActivate = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.ActivateAsync(TestData.Revision.Value, TestData.Updated, token)
        );
        var cancelledList = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.ListAsync(null, token)
        );
        var cancelledPromote = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            repository.PromoteAsync(TestData.Revision, ContentRevisionStatus.Published, TestData.Updated, token)
        );

        Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);
        Assert.IsType<OperationCanceledException>(cancelledGet);
        Assert.IsType<OperationCanceledException>(cancelledActivate);
        Assert.IsType<OperationCanceledException>(cancelledList);
        Assert.IsType<OperationCanceledException>(cancelledPromote);
    }
}
