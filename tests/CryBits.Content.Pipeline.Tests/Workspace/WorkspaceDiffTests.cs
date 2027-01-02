using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Tests.Validation;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies diff granularity, hashes, and stable ordering.</summary>
public sealed class WorkspaceDiffTests
{
    /// <summary>A workspace without changes produces the empty diff.</summary>
    [Fact]
    public void Empty_workspace_has_an_empty_diff()
    {
        var workspace = WorkspaceTestData.Open();

        var diff = workspace.Diff();

        Assert.False(diff.HasChanges);
        Assert.False(diff.HasConflicts);
        Assert.Empty(diff.Changes);
    }

    /// <summary>A definition change reports hashes for the definition path only.</summary>
    [Fact]
    public void Definition_change_reports_hashes()
    {
        var workspace = WorkspaceTestData.Open();
        var item = workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with { MaxStack = 5 };

        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, item));

        var change = Assert.Single(workspace.Diff().Changes);

        Assert.Equal(DocumentPath.Definition(ValidationTestData.ItemId), change.Path);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.NotNull(change.Before);
        Assert.NotNull(change.After);
        Assert.NotEqual(change.Before, change.After);
    }

    /// <summary>A chunk change is reported per chunk and never as a map metadata change.</summary>
    [Fact]
    public void Chunk_change_is_reported_per_chunk()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        var change = Assert.Single(workspace.Diff().Changes);

        Assert.Equal(DocumentPath.Chunk(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord), change.Path);
        Assert.Equal(ChangeKind.Modified, change.Kind);
        Assert.DoesNotContain(workspace.Diff().Changes, static candidate =>
            candidate.Path == DocumentPath.Map(WorkspaceTestData.FirstMapId)
        );
    }

    /// <summary>An implicitly created chunk is reported as added and a removed chunk as removed.</summary>
    [Fact]
    public void Chunk_additions_and_removals_use_the_right_kind()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                new ChunkCoord(1, 0),
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        var added = Assert.Single(workspace.Diff().Changes);
        Assert.Equal(ChangeKind.Added, added.Kind);
        Assert.Null(added.Before);
        Assert.NotNull(added.After);

        workspace.RevertAll();
        workspace.Apply(new RemoveChunkEdit(WorkspaceTestData.FirstMapId, WorkspaceTestData.ChunkCoord));

        var removed = Assert.Single(workspace.Diff().Changes);
        Assert.Equal(ChangeKind.Removed, removed.Kind);
        Assert.NotNull(removed.Before);
        Assert.Null(removed.After);
    }

    /// <summary>Localization entries diff as added, modified, and removed documents.</summary>
    [Fact]
    public void Localization_changes_are_document_changes()
    {
        var workspace = WorkspaceTestData.Open();
        var newKey = new LocalizationKey("item.workspace.name");

        workspace.Apply(new SetLocalizationEdit("en", ValidationTestData.ItemNameKey, "Renamed"));
        Assert.Equal(
            ChangeKind.Modified,
            Assert
                .Single(workspace.Diff().Changes, change =>
                    change.Path == DocumentPath.Localization("en", ValidationTestData.ItemNameKey)
                )
                .Kind
        );

        workspace.Apply(new SetLocalizationEdit("en", ValidationTestData.ItemNameKey, Value: null));
        Assert.Equal(
            ChangeKind.Removed,
            Assert
                .Single(workspace.Diff().Changes, change =>
                    change.Path == DocumentPath.Localization("en", ValidationTestData.ItemNameKey)
                )
                .Kind
        );

        workspace.Apply(new SetLocalizationEdit("en", newKey, "Workspace"));
        Assert.Equal(
            ChangeKind.Added,
            Assert
                .Single(workspace.Diff().Changes, change => change.Path == DocumentPath.Localization("en", newKey))
                .Kind
        );

        workspace.Apply(new SetLocalizationEdit("en", newKey, Value: null));
        Assert.DoesNotContain(workspace.Diff().Changes, change =>
            change.Path == DocumentPath.Localization("en", newKey)
        );
    }

    /// <summary>Changes are ordered by document path and repeated diffs are identical.</summary>
    [Fact]
    public void Changes_are_stably_ordered()
    {
        var workspace = WorkspaceTestData.Open();
        var item = workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with { MaxStack = 5 };
        var key = new LocalizationKey("item.workspace.name");

        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Apply(new SetLocalizationEdit("en", key, "Workspace"));
        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );
        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, item));

        var paths = workspace.Diff().Changes.Select(static change => change.Path).ToArray();
        var sorted = paths.ToArray();
        Array.Sort(sorted);

        Assert.Equal(sorted, paths);
        Assert.Equal(paths, workspace.Diff().Changes.Select(static change => change.Path).ToArray());
        Assert.Equal(4, paths.Length);
    }

    /// <summary>The dirty documents and the diff documents describe the same changes.</summary>
    [Fact]
    public void Dirty_documents_match_the_diff()
    {
        var workspace = WorkspaceTestData.Open();
        workspace.Apply(new SetRuleEdit(WorkspaceTestData.Rules(1500)));
        workspace.Apply(new SetLocalizationEdit("en", new LocalizationKey("item.workspace.name"), "Workspace"));

        Assert.Equal(
            workspace.DirtyDocuments.ToArray(),
            workspace.Diff().Changes.Select(static change => change.Path).ToArray()
        );
    }
}
