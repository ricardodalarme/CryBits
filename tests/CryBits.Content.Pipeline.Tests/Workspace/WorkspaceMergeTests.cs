using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies three-way document and chunk merges, conflict reporting, and stale bases.</summary>
public sealed class WorkspaceMergeTests
{
    /// <summary>Changes on different documents merge without a conflict.</summary>
    [Fact]
    public void Non_overlapping_changes_merge()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        Name = ValidationTestData.NpcNameKey,
                    })));
        var remote = Draft(workspace => workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500))))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(
            WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.True(report.Succeeded);
        Assert.False(report.HasConflicts);
        Assert.NotNull(merged);
        Assert.Equal(WorkspaceTestData.RemoteRevision, merged.Revision);
        Assert.Equal(ValidationTestData.NpcNameKey, merged.Definitions.Items.Get(ValidationTestData.ItemId).Name);
        Assert.Equal(1500, merged.Rules.Loot.GlobalChanceMultiplierPerMille);
    }

    /// <summary>A definition added on the local side survives a remote-only change.</summary>
    [Fact]
    public void Local_addition_is_kept()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new AddDefinitionEdit<ItemDefinition>(
                    WorkspaceTestData.NewItem(ValidationTestData.ItemNameKey))));
        var remote = Draft(workspace => workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500))))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out _));

        Assert.NotNull(merged);
        Assert.True(merged.Definitions.Items.TryGet(WorkspaceTestData.NewItemId, out _));
        Assert.Equal(1500, merged.Rules.Loot.GlobalChanceMultiplierPerMille);
    }

    /// <summary>A chunk edited differently on both sides is a chunk conflict.</summary>
    [Fact]
    public void Conflicting_chunk_is_reported()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    WorkspaceTestData.ChunkCoord,
                    MapTileLayer.Ground,
                    LocalIndex: 0,
                    WorkspaceTestData.Tile(1))));
        var remote = Draft(
            workspace => workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    WorkspaceTestData.ChunkCoord,
                    MapTileLayer.Ground,
                    LocalIndex: 0,
                    WorkspaceTestData.Tile(2))))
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

    /// <summary>A definition edited differently on both sides is a document conflict.</summary>
    [Fact]
    public void Conflicting_document_is_reported()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        Name = ValidationTestData.NpcNameKey,
                    })));
        var remote = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        Name = ValidationTestData.ShopNameKey,
                    })))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.False(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.Null(merged);
        var conflict = Assert.Single(report.Conflicts);
        Assert.Equal(DocumentPath.Definition(ValidationTestData.ItemId), conflict.Path);
        Assert.Equal(WorkspaceConflictKind.Document, conflict.Kind);
    }

    /// <summary>Changing a document to the same value on both sides is not a conflict.</summary>
    [Fact]
    public void Identical_changes_merge()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        Name = ValidationTestData.NpcNameKey,
                    })));
        var remote = Draft(
            workspace => workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    ValidationTestData.ItemId,
                    workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
                    {
                        Name = ValidationTestData.NpcNameKey,
                    })))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.True(report.Succeeded);
        Assert.NotNull(merged);
        Assert.Equal(ValidationTestData.NpcNameKey, merged.Definitions.Items.Get(ValidationTestData.ItemId).Name);
    }

    /// <summary>Map metadata and chunks merge independently.</summary>
    [Fact]
    public void Map_metadata_and_chunks_merge_independently()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var spawn = new SpawnPoint(2, new TilePosition(20, 20), Direction.Down, SpawnKind.Player);
        var local = Draft(
            workspace => workspace.Apply(
                new AddSpawnEdit(WorkspaceTestData.FirstMapId, spawn)));
        var remote = Draft(
            workspace => workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    WorkspaceTestData.ChunkCoord,
                    MapTileLayer.Ground,
                    LocalIndex: 0,
                    WorkspaceTestData.Tile(2))))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.True(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out _));

        Assert.NotNull(merged);
        var map = merged.Maps.Get(WorkspaceTestData.FirstMapId);
        Assert.Equal(2, map.Definition.Spawns.Length);
        Assert.Equal(spawn, map.Definition.Spawns[1]);
        Assert.Equal(WorkspaceTestData.Tile(2), map.GetChunk(WorkspaceTestData.ChunkCoord).Ground[0]);
    }

    /// <summary>A local draft that was not derived from the merge base is stale.</summary>
    [Fact]
    public void Stale_base_is_rejected()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(workspace => workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500))))
            .WithRevision(WorkspaceTestData.CandidateRevision);
        var remote = Draft(workspace => workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1200))))
            .WithRevision(WorkspaceTestData.RemoteRevision);

        Assert.False(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.Null(merged);
        Assert.True(report.IsStaleBase);
        Assert.Empty(report.Conflicts);
    }

    /// <summary>Snapshots with different schema versions cannot be merged.</summary>
    [Fact]
    public void Schema_mismatch_is_rejected()
    {
        var mergeBase = WorkspaceTestData.Snapshot();
        var local = Draft(_ => { });
        var remote = new ContentSnapshot(
            WorkspaceTestData.RemoteRevision,
            new ContentSchemaVersion(ContentSchemaVersion.Current.Value + 1),
            mergeBase.Definitions,
            mergeBase.Maps,
            mergeBase.Assets,
            mergeBase.Rules,
            mergeBase.Localization);

        Assert.False(WorkspaceMerge.TryMerge(mergeBase, local, remote, out var merged, out var report));

        Assert.Null(merged);
        Assert.True(report.IsSchemaMismatch);
    }

    private static ContentSnapshot Draft(Action<ContentWorkspace> edit)
    {
        var workspace = ContentWorkspace.Open(WorkspaceTestData.Snapshot());
        edit(workspace);
        return workspace.BuildDraftSnapshot();
    }
}
