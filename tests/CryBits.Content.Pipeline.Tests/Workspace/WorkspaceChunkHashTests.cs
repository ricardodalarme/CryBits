using System.Collections.Immutable;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Tests.Validation;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Workspace;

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
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        var chunk = workspace
            .BuildDraftSnapshot()
            .Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal("b2db4d476a619902e9f2cfed796272d58936574effe1890030249c599ebab08b", chunk.Hash.ToHex());
    }

    /// <summary>An implicitly created chunk carries the owning map revision.</summary>
    [Fact]
    public void Implicit_chunk_uses_the_map_revision()
    {
        var snapshot = WorkspaceTestData.SnapshotWithMapRevision(7);
        var workspace = new ProjectSession(snapshot);
        var coord = new ChunkCoord(1, 0);

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                coord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        var chunk = workspace.BuildDraftSnapshot().Maps.Get(WorkspaceTestData.FirstMapId).GetChunk(coord);
        var expected = ContentHash.From(
            MapChunkCodec.Encode(
                chunk.Coord,
                revision: 7,
                Tiles(chunk.Layer(MapLayer.Defaults[0].Id), chunk.Layer(MapLayer.Defaults[1].Id)),
                chunk.Collision,
                chunk.Attributes
            )
        );

        Assert.Equal(7, chunk.Revision);
        Assert.Equal(expected, chunk.Hash);
    }

    /// <summary>An edited base chunk is re-stamped with the owning map revision.</summary>
    [Fact]
    public void Edited_chunk_uses_the_map_revision()
    {
        var snapshot = WorkspaceTestData.SnapshotWithMapRevision(9);
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(
            new SetTileEdit(
                WorkspaceTestData.FirstMapId,
                WorkspaceTestData.ChunkCoord,
                MapLayer.Defaults[0].Id,
                LocalIndex: 0,
                WorkspaceTestData.Tile()
            )
        );

        var chunk = workspace
            .BuildDraftSnapshot()
            .Maps.Get(WorkspaceTestData.FirstMapId)
            .GetChunk(WorkspaceTestData.ChunkCoord);

        Assert.Equal(9, chunk.Revision);
    }

    /// <summary>A definition document fingerprint is pinned for a known edit.</summary>
    [Fact]
    public void Definition_fingerprint_is_pinned()
    {
        var workspace = WorkspaceTestData.Open();
        var item = workspace.BaseSnapshot.Definitions.Items.Get(ValidationTestData.ItemId) with { MaxStack = 5 };

        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, item));

        var change = Assert.Single(workspace.Diff().Changes);

        Assert.Equal("dc4a8d5fccd3ea0c1c41cb17834f59ce19a09e656da8144bb1d077de5d8016ce", change.After!.Value.ToHex());
    }

    /// <summary>An equal-content definition instance produces no diff.</summary>
    [Fact]
    public void Equal_content_definition_instances_share_a_fingerprint()
    {
        var workspace = WorkspaceTestData.Open();
        var equalContent = ValidationTestData.CreateItem();

        workspace.Apply(new UpdateDefinitionEdit<ItemDefinition>(ValidationTestData.ItemId, equalContent));

        Assert.False(workspace.HasChanges);
        Assert.Empty(workspace.Diff().Changes);
    }

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles(TileLayer ground, TileLayer? fringe = null) =>
        ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(MapLayer.Defaults[0].Id, ground)
            .Add(MapLayer.Defaults[1].Id, fringe ?? TileLayer.Empty);
}
