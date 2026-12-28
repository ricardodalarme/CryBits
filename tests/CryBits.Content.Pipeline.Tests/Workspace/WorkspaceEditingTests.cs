using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Tests.Validation;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies workspace edit application, undo/redo, reverting, and stroke coalescing.</summary>
public sealed class WorkspaceEditingTests
{
    /// <summary>An applied edit dirties its document and undo/redo move the draft.</summary>
    [Fact]
    public void Applied_edit_can_be_undone_and_redone()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));

        Assert.True(workspace.HasChanges);
        Assert.True(workspace.CanUndo);
        Assert.False(workspace.CanRedo);
        Assert.Equal(new[] { DocumentPath.Rules() }, workspace.DirtyDocuments);
        Assert.Equal(1500, workspace.BuildDraftSnapshot().Rules.Loot.GlobalChanceMultiplierPerMille);

        workspace.Undo();

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
        Assert.True(workspace.CanRedo);

        workspace.Redo();

        Assert.True(workspace.HasChanges);
        Assert.True(workspace.CanUndo);
        Assert.False(workspace.CanRedo);
        Assert.Equal(1500, workspace.BuildDraftSnapshot().Rules.Loot.GlobalChanceMultiplierPerMille);
    }

    /// <summary>A new edit after an undo discards the redo branch.</summary>
    [Fact]
    public void New_edit_clears_the_redo_stack()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Undo();
        Assert.True(workspace.CanRedo);

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1200)));

        Assert.False(workspace.CanRedo);
        Assert.True(workspace.CanUndo);
    }

    /// <summary>Reverting all changes clears the overlay and both stacks.</summary>
    [Fact]
    public void Revert_all_returns_the_base_snapshot()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = new ProjectSession(baseSnapshot);
        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.workspace.name"), "Workspace item"));

        workspace.RevertAll();

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
        Assert.False(workspace.CanRedo);
        Assert.Empty(workspace.DirtyDocuments);
        Assert.Same(baseSnapshot, workspace.BuildDraftSnapshot());
    }

    /// <summary>A rejected edit leaves the overlay and both stacks untouched.</summary>
    [Fact]
    public void Rejected_edit_leaves_state_unchanged()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));

        var newItem = WorkspaceTestData.NewItem(ValidationTestData.ItemNameKey);
        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(newItem));

        var dirty = workspace.DirtyDocuments.ToArray();
        var rules = workspace.BuildDraftSnapshot().Rules;

        Assert.Throws<ArgumentException>(() => workspace.Apply(new AddDefinitionEdit<ItemDefinition>(newItem)));

        Assert.Throws<ArgumentException>(() =>
            workspace.Apply(
                new UpdateDefinitionEdit<ItemDefinition>(
                    newItem.Id,
                    newItem with
                    {
                        Id = new ContentId<ItemDefinition>(Guid.Parse("22222222-0000-0000-0000-0000000000bb")),
                    }
                )
            )
        );

        Assert.Throws<ArgumentException>(() =>
            workspace.Apply(
                new RemoveDefinitionEdit<ItemDefinition>(
                    new ContentId<ItemDefinition>(Guid.Parse("22222222-0000-0000-0000-0000000000cc"))
                )
            )
        );

        Assert.Throws<ArgumentException>(() =>
            workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    WorkspaceTestData.ChunkCoord,
                    MapTileLayer.Ground,
                    LocalIndex: 1024,
                    WorkspaceTestData.Tile()
                )
            )
        );

        Assert.Throws<ArgumentException>(() =>
            workspace.Apply(
                new SetTileEdit(
                    WorkspaceTestData.FirstMapId,
                    new ChunkCoord(100, 100),
                    MapTileLayer.Ground,
                    LocalIndex: 0,
                    WorkspaceTestData.Tile()
                )
            )
        );

        Assert.Throws<ArgumentException>(() =>
            workspace.Apply(new RemoveSpawnEdit(WorkspaceTestData.FirstMapId, SpawnId: 99))
        );

        Assert.Equal(dirty, workspace.DirtyDocuments);
        Assert.Equal(rules, workspace.BuildDraftSnapshot().Rules);
        Assert.True(workspace.CanUndo);
        Assert.False(workspace.CanRedo);
    }

    /// <summary>Adjacent tile strokes on one layer coalesce into one undo entry.</summary>
    [Fact]
    public void Adjacent_tile_strokes_coalesce_when_requested()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 1,
                WorkspaceTestData.Tile()
            ),
            coalesceWithPrevious: true
        );

        Assert.True(workspace.CanUndo);
        workspace.Undo();

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>Non-adjacent or cross-layer strokes stay separate undo entries.</summary>
    [Fact]
    public void Non_adjacent_tile_strokes_do_not_coalesce()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 10,
                WorkspaceTestData.Tile()
            ),
            coalesceWithPrevious: true
        );

        workspace.Undo();
        Assert.True(workspace.HasChanges);

        workspace.Undo();
        Assert.False(workspace.HasChanges);
    }

    /// <summary>Tile, collision, and attribute edits all update the same chunk payload.</summary>
    [Fact]
    public void Tile_collision_and_attribute_edits_update_the_chunk()
    {
        var workspace = WorkspaceTestData.Open();
        var tile = new MapTile(1, 3, 4, TileFlags.FlipX);
        var attribute = new TileAttribute
        {
            Light = 3,
            LightColor = new LookTint(120, 170, 255),
            LightFlickers = true,
        };

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Fringe,
                LocalIndex: 2,
                tile
            )
        );
        workspace.Apply(
            new SetCollisionEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                LocalIndex: 2,
                Blocked: true
            )
        );
        workspace.Apply(
            new SetTileAttributeEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                LocalIndex: 2,
                attribute
            )
        );

        var chunk = workspace
            .BuildDraftSnapshot()
            .Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal(tile, chunk.Fringe[2]);
        Assert.True(chunk.Collision.IsBlocked(2, 0));
        Assert.Equal(attribute, chunk.GetAttribute(2));

        workspace.Apply(
            new SetTileAttributeEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                LocalIndex: 2,
                Value: null
            )
        );

        Assert.False(
            workspace
                .BuildDraftSnapshot()
                .Maps.Get(WorkspaceTestData.FirstMapId)
                .GetChunk(WorkspaceTestData.ChunkCoord)
                .TryGetAttribute(2, out _)
        );
    }

    /// <summary>Painting the default tile on an absent chunk leaves no document behind.</summary>
    [Fact]
    public void Default_tile_on_absent_chunk_is_a_no_op()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                new ChunkCoord(1, 0),
                MapTileLayer.Ground,
                LocalIndex: 0,
                Value: default
            )
        );

        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }

    /// <summary>Removing a chunk drops its payload and manifest entry.</summary>
    [Fact]
    public void Remove_chunk_removes_payload_and_manifest_entry()
    {
        var workshop = WorkspaceTestData.Open();

        workshop.Apply(new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord));

        var draft = workshop.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId);

        Assert.Empty(draft.Chunks);
        Assert.Equal(0, draft.Definition.Chunks.Count);
        Assert.Single(WorkspaceTestData.Snapshot().Maps.Get(WorkspaceTestData.FirstMapId).Chunks);
    }

    /// <summary>Adding an empty chunk is normalized to "absent" and changes nothing.</summary>
    [Fact]
    public void Adding_an_empty_chunk_is_a_no_op()
    {
        var workspace = WorkspaceTestData.Open();
        var coord = new ChunkCoord(1, 0);
        var chunk = new MapChunk(
            coord,
            revision: 0,
            ContentHash.FromUtf8("empty"),
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty
        );

        workspace.Apply(new AddChunkEdit(WorkspaceTestData.FirstMapId, chunk));

        Assert.False(workspace.HasChanges);
        Assert.DoesNotContain(DocumentPath.Chunk(WorkspaceTestData.FirstMapId, coord), workspace.DirtyDocuments);
    }

    /// <summary>Definitions can be added, updated, and removed with full undo coverage.</summary>
    [Fact]
    public void Definition_add_update_remove_round_trips()
    {
        var workspace = WorkspaceTestData.Open();
        var item = WorkspaceTestData.NewItem(ValidationTestData.ItemNameKey);
        var updated = item with { MaxStack = 5 };

        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(item));
        Assert.Same(item, workspace.BuildDraftSnapshot().Definitions.Items.Get(WorkspaceTestData.NewItemId));

        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(WorkspaceTestData.NewItemId, updated));
        Assert.Equal(5, workspace.BuildDraftSnapshot().Definitions.Items.Get(WorkspaceTestData.NewItemId).MaxStack);

        workspace.Apply(new RemoveDefinitionEdit<ItemDefinition>(WorkspaceTestData.NewItemId));
        Assert.False(workspace.BuildDraftSnapshot().Definitions.Items.TryGet(WorkspaceTestData.NewItemId, out _));

        workspace.Undo();
        workspace.Undo();
        workspace.Undo();
        Assert.False(workspace.HasChanges);
    }

    /// <summary>Localization entries can be assigned and removed.</summary>
    [Fact]
    public void Localization_set_and_remove_round_trips()
    {
        var workspace = WorkspaceTestData.Open();
        var key = new LocalizationKey("item.workspace.name");

        workspace.Apply(new SetLocalizationEdit("en", key, "Workspace item"));

        Assert.Equal("Workspace item", workspace.BuildDraftSnapshot().Localization.Get(key));

        workspace.Undo();
        Assert.False(workspace.BuildDraftSnapshot().Localization.TryGet(key, out _));

        workspace.Apply(new SetLocalizationEdit("en", key, "Workspace item"));
        workspace.Apply(new SetLocalizationEdit("en", key, Value: null));

        Assert.False(workspace.HasChanges);
    }

    /// <summary>UI documents are workspace documents and undo removes them.</summary>
    [Fact]
    public void Ui_document_is_added_and_removed_by_undo()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetUiDocumentEdit(
                WorkspaceTestData.UiDocumentId,
                WorkspaceTestData.UiDocument( /*lang=json,strict*/
                    "{\"root\":true}"
                )
            )
        );

        var document = Assert.Single(workspace.DraftUiDocuments);
        Assert.Equal(WorkspaceTestData.UiDocumentId, document.Id);
        Assert.Equal(
            new[] { DocumentPath.UiDocument(WorkspaceTestData.UiDocumentId) },
            workspace.Diff().Changes.Select(static change => change.Path).ToArray()
        );

        workspace.Undo();

        Assert.Empty(workspace.DraftUiDocuments);
        Assert.False(workspace.HasChanges);
    }

    /// <summary>Spawn, NPC placement, and warp edits move the map metadata document.</summary>
    [Fact]
    public void Map_structure_edits_update_the_map_document()
    {
        var workspace = WorkspaceTestData.Open();
        var mapId = WorkspaceTestData.FirstMapId;
        var spawn = new SpawnPoint(2, new TilePosition(20, 20), Direction.Left, SpawnKind.Event);
        var placement = new NpcPlacement(ValidationTestData.NpcId, new TilePosition(24, 24));
        var warp = new WarpEdge(
            new TilePosition(26, 26),
            new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(1, 1), Direction.Up)
        );

        workspace.Apply(new AddSpawnEdit(mapId, spawn));
        workspace.Apply(new AddNpcPlacementEdit(mapId, placement));
        workspace.Apply(new AddWarpEdit(mapId, warp));

        var draft = workspace.BuildDraftSnapshot().Maps.Get(mapId);
        Assert.Equal(2, draft.Definition.Spawns.Length);
        Assert.Equal(2, draft.Definition.Npcs.Length);
        Assert.Equal(2, draft.Definition.Warps.Length);
        Assert.Equal(
            new[] { DocumentPath.Map(mapId) },
            workspace.Diff().Changes.Select(static change => change.Path).ToArray()
        );

        workspace.Apply(new RemoveSpawnEdit(mapId, spawn.Id));
        workspace.Apply(new RemoveNpcPlacementEdit(mapId, placement.Position));
        workspace.Apply(new RemoveWarpEdit(mapId, warp.From));

        Assert.False(workspace.HasChanges);
    }

    /// <summary>An uninitialized rule set is rejected rather than staged.</summary>
    [Fact]
    public void Uninitialized_rules_are_rejected()
    {
        var workspace = WorkspaceTestData.Open();

        Assert.Throws<ArgumentException>(() => workspace.Apply(new SetRuleEdit(default)));
        Assert.False(workspace.HasChanges);
        Assert.False(workspace.CanUndo);
    }
}
