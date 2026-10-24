using CryBits.Content.Workspace.Documents;
using CryBits.Core.Diagnostics;
using CryBits.Editors.Services;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The workspace session: typed edits, undo/redo, dirty tracking, validation, and navigation.
/// </summary>
public sealed class WorkspaceSessionTests
{
    [Fact]
    public void ApplyEdit_TracksDirtyStateAndUndoRedo()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        session.Apply(EditorTestData.LocalizationEdit());

        Assert.True(session.HasChanges);
        Assert.True(session.CanUndo);
        Assert.False(session.CanRedo);
        Assert.Single(session.DirtyDocuments);
        Assert.Equal(DocumentKind.Localization, session.DirtyDocuments[0].Kind);
        Assert.Single(session.Diff().Changes);

        session.Undo();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.True(session.CanRedo);
        Assert.Empty(session.DirtyDocuments);
        Assert.Empty(session.Diff().Changes);

        session.Redo();

        Assert.True(session.HasChanges);
        Assert.True(session.CanUndo);
        Assert.False(session.CanRedo);
    }

    [Fact]
    public void RevertAll_ReturnsToTheBaseRevision()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(new CryBits.Content.Workspace.Editing.SetLocalizationEdit("en", new CryBits.Content.Localization.LocalizationKey("item.other"), "Shield"));

        session.RevertAll();

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
        Assert.False(session.CanRedo);
        Assert.Equal(EditorTestData.BaseRevision, session.DraftRevision);
        Assert.Empty(session.DirtyDocuments);
    }

    [Fact]
    public void RejectedEdit_LeavesTheDraftUnchanged()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");

        Assert.Throws<ArgumentException>(() =>
            session.Apply(new CryBits.Content.Workspace.Editing.SetTileEdit(
                new CryBits.Core.Ids.MapId(Guid.NewGuid()),
                new CryBits.Core.Math.ChunkCoord(0, 0),
                MapTileLayer.Ground,
                0,
                new CryBits.Content.Maps.MapTile(0, 1, 0, CryBits.Content.Maps.TileFlags.None))));

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task ValidateAsync_ReturnsARevisionAwareResult()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.False(result.RevisionRequired);
        Assert.False(string.IsNullOrWhiteSpace(session.DraftRevision.Value.ToString("D")));
    }

    [Fact]
    public void TryResolveDiagnostic_MapsALocalizationKeyToADocument()
    {
        var gateway = new FakeContentServiceGateway();
        using var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Apply(EditorTestData.LocalizationEdit());

        var diagnostic = new Diagnostic("content.localization.missing", DiagnosticSeverity.Warning, "Missing text.", "item.test.name");

        Assert.True(session.TryResolveDiagnostic(diagnostic, out var path));
        Assert.Equal(DocumentKind.Localization, path.Kind);
        Assert.Equal("en", path.Locale);
    }

    [Fact]
    public void Dispose_RejectsFurtherUse()
    {
        var gateway = new FakeContentServiceGateway();
        var session = new EditorWorkspaceSession(EditorTestData.EmptyBase(), gateway, "test-editor");
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => session.Apply(EditorTestData.LocalizationEdit()));
    }
}
