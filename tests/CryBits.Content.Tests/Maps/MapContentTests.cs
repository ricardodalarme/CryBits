using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies published map content and its chunk lookup.</summary>
public sealed class MapContentTests
{
    /// <summary>Content exposes its definition and present chunks.</summary>
    [Fact]
    public void Content_exposes_definition_and_chunks()
    {
        var origin = MapTestData.CreateChunk(new ChunkCoord(0, 0));
        var negative = MapTestData.CreateChunk(new ChunkCoord(-1, -1));
        var content = MapTestData.CreateContent(MapTestData.MapId, origin, negative);

        Assert.Equal(MapTestData.MapId, content.Definition.Id);
        Assert.Equal(2, content.Chunks.Count);
        Assert.Same(origin, content.GetChunk(new ChunkCoord(0, 0)));
        Assert.Same(negative, content.GetChunk(new ChunkCoord(-1, -1)));
    }

    /// <summary>Empty chunks are absent, so lookup reports them as missing.</summary>
    [Fact]
    public void Absent_chunks_are_reported_as_missing()
    {
        var content = MapTestData.CreateContent();

        Assert.Empty(content.Chunks);
        Assert.False(content.TryGetChunk(new ChunkCoord(0, 0), out var chunk));
        Assert.Null(chunk);
        Assert.Throws<KeyNotFoundException>(() => content.GetChunk(new ChunkCoord(0, 0)));
    }

    /// <summary>A chunk key must match the coordinate stored on the chunk.</summary>
    [Fact]
    public void Chunk_key_must_match_the_chunk_coordinate()
    {
        var chunk = MapTestData.CreateChunk(new ChunkCoord(1, 0));
        var chunks = ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(new ChunkCoord(0, 0), chunk);

        Assert.Throws<ArgumentException>(() => new MapContent(MapTestData.CreateDefinition(), chunks));
    }

    /// <summary>Null definitions and chunk tables are rejected.</summary>
    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => new MapContent(null!, ImmutableDictionary<ChunkCoord, MapChunk>.Empty));
        Assert.Throws<ArgumentNullException>(
            () => new MapContent(MapTestData.CreateDefinition(), null!));
    }

    /// <summary>Chunk hashes remain addressable through the definition manifest.</summary>
    [Fact]
    public void Manifest_and_payloads_share_coordinates()
    {
        var entry = new ChunkEntry(new ChunkCoord(-1, -1), ContentHash.FromUtf8("manifest chunk"));
        var definition = MapTestData.CreateDefinition() with { Chunks = new ChunkIndex([entry]) };
        var chunk = new MapChunk(
            entry.Coord,
            1,
            entry.Hash,
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty);
        var content = new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(entry.Coord, chunk));

        Assert.True(content.Definition.Chunks.TryGet(entry.Coord, out var hash));
        Assert.Equal(entry.Hash, hash);
        Assert.Equal(entry.Hash, content.GetChunk(entry.Coord).Hash);
    }
}
