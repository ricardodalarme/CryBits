using CryBits.Persistence.Models;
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
            new CryBits.Core.Ids.ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd")), TestContext.Current.CancellationToken);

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
            promotedAt: TestData.Updated);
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
            TestData.Updated, TestContext.Current.CancellationToken);

        Assert.True(promoted.IsSuccess);
        Assert.Equal(ContentRevisionStatus.Live, promoted.Value.Status);
        Assert.Equal(TestData.Updated, promoted.Value.PromotedAt);
        Assert.True(promoted.Value.IsLive);
        Assert.Equal(ContentRevisionStatus.Live, (await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken)).Value.Status);
    }

    /// <summary>Promoting a missing revision or an unknown status is a result failure.</summary>
    [Fact]
    public async Task Promote_failures_are_coded()
    {
        var repository = new InMemoryContentRevisionRepository();
        repository.Seed(TestData.RevisionRecord());
        var missing = new CryBits.Core.Ids.ContentRevision(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));

        var missingRevision = await repository.PromoteAsync(
            missing,
            ContentRevisionStatus.Live,
            TestData.Updated, TestContext.Current.CancellationToken);
        var unknownStatus = await repository.PromoteAsync(
            TestData.Revision,
            "unknown",
            TestData.Updated, TestContext.Current.CancellationToken);

        Assert.Equal(PersistenceErrors.NotFound, missingRevision.Error.Code);
        Assert.Equal(PersistenceErrors.InvalidState, unknownStatus.Error.Code);
        Assert.Equal(
            ContentRevisionStatus.Draft,
            (await repository.GetAsync(TestData.Revision, TestContext.Current.CancellationToken)).Value.Status);
    }
}
