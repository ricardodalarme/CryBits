using CryBits.Content.Tests;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies the candidate port carries UI documents and deterministic snapshots.</summary>
public sealed class WorkspaceCandidatePortTests
{
    /// <summary>A UI-only draft reaches the port with its UI documents.</summary>
    [Fact]
    public void Ui_only_draft_reaches_the_port()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);
        workspace.Apply(
            new SetUiDocumentEdit(
                WorkspaceTestData.UiDocumentId,
                WorkspaceTestData.UiDocument("{\"root\":true}")));

        var result = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.True(result.Success);
        Assert.Equal(1, compiler.Calls);
        var draft = Assert.Single(compiler.Drafts);
        var document = Assert.Single(draft.UiDocuments);
        Assert.Equal(WorkspaceTestData.UiDocumentId, document.Id);
        Assert.Equal("{\"root\":true}", System.Text.Encoding.UTF8.GetString(document.Payload.AsSpan()));
    }

    /// <summary>Two candidate builds hand the port document-identical drafts.</summary>
    [Fact]
    public void Candidate_snapshots_are_document_identical()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                CryBits.Content.Pipeline.Workspace.Documents.MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));
        workspace.Apply(
            new SetUiDocumentEdit(
                WorkspaceTestData.UiDocumentId,
                WorkspaceTestData.UiDocument("{\"root\":true}")));

        workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);
        workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.Equal(2, compiler.Drafts.Count);
        Assert.Equal(
            WorkspaceTestData.DocumentSignature(compiler.Drafts[0]),
            WorkspaceTestData.DocumentSignature(compiler.Drafts[1]));
    }
}
