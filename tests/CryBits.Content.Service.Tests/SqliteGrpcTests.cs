using CryBits.Content.Catalogs;
using CryBits.Content.Client;
using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Format.Serialization;
using System.Security.Cryptography;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using RevisionStatus = CryBits.Content.Service.Contracts.RevisionStatus;

#pragma warning disable xUnit1051

namespace CryBits.Content.Service.Tests;

/// <summary>
/// gRPC transport, auth, streaming, and watch coverage over SQLite.
/// </summary>
/// <remarks>
/// The Docker-gated suite proves the PostgreSQL provider. This class runs in every environment and
/// exercises the real Kestrel gRPC endpoint, the auth interceptor, the generated client, and the
/// streaming upload/download/watch paths.
/// </remarks>
public sealed class SqliteGrpcTests
{
    [Fact]
    public async Task Workspace_publish_promote_and_rollback_over_grpc()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        using var editor = host.CreateClient();
        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);

        var workspace = await editor.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        var saved = await editor.SaveDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            new ContentRevision(Guid.Parse(workspace.BaseRevision)),
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(saved.HasChanges);

        var diff = await editor.DiffAsync(Guid.Parse(workspace.WorkspaceId), TestContext.Current.CancellationToken);
        Assert.Single(diff.Changes);

        var report = await editor.ValidateDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            TestContext.Current.CancellationToken);
        Assert.False(report.HasErrors);

        var published = await editor.PublishAsync(
            Guid.Parse(workspace.WorkspaceId),
            ContentFixture.CandidateRevision,
            TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Validated, published.Status);

        var promoted = await publisher.PromoteAsync(ContentFixture.CandidateRevision, TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Live, promoted.Status);
        Assert.True(promoted.Live);

        var rolledBack = await publisher.RollbackAsync(ContentFixture.SeedRevision, TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Live, rolledBack.Status);

        var list = await publisher.ListRevisionsAsync(0, 10, null, TestContext.Current.CancellationToken);
        Assert.True(list.Total >= 2);
        Assert.Contains(list.Revisions, revision => revision.Revision == ContentFixture.CandidateRevision.Value.ToString("D"));
    }

    [Fact]
    public async Task Auth_rejects_anonymous_calls_and_editor_promotion()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        using var anonymous = host.CreateClient(token: null);
        var unauthenticated = await Assert.ThrowsAsync<ContentClientException>(() =>
            anonymous.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.Unauthorized, unauthenticated.ErrorCode);
        Assert.Equal(StatusCode.Unauthenticated, unauthenticated.StatusCode);

        using var editor = host.CreateClient();
        var forbidden = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.PromoteAsync(ContentFixture.SeedRevision, TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.Unauthorized, forbidden.ErrorCode);
    }

    [Fact]
    public async Task Asset_upload_download_and_hash_mismatch_over_grpc()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        var hash = ContentHash.From(ContentFixture.AssetBytes);

        using var editor = host.CreateClient();
        using (var source = new MemoryStream(ContentFixture.AssetBytes))
        {
            var uploaded = await editor.UploadAssetAsync(hash, source, TestContext.Current.CancellationToken);
            Assert.Equal(hash.ToHex(), uploaded.Hash);
        }

        Assert.True(await editor.HasAssetAsync(hash, TestContext.Current.CancellationToken));

        using var destination = new MemoryStream();
        await editor.DownloadAssetAsync(hash, destination, TestContext.Current.CancellationToken);
        Assert.Equal(ContentFixture.AssetBytes, destination.ToArray());

        using var wrong = new MemoryStream(ContentFixture.AssetBytes);
        var exception = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.UploadAssetAsync(ContentHash.FromUtf8("wrong"), wrong, TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.HashMismatch, exception.ErrorCode);
        Assert.Equal(StatusCode.InvalidArgument, exception.StatusCode);
    }

    [Fact]
    public async Task Watch_streams_the_live_revision_and_a_promotion_over_grpc()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        using var watcher = host.CreateClient();
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var events = watcher
            .WatchRevisionsAsync(ContentRevision.Empty, source.Token)
            .GetAsyncEnumerator(source.Token);

        Assert.True(await events.MoveNextAsync());
        Assert.Equal(ContentFixture.SeedRevision.Value.ToString("D"), events.Current.Revision);

        using var editor = host.CreateClient();
        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);
        var workspace = await editor.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        await editor.SaveDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            new ContentRevision(Guid.Parse(workspace.BaseRevision)),
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        await editor.PublishAsync(
            Guid.Parse(workspace.WorkspaceId),
            ContentFixture.CandidateRevision,
            TestContext.Current.CancellationToken);
        await publisher.PromoteAsync(ContentFixture.CandidateRevision, TestContext.Current.CancellationToken);

        var saw = false;
        while (!saw && await events.MoveNextAsync())
        {
            saw = events.Current.Change == "promoted" &&
                events.Current.Revision == ContentFixture.CandidateRevision.Value.ToString("D");
        }

        Assert.True(saw);
    }

    [Fact]
    public async Task Stale_base_and_missing_revision_map_to_stable_codes()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        using var editor = host.CreateClient();
        var workspace = await editor.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        var stale = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.SaveDraftAsync(
                Guid.Parse(workspace.WorkspaceId),
                ContentRevision.New(),
                [new SetRuleEdit(ContentFixture.ChangedRules)],
                [],
                TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.Conflict, stale.ErrorCode);

        var missing = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.GetRevisionAsync(ContentRevision.New(), TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.NotFound, missing.ErrorCode);
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Publish_bundle_over_grpc_accepts_more_than_four_mebibytes()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        var revision = ContentRevision.New();

        // Random bytes do not compress, so the wire message really exceeds the gRPC 4 MiB default.
        var payload = RandomNumberGenerator.GetBytes(5 * 1024 * 1024);
        var bundle = ContentBundleWriter.Write(
            new ContentBundle(
                revision,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                [new ContentSection(ContentSectionId.Metadata, 1, payload, false)]));

        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);
        var published = await publisher.PublishBundleAsync(
            revision,
            ContentRevision.Empty,
            bundle,
            TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Validated, published.Status);
    }

    [Fact]
    public async Task Bundle_publish_records_parent_lineage()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        var revision = ContentRevision.New();
        var bundle = ContentBundleWriter.Write(
            new ContentBundle(
                revision,
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                []));

        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);
        var published = await publisher.PublishBundleAsync(
            revision,
            ContentFixture.SeedRevision,
            bundle,
            TestContext.Current.CancellationToken);
        Assert.Equal(ContentFixture.SeedRevision.Value.ToString("D"), published.ParentRevision);
    }

    [Fact]
    public async Task Oversized_asset_upload_is_rejected()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync(maxAssetBytes: 16);
        var bytes = new byte[17];
        var hash = ContentHash.From(bytes);

        using var editor = host.CreateClient();
        using var source = new MemoryStream(bytes);
        var exception = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.UploadAssetAsync(hash, source, TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.InvalidArgument, exception.ErrorCode);
    }

    [Fact]
    public async Task List_status_filter_and_watch_after_revision_over_grpc()
    {
        await using var host = await ContentServiceTestHost.CreateSqliteAsync();
        await SeedAsync(host);

        using var editor = host.CreateClient();
        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);
        var workspace = await editor.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        await editor.SaveDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            new ContentRevision(Guid.Parse(workspace.BaseRevision)),
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        await editor.PublishAsync(
            Guid.Parse(workspace.WorkspaceId),
            ContentFixture.CandidateRevision,
            TestContext.Current.CancellationToken);

        var validated = await publisher.ListRevisionsAsync(
            0,
            10,
            RevisionStatus.Validated,
            TestContext.Current.CancellationToken);
        Assert.Equal(1, validated.Total);
        Assert.Equal(ContentFixture.CandidateRevision.Value.ToString("D"), validated.Revisions[0].Revision);

        await publisher.PromoteAsync(ContentFixture.CandidateRevision, TestContext.Current.CancellationToken);

        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var events = publisher
            .WatchRevisionsAsync(ContentFixture.SeedRevision, source.Token)
            .GetAsyncEnumerator(source.Token);

        Assert.True(await events.MoveNextAsync());
        Assert.Equal("promoted", events.Current.Change);
        Assert.Equal(ContentFixture.CandidateRevision.Value.ToString("D"), events.Current.Revision);
    }

    private static async Task SeedAsync(ContentServiceTestHost host)
    {
        var publish = host.GetRequiredService<ContentPublishService>();
        var bundle = ContentFixture.CreateBundle();
        var result = await publish.PublishBundleAsync(
            ContentFixture.SeedRevision,
            ContentRevision.Empty,
            bundle,
            "seed",
            TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);

        var promoted = await publish.PromoteAsync(
            ContentFixture.SeedRevision,
            "seed",
            rollback: false,
            TestContext.Current.CancellationToken);
        Assert.True(promoted.IsSuccess, promoted.IsFailure ? promoted.Error.Message : null);
    }
}
