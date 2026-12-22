using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Publishing;
using CryBits.Core.Hashing;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies candidate compilation through the publishing port.</summary>
public sealed class WorkspacePublishingTests
{
    /// <summary>A clean draft is compiled once with the candidate revision.</summary>
    [Fact]
    public void Clean_draft_reaches_the_port_once()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);
        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));

        var result = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.True(result.Success);
        Assert.Equal(1, compiler.Calls);
        Assert.Equal(WorkspaceTestData.CandidateRevision, compiler.Revision);
        Assert.Equal(WorkspaceTestData.CandidateRevision, result.Revision);
        Assert.Equal(WorkspaceTestData.CandidateRevision, compiler.Draft!.Snapshot.Revision);
        Assert.Equal(ContentSchemaIdentity.Compute(ContentSchemaVersion.Current), result.SchemaHash);
        Assert.NotEqual(ContentHash.Empty, result.BundleHash);
    }

    /// <summary>Compiling the same draft twice produces the same candidate result.</summary>
    [Fact]
    public void Candidate_is_deterministic_for_the_same_draft()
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

        var first = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);
        var second = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.Equal(first.Success, second.Success);
        Assert.Equal(first.BundleHash, second.BundleHash);
        Assert.Equal(first.SchemaHash, second.SchemaHash);
        Assert.Equal(first.Revision, second.Revision);
        Assert.Equal(2, compiler.Calls);
    }

    /// <summary>Validation errors block the port and return the diagnostics.</summary>
    [Fact]
    public void Validation_errors_block_the_candidate()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);
        workspace.Apply(
            new AddDefinitionEdit<ItemDefinition>(
                WorkspaceTestData.NewItem(WorkspaceTestData.MissingKey)));

        var result = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.False(result.Success);
        Assert.Equal(0, compiler.Calls);
        Assert.Equal(WorkspaceTestData.CandidateRevision, result.Revision);
        Assert.Equal(ContentHash.Empty, result.BundleHash);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == ValidationCodes.MissingKey);
        Assert.Null(result.BundlePath);
    }

    /// <summary>A workspace opened without a port cannot build a candidate.</summary>
    [Fact]
    public void Missing_port_throws()
    {
        var workspace = WorkspaceTestData.Open();

        Assert.Throws<InvalidOperationException>(
            () => workspace.BuildCandidate(WorkspaceTestData.CandidateRevision));
    }

    /// <summary>An empty candidate revision is rejected before any work happens.</summary>
    [Fact]
    public void Empty_candidate_revision_is_rejected()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);

        Assert.Throws<ArgumentException>(() => workspace.BuildCandidate(CryBits.Core.Ids.ContentRevision.Empty));
        Assert.Equal(0, compiler.Calls);
    }

    /// <summary>UI documents are staged by the workspace but are not part of the snapshot model.</summary>
    [Fact]
    public void Ui_documents_are_staged_outside_the_snapshot()
    {
        var compiler = new WorkspaceTestData.RecordingCandidateCompiler();
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot(), compiler);
        workspace.Apply(
            new SetUiDocumentEdit(
                WorkspaceTestData.UiDocumentId,
                WorkspaceTestData.UiDocument("{\"root\":true}")));

        var result = workspace.BuildCandidate(WorkspaceTestData.CandidateRevision);

        Assert.True(result.Success);
        Assert.Single(workspace.DraftUiDocuments);
        Assert.True(compiler.Draft!.Snapshot.Definitions.Items.TryGet(ValidationTestData.ItemId, out _));
    }
}
