using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies draft materialization, catalog sharing, canonical chunks, and determinism.</summary>
public sealed class WorkspaceMaterializationTests
{
    /// <summary>A draft with no changes is the base snapshot itself.</summary>
    [Fact]
    public void Empty_draft_returns_the_base_snapshot()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);

        Assert.Same(baseSnapshot, workspace.BuildDraftSnapshot());
        Assert.Equal(baseSnapshot.Revision, workspace.DraftRevision);
    }

    /// <summary>Untouched catalogs, maps, assets, and localization keep the base instances.</summary>
    [Fact]
    public void Untouched_documents_share_base_instances()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var draft = workspace.BuildDraftSnapshot();

        Assert.Same(baseSnapshot.Definitions.Classes, draft.Definitions.Classes);
        Assert.Same(baseSnapshot.Definitions.Items, draft.Definitions.Items);
        Assert.Same(baseSnapshot.Definitions.Npcs, draft.Definitions.Npcs);
        Assert.Same(baseSnapshot.Definitions.Shops, draft.Definitions.Shops);
        Assert.Same(baseSnapshot.Definitions.Tilesets, draft.Definitions.Tilesets);
        Assert.Same(baseSnapshot.Maps.Get(ValidationTestData.SecondMapId), draft.Maps.Get(ValidationTestData.SecondMapId));
        Assert.Same(baseSnapshot.Assets, draft.Assets);
        Assert.Same(baseSnapshot.Localization, draft.Localization);
        Assert.NotSame(baseSnapshot.Maps.Get(WorkspaceTestData.FirstMapId), draft.Maps.Get(WorkspaceTestData.FirstMapId));
        Assert.Equal(baseSnapshot.Revision, draft.Revision);
    }

    /// <summary>Editing one definition kind rebuilds only that catalog.</summary>
    [Fact]
    public void Edited_definition_kind_rebuilds_one_catalog()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);
        var item = WorkspaceTestData.NewItem(ValidationTestData.ItemNameKey);

        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(item));

        var draft = workspace.BuildDraftSnapshot();

        Assert.NotSame(baseSnapshot.Definitions.Items, draft.Definitions.Items);
        Assert.Same(baseSnapshot.Definitions.Classes, draft.Definitions.Classes);
        Assert.Same(baseSnapshot.Definitions.Npcs, draft.Definitions.Npcs);
        Assert.Same(baseSnapshot.Definitions.Shops, draft.Definitions.Shops);
        Assert.Same(baseSnapshot.Definitions.Tilesets, draft.Definitions.Tilesets);
        Assert.Equal(baseSnapshot.Definitions.Items.Count + 1, draft.Definitions.Items.Count);
    }

    /// <summary>Editing a dialogue or quest rebuilds only that definition catalog.</summary>
    [Fact]
    public void Dialogue_and_quest_edits_rebuild_only_their_catalogs()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);
        var newDialogueId = new ContentId<DialogueDefinition>(
            Guid.Parse("44444444-0000-4000-8000-000000000044"));
        var dialogue = ValidationTestData.CreateDialogue() with { Id = newDialogueId };
        var quest = ValidationTestData.CreateQuest() with { Experience = 75 };

        workspace.Apply(new AddDefinitionEdit<DialogueDefinition>(dialogue));
        workspace.Apply(new UpdateDefinitionEdit<QuestDefinition>(ValidationTestData.QuestId, quest));

        var draft = workspace.BuildDraftSnapshot();

        Assert.NotSame(
            baseSnapshot.Definitions.Get<DialogueDefinition>(),
            draft.Definitions.Get<DialogueDefinition>());
        Assert.NotSame(
            baseSnapshot.Definitions.Get<QuestDefinition>(),
            draft.Definitions.Get<QuestDefinition>());
        Assert.Contains(
            draft.Definitions.Get<DialogueDefinition>().Items,
            candidate => candidate.Id == newDialogueId);
        Assert.Equal(
            75,
            draft.Definitions.Get<QuestDefinition>().Items.Single(candidate => candidate.Id == ValidationTestData.QuestId).Experience);
        Assert.Same(baseSnapshot.Definitions.Classes, draft.Definitions.Classes);
        Assert.Same(baseSnapshot.Definitions.Items, draft.Definitions.Items);
        Assert.Same(baseSnapshot.Definitions.Npcs, draft.Definitions.Npcs);
        Assert.Same(baseSnapshot.Definitions.Shops, draft.Definitions.Shops);
        Assert.Same(baseSnapshot.Definitions.Tilesets, draft.Definitions.Tilesets);
    }

    /// <summary>A chunk edit rebuilds one map and shares every other map instance.</summary>
    [Fact]
    public void Chunk_edit_rebuilds_one_map()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var workspace = ContentWorkspace.Open(baseSnapshot);
        var mapId = ValidationTestData.FirstMapId;

        workspace.Apply(
            new SetTileEdit(
                mapId,
                new ChunkCoord(0, 0),
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var draft = workspace.BuildDraftSnapshot();
        var draftMap = draft.Maps.Get(mapId);
        var baseMap = baseSnapshot.Maps.Get(mapId);

        Assert.NotSame(baseMap, draftMap);
        Assert.NotSame(baseMap.GetChunk(new ChunkCoord(0, 0)), draftMap.GetChunk(new ChunkCoord(0, 0)));
        Assert.Equal(baseMap.Chunks.Count, draftMap.Chunks.Count);
        Assert.Equal(baseMap.Definition.Spawns, draftMap.Definition.Spawns);
        Assert.Equal(baseMap.Definition.Npcs, draftMap.Definition.Npcs);
        Assert.Equal(baseMap.Definition.Warps, draftMap.Definition.Warps);
        Assert.Equal(
            baseMap.Definition.AssetPalette.ToArray(),
            draftMap.Definition.AssetPalette.ToArray());
    }

    /// <summary>The draft map manifest matches the payloads and keeps them in coordinate order.</summary>
    [Fact]
    public void Draft_manifest_is_canonical_and_matches_payloads()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                new ChunkCoord(1, 0),
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                new ChunkCoord(0, 0),
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var map = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId);

        Assert.True(map.TryValidateManifest(out var error), error);
        Assert.Equal(2, map.Definition.Chunks.Count);

        var previous = new ChunkCoord(int.MinValue, int.MinValue);
        foreach (var entry in map.Definition.Chunks.All)
        {
            Assert.True(
                entry.Coord.X > previous.X ||
                (entry.Coord.X == previous.X && entry.Coord.Y > previous.Y));
            Assert.Equal(entry.Hash, map.GetChunk(entry.Coord).Hash);
            previous = entry.Coord;
        }
    }

    /// <summary>Apply order does not change the diff, the chunk hashes, or the map documents.</summary>
    [Fact]
    public void Apply_order_does_not_change_the_result()
    {
        var first = WorkspaceTestData.Open();
        var second = WorkspaceTestData.Open();
        var mapId = WorkspaceTestData.FirstMapId;
        var key = new LocalizationKey("item.workspace.name");
        var spawn = new SpawnPoint(2, new TilePosition(20, 20), Direction.Down, SpawnKind.Player);

        first.Apply(
            new SetTileEdit(mapId, WorkspaceTestData.ChunkCoord, MapTileLayer.Ground, 0, WorkspaceTestData.Tile()));
        first.Apply(new AddSpawnEdit(mapId, spawn));
        first.Apply(new SetLocalizationEdit("en", key, "Workspace"));

        second.Apply(new SetLocalizationEdit("en", key, "Workspace"));
        second.Apply(new AddSpawnEdit(mapId, spawn));
        second.Apply(
            new SetTileEdit(mapId, WorkspaceTestData.ChunkCoord, MapTileLayer.Ground, 0, WorkspaceTestData.Tile()));

        Assert.Equal(first.Diff().Changes.ToArray(), second.Diff().Changes.ToArray());

        var firstDraft = first.BuildDraftSnapshot();
        var secondDraft = second.BuildDraftSnapshot();
        var firstMap = firstDraft.Maps.Get(mapId);
        var secondMap = secondDraft.Maps.Get(mapId);

        Assert.Equal(
            firstMap.GetChunk(WorkspaceTestData.ChunkCoord).Hash,
            secondMap.GetChunk(WorkspaceTestData.ChunkCoord).Hash);
        Assert.Equal(firstMap.Definition.Spawns.ToArray(), secondMap.Definition.Spawns.ToArray());
        Assert.Equal(firstMap.Definition.Chunks.Count, secondMap.Definition.Chunks.Count);
        Assert.Equal(firstDraft.Localization.Get(key), secondDraft.Localization.Get(key));
    }

    /// <summary>Painting a chunk back to empty removes it from the manifest and payloads.</summary>
    [Fact]
    public void Empty_chunk_is_removed_from_the_manifest()
    {
        var workspace = WorkspaceTestData.Open();
        var coord = new ChunkCoord(1, 0);

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                coord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));
        Assert.True(
            workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
                .Definition.Chunks.Contains(coord));

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                coord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                Value: default));

        var map = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId);
        Assert.False(map.Definition.Chunks.Contains(coord));
        Assert.False(map.TryGetChunk(coord, out _));
        Assert.False(workspace.HasChanges);
    }

    /// <summary>A base snapshot with changes requires a draft revision before materialization.</summary>
    [Fact]
    public void Empty_base_requires_an_assigned_draft_revision()
    {
        var key = new LocalizationKey("item.workspace.name");
        var workspace = ContentWorkspace.Open(ContentSnapshot.Empty);
        workspace.Apply(new SetLocalizationEdit("en", key, "Workspace"));

        Assert.Throws<InvalidOperationException>(() => workspace.BuildDraftSnapshot());

        workspace.AssignDraftRevision(WorkspaceTestData.CandidateRevision);

        var draft = workspace.BuildDraftSnapshot();
        Assert.Equal(WorkspaceTestData.CandidateRevision, draft.Revision);
        Assert.Equal(ContentSchemaVersion.Current, draft.SchemaVersion);
        Assert.Equal("Workspace", draft.Localization.Get(key));
    }

    /// <summary>The base snapshot and its catalogs are never mutated by edits.</summary>
    [Fact]
    public void Base_snapshot_is_never_mutated()
    {
        var baseSnapshot = WorkspaceTestData.Snapshot();
        var itemCount = baseSnapshot.Definitions.Items.Count;
        var firstMap = baseSnapshot.Maps.Get(ValidationTestData.FirstMapId);
        var firstChunk = firstMap.GetChunk(WorkspaceTestData.ChunkCoord);
        var item = baseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId);
        var workspace = ContentWorkspace.Open(baseSnapshot);

        workspace.Apply(new AddDefinitionEdit<ItemDefinition>(
            WorkspaceTestData.NewItem(ValidationTestData.ItemNameKey)));
        workspace.Apply(new RemoveChunkEdit(ValidationTestData.FirstMapId, WorkspaceTestData.ChunkCoord));
        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));

        Assert.Equal(itemCount, baseSnapshot.Definitions.Items.Count);
        Assert.Same(firstMap, baseSnapshot.Maps.Get(ValidationTestData.FirstMapId));
        Assert.Same(firstChunk, baseSnapshot.Maps.Get(ValidationTestData.FirstMapId).GetChunk(WorkspaceTestData.ChunkCoord));
        Assert.Same(item, baseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId));
        Assert.Equal(1000, baseSnapshot.Rules.Loot.GlobalChanceMultiplierPerMille);
    }
}
