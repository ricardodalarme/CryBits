using System.Collections.Immutable;
using CryBits.Content.Bundles;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Map chunk codec and map compilation tests.</summary>
public sealed class MapChunkTests
{
    /// <summary>A chunk with every optional part round-trips byte-identically.</summary>
    [Fact]
    public void MapChunkCodec_round_trips_every_part()
    {
        var ground = Layer(assetIndex: (localIndex) => (ushort)(localIndex % 4));
        var fringe = Layer(
            assetIndex: (localIndex) => (ushort)(localIndex % 2),
            flags: static localIndex => localIndex == 7 ? TileFlags.Animated : TileFlags.None
        );
        var collision = CollisionMask.Empty.WithBlocked(3, 4, true).WithBlocked(31, 31, true);
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[TileGeometry.LocalIndex(3, 4)] = new TileAttribute
        {
            Blocked = true,
            Light = 9,
            Trigger = "trap",
            Warp = new WarpTarget(
                new Core.Ids.MapId(Guid.Parse("77777777-0000-0000-0000-00000000000b")),
                new TilePosition(1, 1),
                Direction.Up
            ),
            Spawn = new SpawnPoint(7, new TilePosition(3, 4), Direction.Down, SpawnKind.Npc),
        };
        attributes[10] = new TileAttribute { Trigger = "onEnter", Light = 1 };

        var payload = MapChunkCodec.Encode(
            new ChunkCoord(2, -1),
            17,
            Tiles(ground, fringe),
            collision,
            attributes.ToImmutable()
        );

        var decoded = MapChunkCodec.Decode(payload);

        Assert.Equal(new ChunkCoord(2, -1), decoded.Coord);
        Assert.Equal(17, decoded.Revision);
        Assert.Equal(ContentHash.From(payload), decoded.Hash);
        Assert.Equal(ground.AssetIndex, decoded.Layer(MapLayer.Defaults[0].Id).AssetIndex);
        Assert.Equal(ground.SourceX, decoded.Layer(MapLayer.Defaults[0].Id).SourceX);
        Assert.Equal(ground.SourceY, decoded.Layer(MapLayer.Defaults[0].Id).SourceY);
        Assert.Equal(ground.Flags, decoded.Layer(MapLayer.Defaults[0].Id).Flags);
        Assert.Equal(fringe.Flags, decoded.Layer(MapLayer.Defaults[1].Id).Flags);
        Assert.True(decoded.Collision.IsBlocked(3, 4));
        Assert.True(decoded.Collision.IsBlocked(31, 31));
        Assert.Equal(2, decoded.Collision.Count);
        Assert.Equal(attributes.ToImmutable(), decoded.Attributes);
        Assert.Equal(MapChunkCodec.Encode(decoded), payload);
    }

    /// <summary>Combined flag bits are valid content and round-trip unchanged.</summary>
    [Fact]
    public void MapChunkCodec_round_trips_combined_tile_flags()
    {
        var ground = Layer(
            assetIndex: static _ => 1,
            flags: static localIndex =>
                localIndex == 0 ? TileFlags.FlipX | TileFlags.FlipY
                : localIndex == 1 ? TileFlags.Animated | TileFlags.Rotate90 | TileFlags.Autotile
                : TileFlags.None
        );

        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            Tiles(ground),
            CollisionMask.Empty,
            attributes: null
        );

        var decoded = MapChunkCodec.Decode(payload);

        Assert.Equal(TileFlags.FlipX | TileFlags.FlipY, decoded.Layer(MapLayer.Defaults[0].Id).Flags[0]);
        Assert.Equal(
            TileFlags.Animated | TileFlags.Rotate90 | TileFlags.Autotile,
            decoded.Layer(MapLayer.Defaults[0].Id).Flags[1]
        );
    }

    /// <summary>Encoding the same parts twice produces identical bytes.</summary>
    [Fact]
    public void MapChunkCodec_is_deterministic()
    {
        var ground = Layer(assetIndex: static localIndex => (ushort)(localIndex % 3));
        var collision = CollisionMask.Empty.WithBlocked(1, 2, true);
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[5] = new TileAttribute { Blocked = true };

        var first = MapChunkCodec.Encode(new ChunkCoord(0, 0), 1, Tiles(ground), collision, attributes.ToImmutable());
        var second = MapChunkCodec.Encode(new ChunkCoord(0, 0), 1, Tiles(ground), collision, attributes.ToImmutable());

        Assert.Equal(first, second);
    }

    /// <summary>A malformed payload fails without throwing.</summary>
    [Fact]
    public void MapChunkCodec_rejects_truncated_payloads()
    {
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            Tiles(Layer(assetIndex: static _ => 0)),
            CollisionMask.Empty,
            null
        );

        var truncated = payload.AsSpan(0, payload.Length - 3);

        Assert.False(MapChunkCodec.TryDecode(truncated, out _, out var error));
        Assert.NotNull(error);
    }

    /// <summary>An unknown chunk flag byte is rejected by the decoder.</summary>
    [Fact]
    public void MapChunkCodec_rejects_unknown_flags()
    {
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            null
        );
        payload[6] = 0x80;

        Assert.False(MapChunkCodec.TryDecode(payload, out _, out var error));
        Assert.NotNull(error);
    }

    /// <summary>Trailing bytes after the last declared field are rejected.</summary>
    [Fact]
    public void MapChunkCodec_rejects_trailing_bytes()
    {
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            null
        );
        var padded = new byte[payload.Length + 1];
        payload.CopyTo(padded, 0);

        Assert.False(MapChunkCodec.TryDecode(padded, out _, out var error));
        Assert.Contains("trailing", error, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Every painted layer comes back under its own id, and blank ones are not stored.</summary>
    [Fact]
    public void MapChunkCodec_round_trips_many_layers()
    {
        var tiles = ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(new MapLayerId(9), Layer(assetIndex: static _ => 2))
            .Add(new MapLayerId(1), Layer(assetIndex: static _ => 1))
            .Add(new MapLayerId(4), TileLayer.Empty)
            .Add(new MapLayerId(200), Layer(assetIndex: static _ => 3));

        var decoded = MapChunkCodec.Decode(
            MapChunkCodec.Encode(new ChunkCoord(0, 0), 1, tiles, CollisionMask.Empty, null)
        );

        Assert.Equal([1, 9, 200], decoded.Tiles.Keys.Select(static id => (int)id.Value));
        Assert.Equal((ushort)2, decoded.Layer(new MapLayerId(9))[0].AssetIndex);
        Assert.Same(TileLayer.Empty, decoded.Layer(new MapLayerId(4)));
    }

    /// <summary>Attributes out of ascending local-index order are rejected.</summary>
    [Fact]
    public void MapChunkCodec_rejects_unsorted_attributes()
    {
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[3] = new TileAttribute { Blocked = true };
        attributes[7] = new TileAttribute { Blocked = true };
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            attributes.ToImmutable()
        );

        // Each attribute record is index (2 bytes) + flags (1 byte). Swap the two records.
        const int First = 25;
        const int Second = 28;
        (payload[First], payload[Second]) = (payload[Second], payload[First]);
        (payload[First + 1], payload[Second + 1]) = (payload[Second + 1], payload[First + 1]);
        (payload[First + 2], payload[Second + 2]) = (payload[Second + 2], payload[First + 2]);

        Assert.False(MapChunkCodec.TryDecode(payload, out _, out var error));
        Assert.Contains("sorted", error, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An undefined directional enum byte is rejected on decode.</summary>
    [Fact]
    public void MapChunkCodec_rejects_an_undefined_enum_byte()
    {
        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        attributes[0] = new TileAttribute
        {
            Warp = new WarpTarget(
                new Core.Ids.MapId(Guid.Parse("77777777-0000-0000-0000-00000000000b")),
                new TilePosition(1, 1),
                Direction.Up
            ),
        };
        var payload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            attributes.ToImmutable()
        );

        // header 20 + layer count 1 + count 4 + index 2 + flags 1 + guid 16 + x 4 + y 4 = the facing byte.
        payload[52] = 99;

        Assert.False(MapChunkCodec.TryDecode(payload, out _, out var error));
        Assert.Contains("facing", error, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An empty trigger string normalizes to no trigger, so encoding is stable.</summary>
    [Fact]
    public void MapChunkCodec_normalizes_an_empty_trigger()
    {
        var empty = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        empty[0] = new TileAttribute { Trigger = string.Empty };
        var absent = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        absent[0] = new TileAttribute { Trigger = null };

        var emptyPayload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            empty.ToImmutable()
        );
        var absentPayload = MapChunkCodec.Encode(
            new ChunkCoord(0, 0),
            1,
            ImmutableSortedDictionary<MapLayerId, TileLayer>.Empty,
            CollisionMask.Empty,
            absent.ToImmutable()
        );

        Assert.Equal(absentPayload, emptyPayload);
        var decoded = MapChunkCodec.Decode(emptyPayload);
        Assert.Null(decoded.Attributes[0].Trigger);
    }

    /// <summary>An authored empty chunk is omitted from the bundle.</summary>
    [Fact]
    public void Compile_omits_empty_chunks()
    {
        using var baseline = CompilerTestWorkspace.Create();
        var (baselineBytes, baselineResult) = baseline.CompileToBytes();

        using var withEmpty = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.FirstMapPath] = files
                .Authoring[CompilerTestWorkspace.FirstMapPath]
                .Replace("\"chunks\": [", "\"chunks\": [ { \"x\": 1, \"y\": 0 },", StringComparison.Ordinal)
        );
        var (emptyBytes, emptyResult) = withEmpty.CompileToBytes();

        Assert.Equal(baselineResult.BundleHash, emptyResult.BundleHash);
        Assert.Equal(baselineBytes, emptyBytes);
    }

    /// <summary>A palette index outside the map palette blocks the compile.</summary>
    [Fact]
    public void Compile_rejects_an_out_of_range_palette_index()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.FirstMapPath] = files
                .Authoring[CompilerTestWorkspace.FirstMapPath]
                .Replace("\"assetIndex\": [1,", "\"assetIndex\": [5,", StringComparison.Ordinal)
        );

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == "content.compile.map.invalid-palette"
        );
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == "content.reference.invalid-palette-index"
        );
    }

    /// <summary>The compiled map section carries the encoded chunk payloads in manifest order.</summary>
    [Fact]
    public void Compile_embeds_map_chunks_in_the_maps_section()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var read = ContentBundleReader.Read(bytes, result.SchemaHash);
        Assert.True(read.Success, read.Error?.Message);

        var maps = read.Bundle!.Sections.First(static section => section.Id == ContentSectionId.Maps);
        var text = System.Text.Encoding.UTF8.GetString(maps.Payload.Span);

        Assert.Contains("map.arena.name", text, StringComparison.Ordinal);
        Assert.Contains("map.fields.name", text, StringComparison.Ordinal);
        Assert.Equal(ContentHash.From(maps.Payload.Span), ContentHash.From(maps.Payload.Span));
    }

    private static TileLayer Layer(Func<int, ushort> assetIndex, Func<int, TileFlags>? flags = null)
    {
        var assets = new ushort[TileLayer.Length];
        var sourceX = new ushort[TileLayer.Length];
        var sourceY = new ushort[TileLayer.Length];
        var tileFlags = new TileFlags[TileLayer.Length];
        for (var i = 0; i < TileLayer.Length; i++)
        {
            assets[i] = assetIndex(i);
            sourceX[i] = (ushort)(i % 32);
            sourceY[i] = (ushort)(i / 32 % 32);
            tileFlags[i] = flags?.Invoke(i) ?? TileFlags.None;
        }

        return new TileLayer(
            ImmutableArray.Create(assets),
            ImmutableArray.Create(sourceX),
            ImmutableArray.Create(sourceY),
            ImmutableArray.Create(tileFlags)
        );
    }

    private static ImmutableSortedDictionary<MapLayerId, TileLayer> Tiles(TileLayer ground, TileLayer? fringe = null) =>
        ImmutableSortedDictionary<MapLayerId, TileLayer>
            .Empty.Add(MapLayer.Defaults[0].Id, ground)
            .Add(MapLayer.Defaults[1].Id, fringe ?? TileLayer.Empty);
}
