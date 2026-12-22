using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies first-publish merges, deletions, and UI merge ownership.</summary>
public sealed class WorkspaceMergeRemediationTests
{
    /// <summary>The first publish has no ancestor revision, so the staleness check is skipped.</summary>
    [Fact]
    public void First_publish_merges_without_a_stale_base()
    {
        var key = new CryBits.Content.Localization.LocalizationKey("item.workspace.name");
        var workspace = ContentWorkspace.Open(ContentSnapshot.Empty);
        workspace.Apply(new SetLocalizationEdit("en", key, "First"));
        workspace.AssignDraftRevision(WorkspaceTestData.CandidateRevision);
        var local = workspace.BuildDraftSnapshot();

        Assert.True(
            WorkspaceMerge.TryMerge(
                ContentSnapshot.Empty,
                local,
                ContentSnapshot.Empty,
                out var merged,
                out var report));

        Assert.True(report.Succeeded);
        Assert.NotNull(merged);
        Assert.Equal(WorkspaceTestData.CandidateRevision, merged.Revision);
        Assert.Equal("First", merged.Localization.Get(key));
    }

    /// <summary>
    /// A remote publication that did not change content still supplies the merged revision.
    /// </summary>
    /// <remarks>
    /// The merged content is a draft. The published revision is the remote one; the publisher assigns
    /// the next candidate revision when it compiles, and must not treat the merged revision as the
    /// publication identity.
    /// </remarks>
    [Fact]
    public void No_remote_change_keeps_the_remote_revision()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(workspace => workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500))));
        var remote = mergeBase.WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.True(report.Succeeded);
        Assert.NotNull(merged);
        Assert.Equal(WorkspaceTestData.RemoteRevision, merged.Revision);
        Assert.Equal(1500, merged.Rules.Loot.GlobalChanceMultiplierPerMille);
    }

    /// <summary>A deletion and a modification of the same chunk is a chunk conflict.</summary>
    [Fact]
    public void Deletion_conflicts_with_chunk_modification()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord)));
        var remote = Draft(
            workspace => workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    WorkspaceTestData.ChunkCoord,
                    MapTileLayer.Ground,
                    LocalIndex: 0,
                    WorkspaceTestData.Tile())))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.False(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.Null(merged);
        Assert.True(report.HasConflicts);
        var conflict = Assert.Single(report.Conflicts);
        Assert.Equal(
            DocumentPath.Chunk(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord),
            conflict.Path);
        Assert.Equal(WorkspaceConflictKind.Chunk, conflict.Kind);
    }

    /// <summary>A deletion survives when the remote did not touch the document.</summary>
    [Fact]
    public void Chunk_deletion_survives_when_remote_is_unchanged()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord)));
        var remote = mergeBase.WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.True(report.Succeeded);
        Assert.NotNull(merged);
        Assert.Empty(merged.Maps.Get(WorkspaceTestData.FirstMapId).Chunks);
    }

    /// <summary>A definition deletion and a modification is a document conflict.</summary>
    [Fact]
    public void Deletion_conflicts_with_definition_modification()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new RemoveDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId)));
        var remote = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        MaxStack = 8,
                    })))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.False(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.Null(merged);
        var conflict = Assert.Single(report.Conflicts);
        Assert.Equal(DocumentPath.Definition(ValidationTestData.ItemId), conflict.Path);
        Assert.Equal(WorkspaceConflictKind.Document, conflict.Kind);
    }

    /// <summary>A definition deletion survives when the remote did not touch the definition.</summary>
    [Fact]
    public void Definition_deletion_survives_when_remote_is_unchanged()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new RemoveDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId)));
        var remote = mergeBase.WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out _));

        Assert.NotNull(merged);
        Assert.False(merged.Definitions.Items.TryGet(ValidationTestData.ItemId, out _));
    }

    /// <summary>
    /// The merge is snapshot-scoped: UI documents diff in the workspace but are not merged here.
    /// </summary>
    /// <remarks>
    /// W2-H/W9 own UI conflict resolution until approved snapshots can carry UI documents and W2-D
    /// includes a locale/document scope in its diagnostic sources.
    /// </remarks>
    [Fact]
    public void Merge_does_not_claim_to_merge_ui_documents()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(mergeBase);
        workspace.Apply(
            new SetUiDocumentEdit(
                WorkspaceTestData.UiDocumentId,
                WorkspaceTestData.UiDocument("{\"root\":true}")));
        var local = workspace.BuildDraftSnapshot();
        var remote = Draft(rules => rules.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500))))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.Single(workspace.Diff().Changes);
        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.True(report.Succeeded);
        Assert.NotNull(merged);
        Assert.Equal(1500, merged.Rules.Loot.GlobalChanceMultiplierPerMille);
        Assert.Single(workspace.DraftUiDocuments);
    }

    private static ContentSnapshot Draft(Action<ContentWorkspace> edit)
    {
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot());
        edit(workspace);
        return workspace.BuildDraftSnapshot();
    }
}
