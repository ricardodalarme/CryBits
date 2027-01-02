using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Diagnostics;

namespace CryBits.Editor.Tests;

/// <summary>
/// The workspace session: typed edits, undo/redo, dirty tracking, validation, and navigation.
/// </summary>
public sealed class WorkspaceSessionTests
{
    [Fact]
    public void ApplyEdit_TracksDirtyStateAndUndoRedo()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);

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
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());
        session.Apply(
            new Content.Pipeline.Workspace.Editing.SetLocalizationEdit(
                "en",
                new Content.Localization.LocalizationKey("item.other"),
                "Shield"
            )
        );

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
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);

        Assert.Throws<ArgumentException>(() =>
            session.Apply(
                new Content.Pipeline.Workspace.Editing.SetTileEdit(
                    new Core.Ids.MapId(Guid.NewGuid()),
                    new Core.Math.ChunkCoord(0, 0),
                    MapLayer.Defaults[0].Id,
                    0,
                    new Content.Maps.Tiles.MapTile(0, 1, 0, Content.Definitions.Tilesets.TileFlags.None)
                )
            )
        );

        Assert.False(session.HasChanges);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public async Task ValidateAsync_ReturnsARevisionAwareResult()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        var result = await session.ValidateAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(session.DraftRevision.Value.ToString("D")));
    }

    [Fact]
    public void TryResolveDiagnostic_MapsALocalizationKeyToADocument()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        session.Apply(EditorTestData.LocalizationEdit());

        var diagnostic = new Diagnostic(
            "content.localization.missing",
            DiagnosticSeverity.Warning,
            "Missing text.",
            "item.test.name"
        );

        Assert.True(session.TryResolveDiagnostic(diagnostic, out var path));
        Assert.Equal(DocumentKind.Localization, path.Kind);
        Assert.Equal("en", path.Locale);
    }

    [Fact]
    public void Dispose_RejectsFurtherUse()
    {
        var gateway = new FakeContentStore();
        var session = new ProjectSession(EditorTestData.EmptyBase(), gateway);
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => session.Apply(EditorTestData.LocalizationEdit()));
    }
}
