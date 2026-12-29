using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies the chunk payload and its sparse attribute table.</summary>
public sealed class MapChunkTests
{
    /// <summary>A chunk preserves its coordinate, metadata, and layers.</summary>
    [Fact]
    public void Chunk_preserves_its_payload()
    {
        var coord = new ChunkCoord(-2, 3);
        var hash = ContentHash.FromUtf8("chunk payload");
        var ground = CreateUniformLayer(4);
        var fringe = CreateUniformLayer(7);
        var collision = CollisionMask.Empty.WithBlocked(1, 2, true);

        var chunk = new MapChunk(coord, 12, hash, ground, fringe, collision);

        Assert.Equal(coord, chunk.Coord);
        Assert.Equal(12, chunk.Revision);
        Assert.Equal(hash, chunk.Hash);
        Assert.Same(ground, chunk.Ground);
        Assert.Same(fringe, chunk.Fringe);
        Assert.Same(collision, chunk.Collision);
        Assert.Empty(chunk.Attributes);
        Assert.True(chunk.Collision.IsBlocked(1, 2));
    }

    /// <summary>Attributes are sparse and available at the chunk corners.</summary>
    [Fact]
    public void Attributes_are_sparse()
    {
        var attributes = ImmutableDictionary<int, TileAttribute>
            .Empty.Add(0, new TileAttribute { Blocked = true })
            .Add(TileGeometry.TilesPerChunk - 1, new TileAttribute { Light = 2, Trigger = "map.corner" });

        var chunk = MapTestData.CreateChunk(new ChunkCoord(0, 0), attributes);

        Assert.Equal(2, chunk.Attributes.Count);
        Assert.True(chunk.GetAttribute(0).Blocked);
        Assert.Equal(2, chunk.GetAttribute(TileGeometry.TilesPerChunk - 1).Light);
        Assert.Equal("map.corner", chunk.GetAttribute(TileGeometry.TilesPerChunk - 1).Trigger);
    }

    /// <summary>An absent attribute means the tile has no payload.</summary>
    [Fact]
    public void Absent_attribute_is_not_an_empty_payload()
    {
        var chunk = MapTestData.CreateChunk(
            new ChunkCoord(0, 0),
            ImmutableDictionary<int, TileAttribute>.Empty.Add(
                TileGeometry.LocalIndex(3, 4),
                new TileAttribute { Blocked = true }
            )
        );

        Assert.True(chunk.TryGetAttribute(TileGeometry.LocalIndex(3, 4), out var present));
        Assert.True(present.Blocked);
        Assert.False(chunk.TryGetAttribute(TileGeometry.LocalIndex(4, 4), out var absent));
        Assert.Null(absent);
        Assert.Throws<KeyNotFoundException>(() => chunk.GetAttribute(TileGeometry.LocalIndex(4, 4)));
    }

    /// <summary>Attribute lookups reject indices outside the chunk.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(TileGeometry.TilesPerChunk)]
    public void Attribute_lookups_reject_out_of_range_indices(int localIndex)
    {
        var chunk = MapTestData.CreateChunk(new ChunkCoord(0, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => chunk.GetAttribute(localIndex));
        Assert.Throws<ArgumentOutOfRangeException>(() => chunk.TryGetAttribute(localIndex, out _));
    }

    /// <summary>Attribute keys outside the chunk are rejected at construction.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(TileGeometry.TilesPerChunk)]
    public void Attribute_keys_must_be_inside_the_chunk(int localIndex)
    {
        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(localIndex, new TileAttribute());

        Assert.Throws<ArgumentException>(() => MapTestData.CreateChunk(new ChunkCoord(0, 0), attributes));
    }

    /// <summary>Null attribute values are rejected at construction.</summary>
    [Fact]
    public void Attribute_values_cannot_be_null()
    {
        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(0, null!);

        Assert.Throws<ArgumentException>(() => MapTestData.CreateChunk(new ChunkCoord(0, 0), attributes));
    }

    /// <summary>Null layers and masks are rejected.</summary>
    [Fact]
    public void Null_payload_parts_are_rejected()
    {
        var hash = ContentHash.FromUtf8("chunk");

        Assert.Throws<ArgumentNullException>(() =>
            new MapChunk(new ChunkCoord(0, 0), 1, hash, null!, TileLayer.Empty, CollisionMask.Empty)
        );
        Assert.Throws<ArgumentNullException>(() =>
            new MapChunk(new ChunkCoord(0, 0), 1, hash, TileLayer.Empty, null!, CollisionMask.Empty)
        );
        Assert.Throws<ArgumentNullException>(() =>
            new MapChunk(new ChunkCoord(0, 0), 1, hash, TileLayer.Empty, TileLayer.Empty, null!)
        );
    }

    /// <summary>A null attribute table means "no attributes" rather than an error.</summary>
    [Fact]
    public void Null_attribute_table_becomes_empty()
    {
        var chunk = MapTestData.CreateChunk(new ChunkCoord(0, 0), attributes: null);

        Assert.Empty(chunk.Attributes);
        Assert.Empty(chunk.AttributeKeys);
        Assert.Empty(chunk.SortedAttributes);
    }

    /// <summary>Attributes are exposed in ascending local-index order regardless of insertion order.</summary>
    [Fact]
    public void Attributes_are_exposed_in_ascending_order()
    {
        var ascending = ImmutableDictionary<int, TileAttribute>
            .Empty.Add(TileGeometry.LocalIndex(0, 0), new TileAttribute { Blocked = true })
            .Add(TileGeometry.LocalIndex(5, 7), new TileAttribute { Light = 3 })
            .Add(TileGeometry.LocalIndex(31, 31), new TileAttribute { Trigger = "map.exit" });

        var descending = ImmutableDictionary<int, TileAttribute>
            .Empty.Add(TileGeometry.LocalIndex(31, 31), new TileAttribute { Trigger = "map.exit" })
            .Add(TileGeometry.LocalIndex(5, 7), new TileAttribute { Light = 3 })
            .Add(TileGeometry.LocalIndex(0, 0), new TileAttribute { Blocked = true });

        var first = MapTestData.CreateChunk(new ChunkCoord(0, 0), ascending);
        var second = MapTestData.CreateChunk(new ChunkCoord(0, 0), descending);

        int[] expectedKeys = [0, TileGeometry.LocalIndex(5, 7), TileGeometry.LocalIndex(31, 31)];
        Assert.Equal(expectedKeys, first.AttributeKeys);
        Assert.Equal(expectedKeys, second.AttributeKeys);
        Assert.Equal(first.SortedAttributes.Select(pair => pair.Key), second.SortedAttributes.Select(pair => pair.Key));
        Assert.Equal(
            first.SortedAttributes.Select(pair => pair.Value),
            second.SortedAttributes.Select(pair => pair.Value)
        );
        Assert.Equal(first.AttributeKeys, first.SortedAttributes.Select(pair => pair.Key));
    }

    /// <summary>An empty chunk carries no layers, no collision, and no attributes.</summary>
    [Fact]
    public void Empty_chunk_reports_itself_empty()
    {
        var chunk = MapTestData.CreateChunk(new ChunkCoord(-1, -1));

        Assert.True(chunk.IsEmpty);
        Assert.True(chunk.Ground.IsEmpty);
        Assert.True(chunk.Fringe.IsEmpty);
        Assert.Equal(0, chunk.Collision.Count);
        Assert.Empty(chunk.Attributes);
    }

    /// <summary>Any authored payload makes a chunk non-empty.</summary>
    [Fact]
    public void Authored_payload_makes_a_chunk_non_empty()
    {
        var blocked = new MapChunk(
            new ChunkCoord(0, 0),
            1,
            ContentHash.FromUtf8("blocked"),
            TileLayer.Empty,
            TileLayer.Empty,
            CollisionMask.Empty.WithBlocked(0, 0, true)
        );
        var withAttribute = MapTestData.CreateChunk(
            new ChunkCoord(0, 0),
            ImmutableDictionary<int, TileAttribute>.Empty.Add(0, new TileAttribute { Blocked = true })
        );
        var withGround = new MapChunk(
            new ChunkCoord(0, 0),
            1,
            ContentHash.FromUtf8("ground"),
            CreateUniformLayer(1),
            TileLayer.Empty,
            CollisionMask.Empty
        );
        var withFringe = new MapChunk(
            new ChunkCoord(0, 0),
            1,
            ContentHash.FromUtf8("fringe"),
            TileLayer.Empty,
            CreateUniformLayer(1),
            CollisionMask.Empty
        );

        Assert.False(blocked.IsEmpty);
        Assert.False(withAttribute.IsEmpty);
        Assert.False(withGround.IsEmpty);
        Assert.False(withFringe.IsEmpty);
    }

    /// <summary>Builds a complete layer whose asset index is constant.</summary>
    /// <param name="assetIndex">The palette index stored in every tile.</param>
    /// <returns>A complete tile layer.</returns>
    private static TileLayer CreateUniformLayer(ushort assetIndex) =>
        new(
            [.. Enumerable.Repeat(assetIndex, TileLayer.Length)],
            [.. Enumerable.Repeat((ushort)0, TileLayer.Length)],
            [.. Enumerable.Repeat((ushort)0, TileLayer.Length)],
            [.. Enumerable.Repeat(TileFlags.None, TileLayer.Length)]
        );
}
