using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies published map content, its chunk lookup, and manifest validation.</summary>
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

    /// <summary>A null value inside the chunk table is rejected.</summary>
    [Fact]
    public void Null_chunk_values_are_rejected()
    {
        var chunks = ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(new ChunkCoord(0, 0), null!);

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
        Assert.True(content.TryValidateManifest(out var error));
        Assert.Null(error);
        content.ValidateManifest();
    }

    /// <summary>Content whose manifest is derived from its payloads passes validation.</summary>
    [Fact]
    public void Derived_manifest_passes_validation()
    {
        var content = MapTestData.CreateContent(
            MapTestData.MapId,
            MapTestData.CreateChunk(new ChunkCoord(0, 0)),
            MapTestData.CreateChunk(new ChunkCoord(-1, 2)));

        Assert.Equal(2, content.Definition.Chunks.Count);
        Assert.True(content.TryValidateManifest(out var error));
        Assert.Null(error);
    }

    /// <summary>Empty content with an empty manifest is consistent.</summary>
    [Fact]
    public void Empty_manifest_and_payloads_are_consistent()
    {
        var content = MapTestData.CreateContent();

        Assert.True(content.TryValidateManifest(out var error));
        Assert.Null(error);
        content.ValidateManifest();
    }

    /// <summary>A payload without a manifest entry is a manifest mismatch.</summary>
    [Fact]
    public void Payload_without_a_manifest_entry_is_rejected()
    {
        var chunk = MapTestData.CreateChunk(new ChunkCoord(1, 1));
        var content = new MapContent(
            MapTestData.CreateDefinition(),
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(chunk.Coord, chunk));

        // The constructor accepts the streaming shape.
        Assert.Single(content.Chunks);

        Assert.False(content.TryValidateManifest(out var error));
        Assert.Contains("manifest does not list it", error, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => content.ValidateManifest());
    }

    /// <summary>A manifest entry without a payload is a manifest mismatch.</summary>
    [Fact]
    public void Manifest_entry_without_a_payload_is_rejected()
    {
        var coord = new ChunkCoord(-2, 4);
        var definition = MapTestData.CreateDefinition() with
        {
            Chunks = new ChunkIndex([new ChunkEntry(coord, MapTestData.DefaultChunkHash(coord))]),
        };

        var content = new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty);

        Assert.False(content.TryValidateManifest(out var error));
        Assert.Contains("no payload exists", error, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => content.ValidateManifest());
    }

    /// <summary>A payload hash that disagrees with the manifest entry is a mismatch.</summary>
    [Fact]
    public void Hash_mismatch_is_rejected()
    {
        var coord = new ChunkCoord(3, -3);
        var manifestHash = ContentHash.FromUtf8("manifest");
        var payloadHash = ContentHash.FromUtf8("payload");
        var definition = MapTestData.CreateDefinition() with
        {
            Chunks = new ChunkIndex([new ChunkEntry(coord, manifestHash)]),
        };
        var chunk = MapTestData.CreateChunk(coord, hash: payloadHash);
        var content = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coord, chunk));

        Assert.False(content.TryValidateManifest(out var error));
        Assert.Contains("does not match the manifest hash", error, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => content.ValidateManifest());
    }

    /// <summary>An empty payload must be absent from the manifest and the payload lookup.</summary>
    [Fact]
    public void Present_empty_chunk_is_a_manifest_mismatch()
    {
        var coord = new ChunkCoord(0, 0);
        var emptyChunk = MapTestData.CreateChunk(coord);
        var content = new MapContent(
            MapTestData.CreateDefinition(),
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(coord, emptyChunk));

        Assert.True(emptyChunk.IsEmpty);
        Assert.False(content.TryValidateManifest(out var error));
        Assert.NotNull(error);

        var normalized = MapTestData.CreateContent();
        Assert.True(normalized.TryValidateManifest(out var normalizedError));
        Assert.Null(normalizedError);
    }
}
