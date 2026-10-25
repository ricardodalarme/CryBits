using CryBits.Content.Localization;
using CryBits.Content.Workspace.Editing;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// Remediation coverage for the workspace log, stroke coalescing, publish rebase, and cancellation.
/// </summary>
public sealed class WorkspaceRemediationTests
{
    [Fact]
    public async Task MapFixture_IsValidationClean()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");

        var result = await session.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.False(result.HasErrors);
    }

    [Fact]
    public void SameEditTwice_IsNotLogged()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(EditorTestData.LocalizationEdit());

        Assert.True(session.HasChanges);
        Assert.True(session.CanUndo);
        Assert.Single(session.DirtyDocuments);
    }

    [Fact]
    public async Task NoOpEditOnCleanWorkspace_IsNotLoggedOrPublished()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.LocalizationBase(), gateway, "test-editor");

        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(EditorTestData.LocalizationEdit());

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.NothingToPublish, result.Outcome);
        Assert.Empty(gateway.LastEdits);
    }

    [Fact]
    public async Task NoOpEditOnDirtyWorkspace_DoesNotGrowTheLog()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        var edit = EditorTestData.LocalizationEdit();
        session.Apply(edit);

        session.Apply(edit);

        Assert.True(session.CanUndo);
        session.Undo();
        Assert.False(session.HasChanges);

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);
        Assert.Equal(EditorPublishOutcome.NothingToPublish, result.Outcome);
    }

    [Fact]
    public async Task FiveTileStroke_IsOneUndoEntryAndOnePublishCommand()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");

        session.Apply(EditorTestData.TileEdit(0));
        for (var index = 1; index < 5; index++)
        {
            session.Apply(EditorTestData.TileEdit(index), coalesceWithPrevious: true);
        }

        Assert.True(session.CanUndo);
        session.Undo();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);

        session.Redo();
        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.True(
            result.Succeeded,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        Assert.Single(gateway.LastEdits);
        Assert.IsType<SetTileEdit>(gateway.LastEdits[0]);
    }

    [Fact]
    public void NewEditAfterUndo_ClearsRedo()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        session.Apply(EditorTestData.LocalizationEdit());
        session.Undo();
        Assert.True(session.CanRedo);

        session.Redo();
        Assert.False(session.CanRedo);

        session.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.second"), "Shield"));
        Assert.False(session.CanRedo);
    }

    [Fact]
    public async Task Publish_RebasesTheSessionAndRefusesASecondPublish()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var first = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, first.Outcome);
        Assert.NotNull(first.Revision);
        Assert.Equal(first.Revision.Revision, session.BaseRevision);
        Assert.Equal(first.Revision.Revision, session.DraftRevision);
        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);

        var second = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.NothingToPublish, second.Outcome);
        Assert.Single(gateway.Published);
    }

    [Fact]
    public void DraftRevision_IsNeverEmptyForAnEmptyBase()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        Assert.NotEqual(CryBits.Core.Ids.ContentRevision.Empty, session.DraftRevision);
    }

    [Fact]
    public async Task ServiceValidationFailure_IsReturnedAsValidationBlocked()
    {
        var gateway = new FakeContentServiceGateway
        {
            FailPublishValidation = true,
            ServiceDiagnostics =
            [
                new CryBits.Core.Diagnostics.Diagnostic(
                    "content.test.blocked",
                    CryBits.Core.Diagnostics.DiagnosticSeverity.Error,
                    "The service rejected the draft.",
                    "map/test"),
            ],
        };
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.ValidationBlocked, result.Outcome);
        Assert.Single(result.Diagnostics);
        Assert.Empty(gateway.Published);
    }

    [Fact]
    public async Task ValidationCancellation_ReleasesTheWorkspaceForFurtherEdits()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.ValidateAsync(cts.Token));

        session.Apply(EditorTestData.LocalizationEdit());
        Assert.True(session.CanUndo);
    }

    [Fact]
    public async Task PublishCancellation_ReleasesTheWorkspaceForFurtherEdits()
    {
        var gateway = new FakeContentServiceGateway
        {
            PublishGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());
        using var cts = new CancellationTokenSource();

        var publish = session.PublishAsync(cts.Token);
        cts.Cancel();
        gateway.PublishGate.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publish);
        session.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.after.cancel"), "Shield"));
        Assert.True(session.CanUndo);
        session.Dispose();
    }

    [Fact]
    public async Task DisposeDuringPublish_IsSafe()
    {
        var gateway = new FakeContentServiceGateway
        {
            PublishGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var publish = session.PublishAsync(TestContext.Current.CancellationToken);
        session.Dispose();
        gateway.PublishGate.TrySetResult();

        var result = await publish;
        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
    }

    [Fact]
    public async Task PublishAfterUndoRedo_UsesTheReappliedEdit()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        session.Undo();
        Assert.False(session.HasChanges);
        session.Redo();
        Assert.True(session.HasChanges);

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        var edit = Assert.IsType<SetLocalizationEdit>(Assert.Single(gateway.LastEdits));
        Assert.Equal(EditorTestData.Key, edit.Key);
    }

    [Fact]
    public async Task DisposeDuringValidation_IsSafe()
    {
        var gateway = new FakeContentServiceGateway();
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var validation = session.ValidateAsync(TestContext.Current.CancellationToken);
        session.Dispose();

        var result = await validation;
        Assert.NotNull(result);
    }

    [Fact]
    public async Task MapTileEdit_FlowsThroughApplyUndoRedoAndPublish()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");

        session.Apply(EditorTestData.TileEdit(7));
        session.Undo();
        Assert.False(session.HasChanges);

        session.Redo();
        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.True(
            result.Succeeded,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        var edit = Assert.IsType<SetTileEdit>(Assert.Single(gateway.LastEdits));
        Assert.Equal(7, edit.LocalIndex);
    }
}
