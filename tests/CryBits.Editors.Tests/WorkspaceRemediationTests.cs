using CryBits.Content.Localization;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Editing;
using CryBits.Editors.Services;
using System.Diagnostics;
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
        Assert.Single(session.Diff().Changes);

        // The second application is a no-op, so one undo clears the whole log and leaves nothing behind.
        session.Undo();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.True(session.CanRedo);
        Assert.Empty(session.Diff().Changes);
    }

    [Fact]
    public async Task SameEditTwice_PublishesOneCommand()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        Assert.Single(gateway.LastEdits);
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
    public async Task FiveTileStroke_KeepsEveryEditAndReplaysTheDraft()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");
        var stroke = Stroke(5);

        ApplyStroke(session, stroke.Length);

        Assert.True(session.CanUndo);
        AssertReplaysTheDraft(session, stroke);

        session.Undo();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.Empty(session.Diff().Changes);

        session.Redo();

        Assert.True(session.HasChanges);
        Assert.True(session.CanUndo);
        Assert.False(session.CanRedo);
        AssertReplaysTheDraft(session, stroke);

        var diff = session.Diff();
        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.True(
            result.Succeeded,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));

        // The published log replays the whole stroke; it is not truncated to the newest tile.
        var logged = gateway.LastEdits.Cast<SetTileEdit>().ToArray();
        Assert.Equal(stroke.Length, logged.Length);
        Assert.Equal([0, 1, 2, 3, 4], logged.Select(static edit => edit.LocalIndex));
        Assert.Equal(diff.Changes, Replay(gateway.LastEdits).Changes);
    }

    [Fact]
    public void UndoAfterALaterEdit_KeepsTheStrokeVisible()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");
        var stroke = Stroke(5);
        ApplyStroke(session, stroke.Length);

        session.Apply(EditorTestData.TileEdit(32));
        session.Undo();

        Assert.True(session.CanUndo);
        AssertReplaysTheDraft(session, stroke);
    }

    [Fact]
    public async Task PublishAfterUndoRedo_ReplaysEveryStrokeTile()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");
        var stroke = Stroke(5);

        ApplyStroke(session, stroke.Length);
        session.Undo();
        session.Redo();

        var diff = session.Diff();
        var result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        Assert.Equal(stroke.Length, gateway.LastEdits.Count);
        Assert.Equal(diff.Changes, Replay(gateway.LastEdits).Changes);
    }

    [Fact]
    public void NoOpStrokeTile_IsNotLoggedButKeepsTheGroupOpen()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");

        session.Apply(EditorTestData.TileEdit(0));
        session.Apply(EditorTestData.TileEdit(1), coalesceWithPrevious: true);
        session.Apply(EditorTestData.TileEdit(1), coalesceWithPrevious: true);
        session.Apply(EditorTestData.TileEdit(2), coalesceWithPrevious: true);

        AssertReplaysTheDraft(session, Stroke(3));

        session.Undo();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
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

    [Fact]
    public async Task ConcurrentPublish_IsRefusedWhileAnotherIsInFlight()
    {
        var gateway = new FakeContentServiceGateway
        {
            PublishGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using var session = new EditorWorkspaceSession(EditorTestData.LocalizationBase(), gateway, "test-editor");
        var ct = TestContext.Current.CancellationToken;
        session.Apply(new SetLocalizationEdit("en", EditorTestData.Key, "Sabre"));

        var first = session.PublishAsync(ct);
        await gateway.PublishEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var second = await session
            .PublishAsync(ct)
            .WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(EditorPublishOutcome.Busy, second.Outcome);
        Assert.Equal(1, gateway.PublishCalls);
        Assert.Empty(gateway.Published);

        gateway.PublishGate.TrySetResult();
        var firstResult = await first;

        Assert.Equal(EditorPublishOutcome.Published, firstResult.Outcome);
        Assert.Single(gateway.Published);

        var third = await session.PublishAsync(ct);

        Assert.Equal(EditorPublishOutcome.NothingToPublish, third.Outcome);
        Assert.Single(gateway.Published);
    }

    [Fact]
    public async Task EditWhileValidationIsRunning_IsNotBlockedByTheGate()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway, "test-editor");
        var ct = TestContext.Current.CancellationToken;
        var stroke = Stroke(16);

        var validation = session.ValidateAsync(ct);
        var stopwatch = Stopwatch.StartNew();
        ApplyStroke(session, stroke.Length);
        stopwatch.Stop();

        var result = await validation.WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.False(result.HasErrors);
        Assert.True(session.CanUndo);
        AssertReplaysTheDraft(session, stroke);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            FormattableString.Invariant(
                $"Editing took {stopwatch.Elapsed.TotalSeconds:F2}s while a validation pass was running."));
    }

    private static WorkspaceEdit[] Stroke(int count) =>
        [.. Enumerable.Range(0, count).Select(EditorTestData.TileEdit)];

    private static void ApplyStroke(EditorWorkspaceSession session, int count)
    {
        for (var index = 0; index < count; index++)
        {
            session.Apply(EditorTestData.TileEdit(index), coalesceWithPrevious: index > 0);
        }
    }

    private static WorkspaceDiff Replay(IEnumerable<WorkspaceEdit> edits)
    {
        var workspace = ContentWorkspace.Open(EditorTestData.MapBase());
        foreach (var edit in edits)
        {
            workspace.Apply(edit);
        }

        return workspace.Diff();
    }

    private static void AssertReplaysTheDraft(EditorWorkspaceSession session, IEnumerable<WorkspaceEdit> edits) =>
        Assert.Equal(session.Diff().Changes, Replay(edits).Changes);
}
