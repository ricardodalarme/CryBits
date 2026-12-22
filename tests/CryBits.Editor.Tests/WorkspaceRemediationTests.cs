using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Editing;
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
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);

        var result = await session.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.False(result.HasErrors);
    }

    [Fact]
    public void SameEditTwice_IsNotLogged()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);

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
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);

        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(EditorTestData.LocalizationEdit());

        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);
        Assert.Single(edits);
    }

    [Fact]
    public async Task NoOpEditOnCleanWorkspace_IsNotLoggedOrPublished()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.LocalizationBase(), gateway);

        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(EditorTestData.LocalizationEdit());

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);

        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.NothingToSave, result.Outcome);
        Assert.Empty(edits);
    }

    [Fact]
    public async Task NoOpEditOnDirtyWorkspace_DoesNotGrowTheLog()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        var edit = EditorTestData.LocalizationEdit();
        session.Apply(edit);

        session.Apply(edit);

        Assert.True(session.CanUndo);
        session.Undo();
        Assert.False(session.HasChanges);

        var result = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(EditorSaveOutcome.NothingToSave, result.Outcome);
    }

    [Fact]
    public async Task FiveTileStroke_KeepsEveryEditAndReplaysTheDraft()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);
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
        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.True(
            result.Outcome == EditorSaveOutcome.Saved,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));

        // The published log replays the whole stroke; it is not truncated to the newest tile.
        var logged = edits.Cast<SetTileEdit>().ToArray();
        Assert.Equal(stroke.Length, logged.Length);
        Assert.Equal([0, 1, 2, 3, 4], logged.Select(static edit => edit.LocalIndex));
        Assert.Equal(diff.Changes, Replay(edits).Changes);
    }

    [Fact]
    public void UndoAfterALaterEdit_KeepsTheStrokeVisible()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);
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
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);
        var stroke = Stroke(5);

        ApplyStroke(session, stroke.Length);
        session.Undo();
        session.Redo();

        var diff = session.Diff();
        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);
        Assert.Equal(stroke.Length, edits.Count);
        Assert.Equal(diff.Changes, Replay(edits).Changes);
    }

    [Fact]
    public void NoOpStrokeTile_IsNotLoggedButKeepsTheGroupOpen()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);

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
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);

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
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        var first = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.Saved, first.Outcome);
        Assert.Equal(session.BaseRevision, session.DraftRevision);
        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);

        var second = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.NothingToSave, second.Outcome);
        Assert.Single(gateway.Saved);
    }

    [Fact]
    public void DraftRevision_IsNeverEmptyForAnEmptyBase()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);

        Assert.NotEqual(CryBits.Core.Ids.ContentRevision.Empty, session.DraftRevision);
    }

    [Fact]
    public async Task ValidationCancellation_ReleasesTheWorkspaceForFurtherEdits()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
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
        var gateway = new FakeContentStore
        {
            SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());
        using var cts = new CancellationTokenSource();

        var publish = session.SaveAsync(cts.Token);
        cts.Cancel();
        gateway.SaveGate.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => publish);
        session.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.after.cancel"), "Shield"));
        Assert.True(session.CanUndo);
        session.Dispose();
    }

    [Fact]
    public async Task DisposeDuringPublish_IsSafe()
    {
        var gateway = new FakeContentStore
        {
            SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        var publish = session.SaveAsync(TestContext.Current.CancellationToken);
        session.Dispose();
        gateway.SaveGate.TrySetResult();

        var result = await publish;
        Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);
    }

    [Fact]
    public async Task PublishAfterUndoRedo_UsesTheReappliedEdit()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        session.Undo();
        Assert.False(session.HasChanges);
        session.Redo();
        Assert.True(session.HasChanges);

        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorSaveOutcome.Saved, result.Outcome);
        var edit = Assert.IsType<SetLocalizationEdit>(Assert.Single(edits));
        Assert.Equal(EditorTestData.Key, edit.Key);
    }

    [Fact]
    public async Task DisposeDuringValidation_IsSafe()
    {
        var gateway = new FakeContentStore();
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        var validation = session.ValidateAsync(TestContext.Current.CancellationToken);
        session.Dispose();

        var result = await validation;
        Assert.NotNull(result);
    }

    [Fact]
    public async Task MapTileEdit_FlowsThroughApplyUndoRedoAndPublish()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);

        session.Apply(EditorTestData.TileEdit(7));
        session.Undo();
        Assert.False(session.HasChanges);

        session.Redo();
        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.True(
            result.Outcome == EditorSaveOutcome.Saved,
            string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));
        var edit = Assert.IsType<SetTileEdit>(Assert.Single(edits));
        Assert.Equal(7, edit.LocalIndex);
    }

    [Fact]
    public async Task ConcurrentPublish_IsRefusedWhileAnotherIsInFlight()
    {
        var gateway = new FakeContentStore
        {
            SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using var session = new EditorWorkspaceSession(EditorTestData.LocalizationBase(), gateway);
        var ct = TestContext.Current.CancellationToken;
        session.Apply(new SetLocalizationEdit("en", EditorTestData.Key, "Sabre"));

        var first = session.SaveAsync(ct);
        await gateway.SaveEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        var second = await session
            .SaveAsync(ct)
            .WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(EditorSaveOutcome.Busy, second.Outcome);
        Assert.Equal(1, gateway.SaveCalls);
        Assert.Empty(gateway.Saved);

        gateway.SaveGate.TrySetResult();
        var firstResult = await first;

        Assert.Equal(EditorSaveOutcome.Saved, firstResult.Outcome);
        Assert.Single(gateway.Saved);

        var third = await session.SaveAsync(ct);

        Assert.Equal(EditorSaveOutcome.NothingToSave, third.Outcome);
        Assert.Single(gateway.Saved);
    }

    [Fact]
    public async Task EditWhileValidationIsRunning_IsNotBlockedByTheGate()
    {
        var gateway = new FakeContentStore();
        using var session = new EditorWorkspaceSession(EditorTestData.MapBase(), gateway);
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
