using CryBits.Content.Tests;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies tombstone normalization and null edit payload handling.</summary>
public sealed class WorkspaceTombstoneTests
{
    /// <summary>Removing a chunk and painting it again recreates the document.</summary>
    [Fact]
    public void Removed_chunk_can_be_painted_again()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord));
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var chunk = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal(WorkspaceTestData.Tile(), chunk.Ground[0]);
        Assert.True(workspace.HasChanges);
    }

    /// <summary>Removing a chunk and adding it again is accepted instead of looking duplicate.</summary>
    [Fact]
    public void Removed_chunk_can_be_added_again()
    {
        var workspace = WorkspaceTestData.Open();
        var chunk = new MapChunk(
            WorkspaceTestData.ChunkCoord,
            revision: 1,
            CryBits.Core.Hashing.ContentHash.Empty,
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty.WithBlocked(0, 0, blocked: true));

        workspace.Apply(new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord));
        workspace.Apply(new AddChunkEdit(WorkspaceTestData.FirstMapId, chunk));

        var draft = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.True(draft.Collision.IsBlocked(0, 0));
    }

    /// <summary>Removing a definition and adding the same identity again is accepted.</summary>
    [Fact]
    public void Removed_definition_can_be_added_again()
    {
        var workspace = WorkspaceTestData.Open();
        var replacement = ValidationTestData.CreateItem() with
        {
            Name = ValidationTestData.ItemNameKey,
            MaxStack = 7,
        };

        workspace.Apply(new RemoveDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId));
        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(replacement));

        Assert.Equal(
            7,
            workspace.BuildDraftSnapshot().Definitions.Items
                .Get(ValidationTestData.ItemId)
                .MaxStack);
    }

    /// <summary>A second chunk removal is rejected and leaves the workspace untouched.</summary>
    [Fact]
    public void Double_chunk_removal_is_rejected()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord));

        var dirty = workspace.DirtyDocuments.ToArray();

        Assert.Throws<ArgumentException>(
            () => workspace.Apply(
                new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord)));

        Assert.Equal(dirty, workspace.DirtyDocuments);
        Assert.True(workspace.CanUndo);
        Assert.False(workspace.CanRedo);
    }

    /// <summary>A second definition removal is rejected and leaves the workspace untouched.</summary>
    [Fact]
    public void Double_definition_removal_is_rejected()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new RemoveDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId));

        var dirty = workspace.DirtyDocuments.ToArray();

        Assert.Throws<ArgumentException>(
            () => workspace.Apply(new RemoveDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId)));

        Assert.Equal(dirty, workspace.DirtyDocuments);
        Assert.True(workspace.CanUndo);
    }

    /// <summary>Null edit payloads surface as argument errors, not null-reference errors.</summary>
    [Fact]
    public void Null_edit_payloads_throw_argument_null()
    {
        var workspace = WorkspaceTestData.Open();

        Assert.Throws<ArgumentNullException>(() => workspace.Apply(null!));
        Assert.Throws<ArgumentNullException>(
            () => workspace.Apply(new AddDefinitionEdit<ItemDefinition>(null!)));
        Assert.Throws<ArgumentNullException>(
            () => workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, null!)));
        Assert.Throws<ArgumentNullException>(
            () => workspace.Apply(new AddChunkEdit(WorkspaceTestData.FirstMapId, null!)));
        Assert.Throws<ArgumentNullException>(
            () => workspace.Apply(new AddNpcPlacementEdit(WorkspaceTestData.FirstMapId, null!)));
        Assert.Throws<ArgumentNullException>(
            () => workspace.Apply(new SetUiDocumentEdit(WorkspaceTestData.UiDocumentId, null!)));

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }
}
