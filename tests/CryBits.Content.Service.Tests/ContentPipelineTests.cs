using CryBits.Content.Service.Content;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Service.Tests.Infrastructure;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Ids;
using Microsoft.EntityFrameworkCore;

#pragma warning disable xUnit1051

namespace CryBits.Content.Service.Tests;

/// <summary>
/// Logic coverage of workspace, publish, promote, and rollback over SQLite.
/// </summary>
/// <remarks>
/// These tests run without Docker. The PostgreSQL provider and gRPC transport are covered separately
/// by the Docker-gated suite; this class proves the draft replay, compilation, audit, and single-live
/// invariants independently of the provider.
/// </remarks>
public sealed class ContentPipelineTests
{
    [Fact]
    public async Task Open_save_diff_validate_publish_promote_and_rollback()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(opened.IsSuccess);
        var workspace = opened.Value;
        Assert.False(workspace.Workspace.HasChanges);

        var saved = await services.Workspaces.SaveDraftAsync(
            workspace.Id,
            workspace.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Message : null);
        Assert.True(saved.Value.Workspace.HasChanges);

        var diff = saved.Value.Workspace.Diff();
        Assert.Single(diff.Changes);
        Assert.Equal("rules", diff.Changes[0].Path.ToString());

        var validation = saved.Value.Workspace.Validate(saved.Value.DraftRevision, TestContext.Current.CancellationToken);
        Assert.False(validation.HasErrors);

        var published = await services.Publish.PublishAsync(
            workspace.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsSuccess, published.IsFailure ? published.Error.Message : null);
        Assert.Equal(RevisionStatus.Validated, published.Value.Status);
        Assert.Equal(ContentFixture.SeedRevision, published.Value.ParentRevision);
        Assert.NotEqual(CryBits.Core.Hashing.ContentHash.Empty, published.Value.BundleHash);

        var promoted = await services.Publish.PromoteAsync(
            ContentFixture.CandidateRevision,
            "publisher",
            rollback: false,
            TestContext.Current.CancellationToken);
        Assert.True(promoted.IsSuccess, promoted.IsFailure ? promoted.Error.Message : null);
        Assert.Equal(RevisionStatus.Live, promoted.Value.Status);
        Assert.Equal(1, await services.CountLiveAsync());

        var rollback = await services.Publish.PromoteAsync(
            ContentFixture.SeedRevision,
            "publisher",
            rollback: true,
            TestContext.Current.CancellationToken);
        Assert.True(rollback.IsSuccess, rollback.IsFailure ? rollback.Error.Message : null);
        Assert.Equal(1, await services.CountLiveAsync());

        var candidate = await services.GetRevisionAsync(ContentFixture.CandidateRevision);
        Assert.Equal(RevisionStatus.Archived, candidate.Status);
    }

    [Fact]
    public async Task A_failed_publish_records_the_attempt_and_leaves_the_live_revision()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        var saved = await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>(ContentFixture.InvalidClass())],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Message : null);
        Assert.True(saved.Value.Workspace.Validate(saved.Value.DraftRevision).HasErrors);

        var published = await services.Publish.PublishAsync(
            opened.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsFailure);
        Assert.Equal(CryBits.Content.Service.Contracts.ContentServiceErrorCodes.ValidationFailed, published.Error.Code);
        Assert.Equal(1, await services.CountLiveAsync());

        var failed = await services.GetRevisionAsync(ContentFixture.CandidateRevision);
        Assert.Equal(RevisionStatus.Failed, failed.Status);
        Assert.NotEmpty(failed.ReportJson);
    }

    [Fact]
    public async Task Save_rejects_a_stale_base_and_replays_the_persisted_edit_log()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        var saved = await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess);

        var stale = await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            ContentRevision.New(),
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(stale.IsFailure);
        Assert.Equal(CryBits.Content.Service.Contracts.ContentServiceErrorCodes.Conflict, stale.Error.Code);

        var reloaded = await services.Workspaces.LoadAsync(opened.Value.Id, TestContext.Current.CancellationToken);
        Assert.True(reloaded.IsSuccess);
        Assert.True(reloaded.Value.Workspace.HasChanges);
        Assert.Equal(ContentFixture.ChangedRules, reloaded.Value.Workspace.BuildDraftSnapshot().Rules);
    }

    [Fact]
    public async Task Watchers_receive_promotion_events()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        var bundle = ContentFixture.CreateBundle();
        var published = await services.Publish.PublishBundleAsync(
            ContentFixture.SeedRevision,
            ContentRevision.Empty,
            bundle,
            "seed",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsSuccess, published.IsFailure ? published.Error.Message : null);

        var (id, reader) = services.Watch.Subscribe(ContentRevision.Empty);
        try
        {
            var promoted = await services.Publish.PromoteAsync(
                ContentFixture.SeedRevision,
                "publisher",
                rollback: false,
                TestContext.Current.CancellationToken);
            Assert.True(promoted.IsSuccess);

            Assert.True(await reader.WaitToReadAsync(TestContext.Current.CancellationToken));
            Assert.True(reader.TryRead(out var change));
            Assert.NotNull(change);
            Assert.Equal("promoted", change!.Change);
            Assert.Equal(ContentFixture.SeedRevision, change.Revision);
        }
        finally
        {
            services.Watch.Unsubscribe(id);
        }
    }

    [Fact]
    public async Task Base_ui_document_and_assets_survive_a_workspace_publish()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision, ContentFixture.CreateRichBundle(), "seed");
        await PutSourceAsync(services, ContentFixture.TextureBytes);
        await PutSourceAsync(services, MinimalFontBuilder.Create());

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        var saved = await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Message : null);

        var published = await services.Publish.PublishAsync(
            opened.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsSuccess, published.IsFailure ? published.Error.Message : null);

        var bytes = await services.Bundles.GetAsync(
            ContentFixture.CandidateRevision,
            TestContext.Current.CancellationToken);
        Assert.True(bytes.IsSuccess);
        var decoded = BundleSnapshotReader.Read(bytes.Value.Span, ContentFixture.CandidateRevision);
        Assert.Single(decoded.UiDocuments);
        Assert.Equal(ContentFixture.BaseUiDocument, decoded.UiDocuments[0].Id.Value);
        Assert.NotEmpty(decoded.Snapshot.Definitions.Classes.Items);
        Assert.NotEmpty(decoded.Snapshot.Definitions.Items.Items);
        Assert.Single(decoded.Snapshot.Maps.Items);
        Assert.NotEmpty(decoded.Snapshot.Maps.Items[0].Chunks);
        Assert.Contains(decoded.Snapshot.Assets.Items, asset => asset.Id.Value == ContentFixture.TextureAssetId);
        Assert.Contains(decoded.Snapshot.Assets.Items, asset => asset.Id.Value == ContentFixture.FontAssetId);
    }

    [Fact]
    public async Task Ogg_workspace_publish_fails_with_validation_failed()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision, ContentFixture.CreateRichBundle(includeOgg: true), "seed");
        await PutSourceAsync(services, ContentFixture.TextureBytes);
        await PutSourceAsync(services, MinimalFontBuilder.Create());

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);

        var published = await services.Publish.PublishAsync(
            opened.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsFailure);
        Assert.Equal(CryBits.Content.Service.Contracts.ContentServiceErrorCodes.ValidationFailed, published.Error.Code);
    }

    [Fact]
    public async Task Republish_after_a_failed_attempt_replaces_the_failed_row()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var failedWorkspace = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            failedWorkspace.Value.Id,
            failedWorkspace.Value.BaseRevision,
            [new AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>(ContentFixture.InvalidClass())],
            [],
            TestContext.Current.CancellationToken);
        var failed = await services.Publish.PublishAsync(
            failedWorkspace.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(failed.IsFailure);
        Assert.Equal(RevisionStatus.Failed, (await services.GetRevisionAsync(ContentFixture.CandidateRevision)).Status);

        var goodWorkspace = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            goodWorkspace.Value.Id,
            goodWorkspace.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        var republished = await services.Publish.PublishAsync(
            goodWorkspace.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(republished.IsSuccess, republished.IsFailure ? republished.Error.Message : null);
        Assert.Equal(RevisionStatus.Validated, (await services.GetRevisionAsync(ContentFixture.CandidateRevision)).Status);
    }

    [Fact]
    public async Task A_failed_revision_cannot_be_opened_as_a_base()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var failedWorkspace = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            failedWorkspace.Value.Id,
            failedWorkspace.Value.BaseRevision,
            [new AddDefinitionEdit<CryBits.Content.Definitions.ClassDefinition>(ContentFixture.InvalidClass())],
            [],
            TestContext.Current.CancellationToken);
        await services.Publish.PublishAsync(
            failedWorkspace.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);

        var opened = await services.Workspaces.OpenAsync(
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(opened.IsFailure);
        Assert.Equal(
            CryBits.Content.Service.Contracts.ContentServiceErrorCodes.NotFound,
            opened.Error.Code);
    }

    [Fact]
    public async Task Concurrent_promotions_leave_exactly_one_live_revision()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var first = await PublishCandidateAsync(services, ContentRevision.New());
        var second = await PublishCandidateAsync(services, ContentRevision.New());

        var results = await Task.WhenAll(
            services.Publish.PromoteAsync(first, "publisher", false, TestContext.Current.CancellationToken),
            services.Publish.PromoteAsync(second, "publisher", false, TestContext.Current.CancellationToken));

        Assert.Contains(results, static result => result.IsSuccess);
        Assert.Equal(1, await services.CountLiveAsync());
    }

    [Fact]
    public async Task List_filters_by_status_and_watch_replays_after_revision()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);
        var candidate = await PublishCandidateAsync(services, ContentFixture.CandidateRevision);

        var listed = await services.Publish.ListAsync(
            0,
            10,
            RevisionStatus.Validated,
            TestContext.Current.CancellationToken);
        Assert.True(listed.IsSuccess);
        Assert.Equal(1, listed.Value.Total);
        Assert.Single(listed.Value.Revisions);
        Assert.Equal(candidate, listed.Value.Revisions[0].Revision);

        await services.Publish.PromoteAsync(candidate, "publisher", false, TestContext.Current.CancellationToken);

        var (id, reader) = services.Watch.Subscribe(ContentFixture.SeedRevision);
        try
        {
            Assert.True(await reader.WaitToReadAsync(TestContext.Current.CancellationToken));
            Assert.True(reader.TryRead(out var change));
            Assert.NotNull(change);
            Assert.Equal("promoted", change!.Change);
            Assert.Equal(candidate, change.Revision);
        }
        finally
        {
            services.Watch.Unsubscribe(id);
        }
    }

    private static async Task PutSourceAsync(SqliteContentServices services, byte[] bytes)
    {
        var result = await services.Assets.PutAsync(
            CryBits.Core.Hashing.ContentHash.From(bytes),
            bytes,
            TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    private static async Task<ContentRevision> PublishCandidateAsync(
        SqliteContentServices services,
        ContentRevision revision)
    {
        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);
        var published = await services.Publish.PublishAsync(
            opened.Value.Id,
            revision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(published.IsSuccess, published.IsFailure ? published.Error.Message : null);
        return revision;
    }

    [Fact]
    public async Task Publishing_the_same_revision_twice_conflicts()
    {
        await using var services = await SqliteContentServices.CreateAsync();
        await services.SeedAsync(ContentFixture.SeedRevision);

        var opened = await services.Workspaces.OpenAsync(
            ContentRevision.Empty,
            "editor",
            TestContext.Current.CancellationToken);
        await services.Workspaces.SaveDraftAsync(
            opened.Value.Id,
            opened.Value.BaseRevision,
            [new SetRuleEdit(ContentFixture.ChangedRules)],
            [],
            TestContext.Current.CancellationToken);

        var first = await services.Publish.PublishAsync(
            opened.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(first.IsSuccess, first.IsFailure ? first.Error.Message : null);

        var second = await services.Publish.PublishAsync(
            opened.Value.Id,
            ContentFixture.CandidateRevision,
            "editor",
            TestContext.Current.CancellationToken);
        Assert.True(second.IsFailure);
        Assert.Equal(CryBits.Content.Service.Contracts.ContentServiceErrorCodes.Conflict, second.Error.Code);
    }
}
