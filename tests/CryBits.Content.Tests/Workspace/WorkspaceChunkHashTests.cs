using CryBits.Content.Compiler.Maps;
using CryBits.Content.Definitions;
using CryBits.Content.Tests.Validation;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Workspace;

/// <summary>Pins the chunk hash format and verifies map revision stamping.</summary>
public sealed class WorkspaceChunkHashTests
{
    /// <summary>
    /// A fixture draft chunk hash is pinned to the current <see cref="MapChunkCodec"/> format.
    /// </summary>
    /// <remarks>
    /// The workspace hashes chunks with the compiler's canonical codec. A codec version bump changes
    /// every draft chunk hash by design; this literal makes that coupling fail loudly instead of
    /// drifting silently. Update it together with the codec version and a migration note.
    /// </remarks>
    [Fact]
    public void Fixture_chunk_hash_is_pinned()
    {
        var workspace = WorkspaceTestData.Open();

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var chunk = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal(
            "e4ea8300179d65f26f1f6455f3991b1867ffa5dd8233b46adf6b8880a99e6c0e",
            chunk.Hash.ToHex());
    }

    /// <summary>An implicitly created chunk carries the owning map revision.</summary>
    [Fact]
    public void Implicit_chunk_uses_the_map_revision()
    {
        var snapshot = WorkspaceTestData.SnapshotWithMapRevision(7);
        var workspace = ContentWorkspace.Open(snapshot);
        var coord = new ChunkCoord(1, 0);

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                coord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var chunk = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(coord);
        var expected = ContentHash.From(
            MapChunkCodec.Encode(
                chunk.Coord,
                revision: 7,
                chunk.Ground,
                chunk.Fringe,
                chunk.Collision,
                chunk.Attributes));

        Assert.Equal(7, chunk.Revision);
        Assert.Equal(expected, chunk.Hash);
    }

    /// <summary>An edited base chunk is re-stamped with the owning map revision.</summary>
    [Fact]
    public void Edited_chunk_uses_the_map_revision()
    {
        var snapshot = WorkspaceTestData.SnapshotWithMapRevision(9);
        var workspace = ContentWorkspace.Open(snapshot);

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapTileLayer.Ground,
                LocalIndex: 0,
                WorkspaceTestData.Tile()));

        var chunk = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal(9, chunk.Revision);
    }

    /// <summary>A definition document fingerprint is pinned for a known edit.</summary>
    [Fact]
    public void Definition_fingerprint_is_pinned()
    {
        var workspace = WorkspaceTestData.Open();
        var item = workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with
        {
            MaxStack = 5,
        };

        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, item));

        var change = Assert.Single(workspace.Diff().Changes);

        Assert.Equal(
            "b47d93e9c7a4a51c9027286c32fa0aec2357297a4d08bcb1e5342aa2de98be36",
            change.After!.Value.ToHex());
    }

    /// <summary>An equal-content definition instance produces no diff.</summary>
    [Fact]
    public void Equal_content_definition_instances_share_a_fingerprint()
    {
        var workspace = WorkspaceTestData.Open();
        var equalContent = ValidationTestData.CreateItem();

        workspace.Apply(
            new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, equalContent));

        Assert.False(workspace.HasChanges);
        Assert.Empty(workspace.Diff().Changes);
    }

    /// <summary>UI documents compare by identity and payload content, not array identity.</summary>
    [Fact]
    public void Ui_documents_compare_by_content()
    {
        var first = WorkspaceTestData.UiDocument("{\"root\":true}");
        var second = WorkspaceTestData.UiDocument("{\"root\":true}");
        var different = WorkspaceTestData.UiDocument("{\"root\":false}");

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, different);
    }
}
