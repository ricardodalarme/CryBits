using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps.Areas;
using CryBits.Core.Hashing;
using CryBits.Core.Math;

namespace CryBits.Content.Maps.Tiles;

/// <summary>
/// Encodes one map chunk as a deterministic, versioned byte payload.
/// </summary>
/// <remarks>
/// <para>
/// The payload is the canonical form of a <see cref="MapChunk"/>: magic, version, coordinate,
/// revision, the number of painted layers and each as its id and structure-of-arrays tiles in ascending id order, the
/// optional 1024-bit
/// collision mask, and the sparse tile attributes sorted by ascending local index. Every integer is
/// little-endian, the revision UUID is written in canonical RFC 9562 byte order, and no padding,
/// timestamp, path, or culture-dependent text is emitted.
/// </para>
/// <para>
/// The chunk hash is the SHA-256 digest of this payload; <see cref="MapChunk.Hash"/> is metadata and
/// is deliberately not part of the bytes. Encoding an empty chunk is well defined, but the compiler
/// omits empty chunks from a manifest instead of publishing them.
/// </para>
/// <para>
/// Version 1 is the only version: nothing published has to stay readable yet, so the layout changes in
/// place. A reader rejects any other version.
/// </para>
/// </remarks>
public static class MapChunkCodec
{
    /// <summary>The chunk payload format version this implementation writes.</summary>
    public const ushort CurrentVersion = 1;

    private const uint Magic = 0x4B48434D; // "MCHK" on disk, little-endian.
    private const int HeaderSize = 20;
    private const int LayerPrefixSize = 2;
    private const int FourLayerArraysSize =
        (TileGeometry.TilesPerChunk * sizeof(ushort))
        + (TileGeometry.TilesPerChunk * sizeof(ushort))
        + (TileGeometry.TilesPerChunk * sizeof(ushort))
        + (TileGeometry.TilesPerChunk * sizeof(byte));

    /// <summary>Encodes a chunk, ignoring its stored hash.</summary>
    /// <param name="chunk">The chunk to encode.</param>
    /// <returns>The canonical payload.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="chunk"/> is <see langword="null"/>.</exception>
    public static byte[] Encode(MapChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        return Encode(chunk.Coord, chunk.Revision, chunk.Tiles, chunk.Collision, chunk.Attributes);
    }

    /// <summary>Encodes chunk parts into a canonical payload.</summary>
    /// <param name="coord">The chunk coordinate.</param>
    /// <param name="revision">The chunk revision.</param>
    /// <param name="tiles">The layers by layer id. A blank layer is not written.</param>
    /// <param name="collision">The collision mask.</param>
    /// <param name="attributes">The sparse attributes keyed by local index, or <see langword="null"/>.</param>
    /// <returns>The canonical payload.</returns>
    /// <exception cref="ArgumentNullException">The layers or the collision mask are <see langword="null"/>.</exception>
    public static byte[] Encode(
        ChunkCoord coord,
        int revision,
        ImmutableSortedDictionary<MapLayerId, TileLayer> tiles,
        CollisionMask collision,
        ImmutableDictionary<int, TileAttribute>? attributes
    )
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(collision);

        var flags = ChunkFlags.None;
        if (collision.Count > 0)
        {
            flags |= ChunkFlags.Collision;
        }

        var painted = tiles.Where(static pair => !pair.Value.IsBlank).ToArray();
        var sorted = SortAttributes(attributes);
        if (sorted.Length > 0)
        {
            flags |= ChunkFlags.Attributes;
        }

        var length =
            HeaderSize + sizeof(byte) + (painted.Length * (sizeof(byte) + LayerPrefixSize + FourLayerArraysSize));
        if ((flags & ChunkFlags.Collision) != 0)
        {
            length += CollisionMask.WordCount * sizeof(ulong);
        }

        if ((flags & ChunkFlags.Attributes) != 0)
        {
            length += sizeof(uint);
            foreach (var pair in sorted)
            {
                length += AttributeLength(pair.Value);
            }
        }

        var payload = new byte[length];
        var span = payload.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], CurrentVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], (ushort)flags);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], coord.X);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], coord.Y);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], revision);

        var offset = HeaderSize;
        span[offset++] = checked((byte)painted.Length);
        foreach (var (id, layer) in painted)
        {
            span[offset++] = id.Value;
            offset = WriteLayer(span, offset, layer);
        }

        if ((flags & ChunkFlags.Collision) != 0)
        {
            Span<ulong> words = stackalloc ulong[CollisionMask.WordCount];
            collision.WriteTo(words);
            for (var i = 0; i < CollisionMask.WordCount; i++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(span[(offset + (i * sizeof(ulong)))..], words[i]);
            }

            offset += CollisionMask.WordCount * sizeof(ulong);
        }

        if ((flags & ChunkFlags.Attributes) != 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[offset..], checked((uint)sorted.Length));
            offset += sizeof(uint);
            foreach (var pair in sorted)
            {
                offset = WriteAttribute(span, offset, pair.Key, pair.Value);
            }
        }

        return payload;
    }

    /// <summary>Decodes a canonical chunk payload.</summary>
    /// <param name="payload">The payload bytes.</param>
    /// <returns>The decoded chunk, with <see cref="MapChunk.Hash"/> set to the payload digest.</returns>
    /// <exception cref="InvalidDataException">The payload is not a supported canonical chunk.</exception>
    public static MapChunk Decode(ReadOnlySpan<byte> payload)
    {
        if (!TryDecode(payload, out var chunk, out var error))
        {
            throw new InvalidDataException(error);
        }

        return chunk;
    }

    /// <summary>Attempts to decode a canonical chunk payload.</summary>
    /// <param name="payload">The payload bytes.</param>
    /// <param name="chunk">The decoded chunk when successful.</param>
    /// <param name="error">The failure description when unsuccessful.</param>
    /// <returns><see langword="true"/> when the payload decoded.</returns>
    public static bool TryDecode(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out MapChunk? chunk, out string? error)
    {
        try
        {
            chunk = DecodeCore(payload);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            chunk = null;
            error = exception.Message;
            return false;
        }
    }

    private static MapChunk DecodeCore(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < HeaderSize)
        {
            throw new InvalidDataException("The chunk payload is shorter than its header.");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(payload) != Magic)
        {
            throw new InvalidDataException("The chunk payload magic is not MCHK.");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(payload[4..]);
        if (version != CurrentVersion)
        {
            throw new InvalidDataException(
                FormattableString.Invariant($"The chunk payload version {version} is not supported.")
            );
        }

        var flags = (ChunkFlags)BinaryPrimitives.ReadUInt16LittleEndian(payload[6..]);
        if ((flags & ~ChunkFlags.All) != 0)
        {
            throw new InvalidDataException("The chunk payload carries an unknown flag.");
        }

        var coord = new ChunkCoord(
            BinaryPrimitives.ReadInt32LittleEndian(payload[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(payload[12..])
        );
        var revision = BinaryPrimitives.ReadInt32LittleEndian(payload[16..]);

        var offset = HeaderSize;
        EnsureAvailable(payload, offset, sizeof(byte));
        var layers = payload[offset++];
        var tiles = ImmutableSortedDictionary.CreateBuilder<MapLayerId, TileLayer>();
        var previousLayer = 0;
        for (var i = 0; i < layers; i++)
        {
            EnsureAvailable(payload, offset, sizeof(byte));
            var id = payload[offset++];
            if (id <= previousLayer)
            {
                throw new InvalidDataException("The chunk layers are not sorted by ascending layer id.");
            }

            previousLayer = id;
            var layer = ReadLayer(payload, ref offset);
            if (layer.IsBlank)
            {
                throw new InvalidDataException("The chunk payload carries a layer with nothing painted on it.");
            }

            tiles.Add(new MapLayerId(id), layer);
        }

        var collision = CollisionMask.Empty;
        if ((flags & ChunkFlags.Collision) != 0)
        {
            var words = new ulong[CollisionMask.WordCount];
            var required = CollisionMask.WordCount * sizeof(ulong);
            EnsureAvailable(payload, offset, required);
            for (var i = 0; i < CollisionMask.WordCount; i++)
            {
                words[i] = BinaryPrimitives.ReadUInt64LittleEndian(payload[(offset + (i * sizeof(ulong)))..]);
            }

            collision = new CollisionMask(ImmutableArray.Create(words));
            offset += required;
        }

        var attributes = ImmutableDictionary.CreateBuilder<int, TileAttribute>();
        if ((flags & ChunkFlags.Attributes) != 0)
        {
            EnsureAvailable(payload, offset, sizeof(uint));
            var count = BinaryPrimitives.ReadUInt32LittleEndian(payload[offset..]);
            offset += sizeof(uint);
            if (count > TileGeometry.TilesPerChunk)
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"The chunk payload declares {count} attributes, above 1024.")
                );
            }

            var previous = -1;
            for (var i = 0; i < count; i++)
            {
                var (index, attribute) = ReadAttribute(payload, ref offset);
                if (index <= previous)
                {
                    throw new InvalidDataException("The chunk attributes are not sorted by ascending local index.");
                }

                previous = index;
                attributes.Add(index, attribute);
            }
        }

        if (offset != payload.Length)
        {
            throw new InvalidDataException("The chunk payload has trailing bytes.");
        }

        return new MapChunk(
            coord,
            revision,
            ContentHash.From(payload),
            tiles.ToImmutable(),
            collision,
            attributes.ToImmutable()
        );
    }

    private static int WriteLayer(Span<byte> destination, int offset, TileLayer layer)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], TileLayer.Length);
        offset += LayerPrefixSize;

        for (var i = 0; i < TileLayer.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(
                destination[(offset + (i * sizeof(ushort)))..],
                layer.AssetIndex[i]
            );
        }

        offset += TileLayer.Length * sizeof(ushort);
        offset = WriteOffsets(destination, offset, layer.SourceX);
        offset = WriteOffsets(destination, offset, layer.SourceY);

        for (var i = 0; i < TileLayer.Length; i++)
        {
            destination[offset + i] = (byte)layer.Flags[i];
        }

        return offset + TileLayer.Length;
    }

    private static int WriteOffsets(Span<byte> destination, int offset, ImmutableArray<ushort> values)
    {
        foreach (var value in values)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], value);
            offset += sizeof(ushort);
        }

        return offset;
    }

    private static ushort[] ReadOffsets(ReadOnlySpan<byte> payload, ref int offset)
    {
        var values = new ushort[TileLayer.Length];
        for (var i = 0; i < TileLayer.Length; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
            offset += sizeof(ushort);
        }

        return values;
    }

    private static TileLayer ReadLayer(ReadOnlySpan<byte> payload, ref int offset)
    {
        EnsureAvailable(payload, offset, LayerPrefixSize);
        var length = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
        offset += LayerPrefixSize;
        if (length != TileLayer.Length)
        {
            throw new InvalidDataException(
                FormattableString.Invariant($"A chunk layer declares {length} tiles instead of {TileLayer.Length}.")
            );
        }

        EnsureAvailable(payload, offset, FourLayerArraysSize);

        var assetIndex = new ushort[TileLayer.Length];
        for (var i = 0; i < TileLayer.Length; i++)
        {
            assetIndex[i] = BinaryPrimitives.ReadUInt16LittleEndian(payload[(offset + (i * sizeof(ushort)))..]);
        }

        offset += TileLayer.Length * sizeof(ushort);

        var sourceX = ReadOffsets(payload, ref offset);
        var sourceY = ReadOffsets(payload, ref offset);

        var flags = new TileFlags[TileLayer.Length];
        const byte DefinedFlags = (byte)(
            TileFlags.FlipX | TileFlags.FlipY | TileFlags.Rotate90 | TileFlags.Autotile | TileFlags.Animated
        );
        for (var i = 0; i < TileLayer.Length; i++)
        {
            var raw = payload[offset + i];
            if ((raw & ~DefinedFlags) != 0)
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"A chunk layer tile flag value {raw} is not defined.")
                );
            }

            flags[i] = (TileFlags)raw;
        }

        offset += TileLayer.Length;

        return new TileLayer(
            ImmutableArray.Create(assetIndex),
            ImmutableArray.Create(sourceX),
            ImmutableArray.Create(sourceY),
            ImmutableArray.Create(flags)
        );
    }

    private static int AttributeLength(TileAttribute attribute)
    {
        var length = sizeof(ushort) + sizeof(byte);
        if (attribute.Warp is not null)
        {
            length += 16 + (2 * sizeof(int)) + sizeof(byte);
        }

        if (attribute.Spawn is not null)
        {
            length += sizeof(int) + (2 * sizeof(int)) + sizeof(byte) + sizeof(byte);
        }

        if (attribute.Light != 0)
        {
            length += sizeof(int);
        }

        if (HasLightStyle(attribute))
        {
            length += 5 * sizeof(byte);
        }

        if (TriggerOf(attribute) is { } trigger)
        {
            length += sizeof(ushort) + Encoding.UTF8.GetByteCount(trigger);
        }

        return length;
    }

    private static int WriteAttribute(Span<byte> destination, int offset, int index, TileAttribute attribute)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], checked((ushort)index));
        offset += sizeof(ushort);

        var flags = AttributeFlags.None;
        if (attribute.Blocked)
        {
            flags |= AttributeFlags.Blocked;
        }

        if (attribute.Bridge)
        {
            flags |= AttributeFlags.Bridge;
        }

        if (attribute.Stairs)
        {
            flags |= AttributeFlags.Stairs;
        }

        if (attribute.Warp is not null)
        {
            flags |= AttributeFlags.Warp;
        }

        if (attribute.Spawn is not null)
        {
            flags |= AttributeFlags.Spawn;
        }

        if (attribute.Light != 0)
        {
            flags |= AttributeFlags.Light;
        }

        if (HasLightStyle(attribute))
        {
            flags |= AttributeFlags.LightStyle;
        }

        var trigger = TriggerOf(attribute);
        if (trigger is not null)
        {
            flags |= AttributeFlags.Trigger;
        }

        destination[offset] = (byte)flags;
        offset += sizeof(byte);

        if (attribute.Warp is { } warp)
        {
            warp.Map.Value.TryWriteBytes(destination.Slice(offset, 16), bigEndian: true, out _);
            offset += 16;
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], warp.Position.X);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], warp.Position.Y);
            offset += sizeof(int);
            destination[offset] = (byte)warp.Facing;
            offset += sizeof(byte);
        }

        if (attribute.Spawn is { } spawn)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], spawn.Id);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], spawn.Position.X);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], spawn.Position.Y);
            offset += sizeof(int);
            destination[offset] = (byte)spawn.Facing;
            offset += sizeof(byte);
            destination[offset] = (byte)spawn.Kind;
            offset += sizeof(byte);
        }

        if (attribute.Light != 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(destination[offset..], attribute.Light);
            offset += sizeof(int);
        }

        if (HasLightStyle(attribute))
        {
            var color = attribute.LightColor;
            destination[offset++] = (byte)((color is null ? 0 : 1) | (attribute.LightFlickers ? 2 : 0));
            destination[offset++] = color?.R ?? 0;
            destination[offset++] = color?.G ?? 0;
            destination[offset++] = color?.B ?? 0;
            destination[offset++] = color?.A ?? 0;
        }

        if (trigger is { } triggerText)
        {
            var bytes = Encoding.UTF8.GetBytes(triggerText);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], checked((ushort)bytes.Length));
            offset += sizeof(ushort);
            bytes.CopyTo(destination[offset..]);
            offset += bytes.Length;
        }

        return offset;
    }

    private static (int Index, TileAttribute Attribute) ReadAttribute(ReadOnlySpan<byte> payload, ref int offset)
    {
        EnsureAvailable(payload, offset, sizeof(ushort) + sizeof(byte));
        var index = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
        offset += sizeof(ushort);
        if (index >= TileGeometry.TilesPerChunk)
        {
            throw new InvalidDataException(
                FormattableString.Invariant($"The chunk attribute index {index} is outside the chunk.")
            );
        }

        var flags = (AttributeFlags)payload[offset];
        offset += sizeof(byte);
        if ((flags & ~AttributeFlags.All) != 0)
        {
            throw new InvalidDataException("A chunk attribute carries an unknown flag.");
        }

        WarpTarget? warp = null;
        if ((flags & AttributeFlags.Warp) != 0)
        {
            EnsureAvailable(payload, offset, 16 + (2 * sizeof(int)) + sizeof(byte));
            var map = new Guid(payload.Slice(offset, 16), bigEndian: true);
            offset += 16;
            var x = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            var y = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            var rawFacing = payload[offset];
            offset += sizeof(byte);
            if (!Enum.IsDefined(typeof(Direction), (int)rawFacing))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"A warp facing value {rawFacing} is not defined.")
                );
            }

            warp = new WarpTarget(new Core.Ids.MapId(map), new TilePosition(x, y), (Direction)rawFacing);
        }

        SpawnPoint? spawn = null;
        if ((flags & AttributeFlags.Spawn) != 0)
        {
            EnsureAvailable(payload, offset, (3 * sizeof(int)) + (2 * sizeof(byte)));
            var id = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            var x = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            var y = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            var rawFacing = payload[offset];
            offset += sizeof(byte);
            var rawKind = payload[offset];
            offset += sizeof(byte);
            if (!Enum.IsDefined(typeof(Direction), (int)rawFacing))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"A spawn facing value {rawFacing} is not defined.")
                );
            }

            if (!Enum.IsDefined(typeof(SpawnKind), (int)rawKind))
            {
                throw new InvalidDataException(
                    FormattableString.Invariant($"A spawn kind value {rawKind} is not defined.")
                );
            }

            spawn = new SpawnPoint(id, new TilePosition(x, y), (Direction)rawFacing, (SpawnKind)rawKind);
        }

        var light = 0;
        if ((flags & AttributeFlags.Light) != 0)
        {
            EnsureAvailable(payload, offset, sizeof(int));
            light = BinaryPrimitives.ReadInt32LittleEndian(payload[offset..]);
            offset += sizeof(int);
            if (light is <= 0 or > TileAttribute.MaxLightRadius)
            {
                throw new InvalidDataException("A chunk attribute light radius is out of range.");
            }
        }

        LookTint? lightColor = null;
        var flickers = false;
        if ((flags & AttributeFlags.LightStyle) != 0)
        {
            EnsureAvailable(payload, offset, 5 * sizeof(byte));
            var style = payload[offset];
            if ((style & ~3) != 0 || light == 0)
            {
                throw new InvalidDataException("A chunk attribute carries an invalid light style.");
            }

            flickers = (style & 2) != 0;
            if ((style & 1) != 0)
            {
                lightColor = new LookTint(
                    payload[offset + 1],
                    payload[offset + 2],
                    payload[offset + 3],
                    payload[offset + 4]
                );
            }

            offset += 5 * sizeof(byte);
        }

        string? trigger = null;
        if ((flags & AttributeFlags.Trigger) != 0)
        {
            EnsureAvailable(payload, offset, sizeof(ushort));
            var length = BinaryPrimitives.ReadUInt16LittleEndian(payload[offset..]);
            offset += sizeof(ushort);
            EnsureAvailable(payload, offset, length);
            trigger = length == 0 ? null : Encoding.UTF8.GetString(payload.Slice(offset, length));
            offset += length;
        }

        return (
            index,
            new TileAttribute
            {
                Blocked = (flags & AttributeFlags.Blocked) != 0,
                Bridge = (flags & AttributeFlags.Bridge) != 0,
                Stairs = (flags & AttributeFlags.Stairs) != 0,
                Warp = warp,
                Spawn = spawn,
                Light = light,
                LightColor = lightColor,
                LightFlickers = flickers,
                Trigger = trigger,
            }
        );
    }

    private static bool HasLightStyle(TileAttribute attribute) =>
        attribute.Light != 0 && (attribute.LightColor is not null || attribute.LightFlickers);

    /// <summary>Normalizes an authored trigger: empty text is no trigger at all.</summary>
    private static string? TriggerOf(TileAttribute attribute) =>
        string.IsNullOrEmpty(attribute.Trigger) ? null : attribute.Trigger;

    private static KeyValuePair<int, TileAttribute>[] SortAttributes(
        ImmutableDictionary<int, TileAttribute>? attributes
    )
    {
        if (attributes is null || attributes.Count == 0)
        {
            return [];
        }

        var pairs = new KeyValuePair<int, TileAttribute>[attributes.Count];
        var index = 0;
        foreach (var pair in attributes)
        {
            pairs[index++] = pair;
        }

        Array.Sort(pairs, static (left, right) => left.Key.CompareTo(right.Key));
        return pairs;
    }

    private static void EnsureAvailable(ReadOnlySpan<byte> payload, int offset, int count)
    {
        if (count < 0 || offset < 0 || (long)offset + count > payload.Length)
        {
            throw new InvalidDataException("The chunk payload ends before a declared field.");
        }
    }

    [Flags]
    private enum ChunkFlags : ushort
    {
        None = 0,
        Collision = 1,
        Attributes = 2,
        All = Collision | Attributes,
    }

    [Flags]
    private enum AttributeFlags : byte
    {
        None = 0,
        Blocked = 1,
        Warp = 2,
        Spawn = 4,
        Light = 8,
        Trigger = 16,
        LightStyle = 32,
        Bridge = 64,
        Stairs = 128,
        All = Blocked | Warp | Spawn | Light | Trigger | LightStyle | Bridge | Stairs,
    }
}
