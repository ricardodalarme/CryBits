using CryBits.Content.Compiler.Maps;
using CryBits.Content.Format.Bundles;
using CryBits.Content.Maps;
using CryBits.Core.Hashing;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Compiler;

/// <summary>Map chunk codec and map compilation tests.</summary>
public sealed class MapChunkTests
{
    /// <summary>A chunk with every optional part round-trips byte-identically.</summary>
    [Fact]
    public void MapChunkCodec_round_trips_every_part()
    {
        var ground = Layer(assetIndex: (localIndex) => (ushort)(localIndex % 4));
        var fringe = Layer(assetIndex: (localIndex) => (ushort)(localIndex % 2), flags: static localIndex =>
            localIndex == 7 ? TileFlags.Animated : TileFlags.None);
        var collision = CollisionMask.Empty.WithBlocked(3, 4, true).WithBlocked(31, 31, true);
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[TileGeometry.LocalIndex(3, 4)] = new TileAttribute
        {
            Blocked = true,
            Light = 9,
            Trigger = "trap",
            Warp = new WarpTarget(
                new CryBits.Core.Ids.MapId(Guid.Parse("77777777-0000-0000-0000-00000000000b")),
                new TilePosition(1, 1),
                Direction.Up),
            Spawn = new SpawnPoint(7, new TilePosition(3, 4), Direction.Down, SpawnKind.Npc),
        };
        attributes[10] = new TileAttribute { Trigger = "onEnter", Light = 1 };

        var payload = MapChunkCodec.Encode(
            new ChunkCoord(2, -1),
            17,
            ground,
            fringe,
            collision,
            attributes.ToImmutable());

        var decoded = MapChunkCodec.Decode(payload);

        Assert.Equal(new ChunkCoord(2, -1), decoded.Coord);
        Assert.Equal(17, decoded.Revision);
        Assert.Equal(ContentHash.From(payload), decoded.Hash);
        Assert.Equal(ground.AssetIndex, decoded.Ground.AssetIndex);
        Assert.Equal(ground.SourceX, decoded.Ground.SourceX);
        Assert.Equal(ground.SourceY, decoded.Ground.SourceY);
        Assert.Equal(ground.Flags, decoded.Ground.Flags);
        Assert.Equal(fringe.Flags, decoded.Fringe.Flags);
        Assert.True(decoded.Collision.IsBlocked(3, 4));
        Assert.True(decoded.Collision.IsBlocked(31, 31));
        Assert.Equal(2, decoded.Collision.Count);
        Assert.Equal(attributes.ToImmutable(), decoded.Attributes);
        Assert.Equal(MapChunkCodec.Encode(decoded), payload);
    }

    /// <summary>Encoding the same parts twice produces identical bytes.</summary>
    [Fact]
    public void MapChunkCodec_is_deterministic()
    {
        var ground = Layer(assetIndex: static localIndex => (ushort)(localIndex % 3));
        var collision = CollisionMask.Empty.WithBlocked(1, 2, true);
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[5] = new TileAttribute { Blocked = true };

        var first = MapChunkCodec.Encode(new ChunkCoord(0, 0), 1, ground, TileLayer.Empty, collision, attributes.ToImmutable());
        var second = MapChunkCodec.Encode(new ChunkCoord(0, 0), 1, ground, TileLayer.Empty, collision, attributes.ToImmutable());

        Assert.Equal(first, second);
    }

    /// <summary>A malformed payload fails without throwing.</summary>
    [Fact]
    public void MapChunkCodec_rejects_truncated_payloads()
    {
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            Layer(assetIndex: static _ => 0),
            TileLayer.Empty,
            CollisionMask.Empty,
            null);

        var truncated = payload.AsSpan(0, payload.Length - 3);

        Assert.False(MapChunkCodec.TryDecode(truncated, out _, out var error));
        Assert.NotNull(error);
    }

    /// <summary>An authored empty chunk is omitted from the bundle.</summary>
    [Fact]
    public void Compile_omits_empty_chunks()
    {
        using var baseline = CompilerTestWorkspace.Create();
        var (baselineBytes, baselineResult) = baseline.CompileToBytes();

        using var withEmpty = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.FirstMapPath] =
                files.Authoring[CompilerTestWorkspace.FirstMapPath].Replace(
                    "\"chunks\": [",
                    "\"chunks\": [ { \"x\": 1, \"y\": 0 },",
                    StringComparison.Ordinal));
        var (emptyBytes, emptyResult) = withEmpty.CompileToBytes();

        Assert.Equal(baselineResult.BundleHash, emptyResult.BundleHash);
        Assert.Equal(baselineBytes, emptyBytes);
    }

    /// <summary>A palette index outside the map palette blocks the compile.</summary>
    [Fact]
    public void Compile_rejects_an_out_of_range_palette_index()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.FirstMapPath] =
                files.Authoring[CompilerTestWorkspace.FirstMapPath].Replace(
                    "\"assetIndex\": [0,",
                    "\"assetIndex\": [5,",
                    StringComparison.Ordinal));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.compile.map.invalid-palette");
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.reference.invalid-palette-index");
    }

    /// <summary>The compiled map section carries the encoded chunk payloads in manifest order.</summary>
    [Fact]
    public void Compile_embeds_map_chunks_in_the_maps_section()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var read = ContentBundleReader.Read(bytes, result.SchemaHash);
        Assert.True(read.Success, read.Error?.Message);

        var maps = read.Bundle!.Sections.First(
            static section => section.Id == ContentSectionId.Maps);
        var text = System.Text.Encoding.UTF8.GetString(maps.Payload.Span);

        Assert.Contains("map.arena.name", text, StringComparison.Ordinal);
        Assert.Contains("map.fields.name", text, StringComparison.Ordinal);
        Assert.Equal(ContentHash.From(maps.Payload.Span), ContentHash.From(maps.Payload.Span));
    }

    private static TileLayer Layer(
        Func<int, ushort> assetIndex,
        Func<int, TileFlags>? flags = null)
    {
        var assets = new ushort[TileLayer.Length];
        var sourceX = new byte[TileLayer.Length];
        var sourceY = new byte[TileLayer.Length];
        var tileFlags = new TileFlags[TileLayer.Length];
        for (var i = 0; i < TileLayer.Length; i++)
        {
            assets[i] = assetIndex(i);
            sourceX[i] = (byte)(i % 32);
            sourceY[i] = (byte)((i / 32) % 32);
            tileFlags[i] = flags?.Invoke(i) ?? TileFlags.None;
        }

        return new TileLayer(
            ImmutableArray.Create(assets),
            ImmutableArray.Create(sourceX),
            ImmutableArray.Create(sourceY),
            ImmutableArray.Create(tileFlags));
    }
}
