using CryBits.Content.Client;
using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using RevisionStatus = CryBits.Content.Service.Persistence.RevisionStatus;

#pragma warning disable xUnit1051

namespace CryBits.Content.Service.Tests;

/// <summary>
/// End-to-end coverage of the content service over gRPC and a real PostgreSQL database.
/// </summary>
/// <remarks>
/// Tests share one Docker container but each creates an isolated database and store, so they are
/// independent and can run in one class sequentially. Docker unavailability skips every test with an
/// explicit reason.
/// </remarks>
public sealed class ContentServiceIntegrationTests
{
    [Fact]
    public async Task Workspace_open_save_diff_and_validate_round_trip()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        await SeedAsync(host);

        using var client = host.CreateClient();
        var workspace = await client.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);

        Assert.True(workspace.HasChanges == false);
        Assert.Equal(ContentFixture.SeedRevision.Value.ToString("D"), workspace.BaseRevision);

        var saved = await client.SaveDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            new ContentRevision(Guid.Parse(workspace.BaseRevision)),
            [
                new SetRuleEdit(ContentFixture.ChangedRules),
                new SetLocalizationEdit("en", new CryBits.Content.Localization.LocalizationKey("class.test.name"), "Renamed"),
            ],
            [],
            TestContext.Current.CancellationToken);

        Assert.True(saved.HasChanges);
        Assert.Contains("rules", saved.DirtyDocuments);

        // Reopening replays the persisted edit log rather than trusting any in-memory state.
        var reloaded = await client.GetWorkspaceAsync(
            Guid.Parse(workspace.WorkspaceId),
            TestContext.Current.CancellationToken);
        Assert.True(reloaded.HasChanges);

        var diff = await client.DiffAsync(Guid.Parse(workspace.WorkspaceId), TestContext.Current.CancellationToken);
        Assert.Equal(2, diff.Changes.Count);
        Assert.Contains(diff.Changes, change => change.Path == "rules");
        Assert.Contains(diff.Changes, change => change.Path.StartsWith("localization/en/", StringComparison.Ordinal));

        var report = await client.ValidateDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            TestContext.Current.CancellationToken);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public async Task Save_with_a_stale_base_revision_is_a_conflict()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        await SeedAsync(host);

        using var client = host.CreateClient();
        var workspace = await client.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        var wrongBase = ContentRevision.New();

        var exception = await Assert.ThrowsAsync<ContentClientException>(() =>
            client.SaveDraftAsync(
                Guid.Parse(workspace.WorkspaceId),
                wrongBase,
                [new SetRuleEdit(ContentFixture.ChangedRules)],
                [],
                TestContext.Current.CancellationToken));

        Assert.Equal(ContentServiceErrorCodes.Conflict, exception.ErrorCode);
    }

    [Fact]
    public async Task Publish_promote_and_rollback_maintain_one_live_revision()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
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

        var published = await editor.PublishAsync(
            Guid.Parse(workspace.WorkspaceId),
            ContentFixture.CandidateRevision,
            TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Validated.ToString(), published.Status.ToString());
        Assert.Equal(ContentFixture.SeedRevision.Value.ToString("D"), published.ParentRevision);
        Assert.False(string.IsNullOrEmpty(published.BundleHash));

        var promoted = await publisher.PromoteAsync(ContentFixture.CandidateRevision, TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Live.ToString(), promoted.Status.ToString());
        Assert.True(promoted.Live);

        await AssertSingleLiveAsync(host, ContentFixture.CandidateRevision);

        var rolledBack = await publisher.RollbackAsync(ContentFixture.SeedRevision, TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Live.ToString(), rolledBack.Status.ToString());
        await AssertSingleLiveAsync(host, ContentFixture.SeedRevision);

        var archived = await publisher.GetRevisionAsync(ContentFixture.CandidateRevision, TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Archived.ToString(), archived.Status.ToString());

        await using var context = await host.GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        var actions = await context.Audit.Select(audit => audit.Action).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Contains("publish", actions);
        Assert.Contains("promote", actions);
        Assert.Contains("rollback", actions);
    }

    [Fact]
    public async Task Failed_validation_leaves_the_previous_live_revision_untouched()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        await SeedAsync(host);

        using var editor = host.CreateClient();
        var workspace = await editor.OpenWorkspaceAsync(ContentRevision.Empty, TestContext.Current.CancellationToken);
        await editor.SaveDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            new ContentRevision(Guid.Parse(workspace.BaseRevision)),
            [new AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>(ContentFixture.InvalidClass())],
            [],
            TestContext.Current.CancellationToken);

        var report = await editor.ValidateDraftAsync(
            Guid.Parse(workspace.WorkspaceId),
            TestContext.Current.CancellationToken);
        Assert.True(report.HasErrors);

        var exception = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.PublishAsync(
                Guid.Parse(workspace.WorkspaceId),
                ContentFixture.CandidateRevision,
                TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.ValidationFailed, exception.ErrorCode);

        await AssertSingleLiveAsync(host, ContentFixture.SeedRevision);

        await using var context = await host.GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        var failed = await context.Revisions.SingleAsync(
            revision => revision.Revision == ContentFixture.CandidateRevision.Value,
            TestContext.Current.CancellationToken);
        Assert.Equal(RevisionStatus.Failed, failed.Status);
    }

    [Fact]
    public async Task Auth_rejects_missing_tokens_and_editors_cannot_promote()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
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
    public async Task Asset_upload_and_download_stream_and_verify_hashes()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        var hash = ContentHash.From(ContentFixture.AssetBytes);

        using var editor = host.CreateClient();
        using (var source = new MemoryStream(ContentFixture.AssetBytes))
        {
            var uploaded = await editor.UploadAssetAsync(hash, source, TestContext.Current.CancellationToken);
            Assert.Equal(hash.ToHex(), uploaded.Hash);
            Assert.Equal(ContentFixture.AssetBytes.Length, uploaded.Length);
        }

        Assert.True(await editor.HasAssetAsync(hash, TestContext.Current.CancellationToken));

        using var destination = new MemoryStream();
        await editor.DownloadAssetAsync(hash, destination, TestContext.Current.CancellationToken);
        Assert.Equal(ContentFixture.AssetBytes, destination.ToArray());

        var wrong = ContentHash.FromUtf8("not-the-bytes");
        using var mismatched = new MemoryStream(ContentFixture.AssetBytes);
        var exception = await Assert.ThrowsAsync<ContentClientException>(() =>
            editor.UploadAssetAsync(wrong, mismatched, TestContext.Current.CancellationToken));
        Assert.Equal(ContentServiceErrorCodes.HashMismatch, exception.ErrorCode);
    }

    [Fact]
    public async Task Watch_streams_the_current_live_revision_and_a_promotion()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        await SeedAsync(host);

        using var publisher = host.CreateClient(ContentServiceTestHost.PublisherToken);
        using var watcher = host.CreateClient();
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await using var events = watcher
            .WatchRevisionsAsync(ContentRevision.Empty, source.Token)
            .GetAsyncEnumerator(source.Token);

        Assert.True(await events.MoveNextAsync());
        Assert.Equal(ContentFixture.SeedRevision.Value.ToString("D"), events.Current.Revision);

        using var editor = host.CreateClient();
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

        var sawPromotion = false;
        while (!sawPromotion && await events.MoveNextAsync())
        {
            sawPromotion = events.Current.Change == "promoted" &&
                events.Current.Revision == ContentFixture.CandidateRevision.Value.ToString("D");
        }

        Assert.True(sawPromotion);
    }

    [Fact]
    public async Task Postgres_preserves_the_exact_validation_report_hash()
    {
        await using var host = await ContentServiceTestHost.CreateAsync();
        await SeedAsync(host);

        await using var context = await host.GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        var row = await context.Revisions.SingleAsync(
            revision => revision.Revision == ContentFixture.SeedRevision.Value,
            TestContext.Current.CancellationToken);

        Assert.Equal(ContentHash.Parse(row.ValidationReportHash), ContentHash.FromUtf8(row.ReportJson));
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

    private static async Task AssertSingleLiveAsync(ContentServiceTestHost host, ContentRevision revision)
    {
        await using var context = await host.GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync(TestContext.Current.CancellationToken);
        var live = await context.Revisions
            .Where(row => row.Status == RevisionStatus.Live)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Single(live);
        Assert.Equal(revision.Value, live[0].Revision);

        var pointer = await context.LivePointers.SingleAsync(
            row => row.Id == LivePointerEntity.SingletonId,
            TestContext.Current.CancellationToken);
        Assert.Equal(revision.Value, pointer.Revision);
    }
}
