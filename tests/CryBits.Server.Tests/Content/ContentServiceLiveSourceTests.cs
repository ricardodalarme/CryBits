using CryBits.Content.Service.Contracts;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Server.Composition;
using CryBits.Server.Content;

namespace CryBits.Server.Tests.LiveContent;

/// <summary>
/// Coverage for the content-service revision mapping, without a live gRPC endpoint.
/// </summary>
public sealed class ContentServiceLiveSourceTests
{
    private static readonly ContentRevision Revision =
        new(Guid.Parse("cdcdcdcd-0000-0000-0000-00000000000d"));

    /// <summary>A live revision with a recorded digest maps to a descriptor.</summary>
    [Fact]
    public void Valid_revision_maps_to_a_descriptor()
    {
        var hash = ContentHash.FromUtf8("bundle");
        var reply = new RevisionMessage
        {
            Revision = Revision.Value.ToString("D"),
            Status = RevisionStatus.Live,
            BundleHash = hash.ToHex(),
        };

        var descriptor = ContentServiceLiveSource.DescribeLiveRevision(reply);

        Assert.Equal(Revision, descriptor.Revision);
        Assert.Equal(hash, descriptor.BundleHash);
        Assert.False(descriptor.IsEmpty);
    }

    /// <summary>A blank digest is a service failure, never an empty expectation.</summary>
    [Fact]
    public void Blank_digest_is_rejected()
    {
        var reply = new RevisionMessage
        {
            Revision = Revision.Value.ToString("D"),
            Status = RevisionStatus.Live,
            BundleHash = "  ",
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ContentServiceLiveSource.DescribeLiveRevision(reply));

        Assert.Contains("bundle digest", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>An unparseable digest is a service failure, never an empty expectation.</summary>
    [Fact]
    public void Unparseable_digest_is_rejected()
    {
        var reply = new RevisionMessage
        {
            Revision = Revision.Value.ToString("D"),
            Status = RevisionStatus.Live,
            BundleHash = "not-a-digest",
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ContentServiceLiveSource.DescribeLiveRevision(reply));

        Assert.Contains("bundle digest", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A live revision with no identity is rejected instead of being treated as empty.</summary>
    [Fact]
    public void Unusable_revision_identity_is_rejected()
    {
        var reply = new RevisionMessage
        {
            Revision = "not-a-revision",
            Status = RevisionStatus.Live,
            BundleHash = ContentHash.FromUtf8("bundle").ToHex(),
        };

        var exception = Assert.Throws<InvalidOperationException>(
            () => ContentServiceLiveSource.DescribeLiveRevision(reply));

        Assert.Contains("revision identity", exception.Message, StringComparison.Ordinal);
    }
}
