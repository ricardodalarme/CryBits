using CryBits.Core.Hashing;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies content revision metadata and the stable status vocabulary.</summary>
public sealed class ContentRevisionRecordTests
{
    /// <summary>Construction preserves hashes, status, and provenance.</summary>
    [Fact]
    public void Construction_preserves_fields()
    {
        var revision = TestData.RevisionRecord();

        Assert.Equal(TestData.Revision.Value, revision.Id);
        Assert.Null(revision.ParentId);
        Assert.Equal(ContentRevisionStatus.Draft, revision.Status);
        Assert.Equal(TestData.SchemaHash, revision.SchemaHash);
        Assert.Equal(TestData.ManifestHash, revision.ManifestHash);
        Assert.Equal("store://content/revision-1", revision.BundleUri);
        Assert.Equal(TestData.AccountId, revision.CreatedBy);
        Assert.Equal(TestData.Created, revision.CreatedAt);
        Assert.Null(revision.PromotedAt);
        Assert.False(revision.IsLive);
    }

    /// <summary>Only the <c>Live</c> status reports a live revision.</summary>
    [Fact]
    public void Live_status_is_reported()
    {
        var live = TestData.RevisionRecord(status: ContentRevisionStatus.Live, promotedAt: TestData.Updated);

        Assert.True(live.IsLive);
        Assert.Equal(TestData.Updated, live.PromotedAt);
        Assert.False(TestData.RevisionRecord(status: ContentRevisionStatus.Archived).IsLive);
    }

    /// <summary>The status vocabulary is stable and case-sensitive.</summary>
    [Fact]
    public void Status_vocabulary_is_stable()
    {
        Assert.Equal("Draft", ContentRevisionStatus.Draft);
        Assert.Equal("Validated", ContentRevisionStatus.Validated);
        Assert.Equal("Published", ContentRevisionStatus.Published);
        Assert.Equal("Live", ContentRevisionStatus.Live);
        Assert.Equal("Archived", ContentRevisionStatus.Archived);

        Assert.True(ContentRevisionStatus.IsKnown(ContentRevisionStatus.Draft));
        Assert.True(ContentRevisionStatus.IsKnown(ContentRevisionStatus.Live));
        Assert.False(ContentRevisionStatus.IsKnown("draft"));
        Assert.False(ContentRevisionStatus.IsKnown(""));
        Assert.False(ContentRevisionStatus.IsKnown("Unknown"));
    }

    /// <summary>An unknown status or empty hash can never become durable state.</summary>
    [Fact]
    public void Invalid_shape_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord(status: "draft"));
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord(status: ""));
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { Status = "Unknown" });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { SchemaHash = ContentHash.Empty });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { ManifestHash = ContentHash.Empty });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { BundleUri = "" });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { CreatedBy = Guid.Empty });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord() with { ParentId = Guid.Empty });
        Assert.Throws<ArgumentException>(() => TestData.RevisionRecord(id: Guid.Empty));
    }

    /// <summary>Promotion returns a new record and leaves the original status untouched.</summary>
    [Fact]
    public void Promotion_produces_a_new_revision()
    {
        var draft = TestData.RevisionRecord();

        var promoted = draft with { Status = ContentRevisionStatus.Validated, PromotedAt = TestData.Updated };

        Assert.NotSame(draft, promoted);
        Assert.Equal(ContentRevisionStatus.Draft, draft.Status);
        Assert.Null(draft.PromotedAt);
        Assert.Equal(ContentRevisionStatus.Validated, promoted.Status);
        Assert.Equal(TestData.Updated, promoted.PromotedAt);
    }

    /// <summary>Draft, live, and parent lifecycle rules are enforced at construction.</summary>
    [Fact]
    public void Lifecycle_metadata_is_validated()
    {
        Assert.Throws<ArgumentException>(() =>
            TestData.RevisionRecord(status: ContentRevisionStatus.Draft, promotedAt: TestData.Updated));
        Assert.Throws<ArgumentException>(() =>
            TestData.RevisionRecord(status: ContentRevisionStatus.Live));
        Assert.Throws<ArgumentException>(() =>
            TestData.RevisionRecord(id: TestData.Revision.Value, parentId: TestData.Revision.Value));
        Assert.Throws<ArgumentException>(() =>
            TestData.RevisionRecord() with { ParentId = TestData.Revision.Value });
    }

    /// <summary>Assigning a live status without a timestamp, or a draft with one, is rejected.</summary>
    [Fact]
    public void Lifecycle_metadata_is_validated_through_with()
    {
        var draft = TestData.RevisionRecord();
        var live = TestData.RevisionRecord(status: ContentRevisionStatus.Live, promotedAt: TestData.Updated);

        Assert.Throws<ArgumentException>(() => draft with { Status = ContentRevisionStatus.Live });
        Assert.Throws<ArgumentException>(() =>
            live with { PromotedAt = null });
        Assert.Throws<ArgumentException>(() =>
            live with { Status = ContentRevisionStatus.Draft });

        var promotedTogether = draft.WithPromotion(ContentRevisionStatus.Live, TestData.Updated);
        Assert.True(promotedTogether.IsLive);
        Assert.Equal(TestData.Updated, promotedTogether.PromotedAt);
    }
}
