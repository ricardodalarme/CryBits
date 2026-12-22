using CryBits.Contracts.Events;
using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Builders shared by the snapshot codec tests.</summary>
internal static class SnapshotTestData
{
    internal static readonly ZoneId Zone = new(new Guid("0f0f0f0f-1e1e-2d2d-3c3c-4b4b4b4b4b4b"));
    internal static readonly EntityKey KeyOne = new(new Guid("11111111-1111-1111-1111-111111111111"));
    internal static readonly EntityKey KeyTwo = new(new Guid("22222222-2222-2222-2222-222222222222"));
    internal static readonly EntityKey KeyThree = new(new Guid("33333333-3333-3333-3333-333333333333"));

    internal const ulong ServerTick = 9000;
    internal const uint AckInput = 77;

    internal static SnapshotHeader Header(
        uint sequence = 10,
        uint baseline = 9,
        SnapshotFlags flags = SnapshotFlags.None,
        ZoneId? zone = null)
    {
        return new SnapshotHeader(ServerTick, sequence, baseline, AckInput, zone ?? Zone, flags);
    }

    internal static WireEntityId Alias(uint value)
    {
        return new WireEntityId(value);
    }

    internal static byte[] ComponentSet(params (ushort Id, byte[] Body)[] entries)
    {
        var writer = new ArrayBufferWriter<byte>();
        foreach ((ushort id, byte[] body) in entries)
        {
            Span<byte> header = writer.GetSpan(4);
            BinaryPrimitives.WriteUInt16LittleEndian(header, id);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(2), (ushort)body.Length);
            writer.Advance(4);
            body.CopyTo(writer.GetSpan(body.Length));
            writer.Advance(body.Length);
        }

        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] ComponentsFor(EntityKind kind)
    {
        ushort[] ids = kind switch
        {
            EntityKind.Player => [1, 2, 3, 4, 5],
            EntityKind.Npc => [1, 2, 3, 6],
            EntityKind.GroundItem => [1, 17],
            _ => [1, 4],
        };

        var entries = new (ushort Id, byte[] Body)[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            entries[i] = (ids[i], [(byte)(ids[i] + 10), (byte)(ids[i] + 20)]);
        }

        return ComponentSet(entries);
    }

    internal static EntitySpawnSnapshot Spawn(
        uint id,
        EntityKey key,
        EntityKind kind = EntityKind.Player,
        byte[]? components = null)
    {
        return new EntitySpawnSnapshot(
            new WireEntityId(id),
            key,
            kind,
            components ?? ComponentsFor(kind));
    }

    internal static EntityUpdateSnapshot Update(uint id, ulong mask, params (ushort Id, byte[] Body)[] entries)
    {
        return new EntityUpdateSnapshot(new WireEntityId(id), mask, ComponentSet(entries));
    }

    internal static EntityDespawnSnapshot Despawn(uint id)
    {
        return new EntityDespawnSnapshot(new WireEntityId(id));
    }

    internal static byte[] Encode(
        in SnapshotHeader header,
        EntitySpawnSnapshot[]? spawns = null,
        EntityUpdateSnapshot[]? updates = null,
        EntityDespawnSnapshot[]? despawns = null,
        SnapshotCodecOptions? options = null)
    {
        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            header,
            spawns ?? [],
            updates ?? [],
            despawns ?? [],
            options ?? SnapshotCodecOptions.Default);
        return writer.WrittenSpan.ToArray();
    }

    internal static SnapshotReadResult Decode(ReadOnlySpan<byte> payload)
    {
        return SnapshotCodec.Read(new ReadOnlySequence<byte>(payload.ToArray()));
    }

    internal static SnapshotReadResult Decode(ReadOnlySpan<byte> payload, SnapshotAliasTable aliases)
    {
        return SnapshotCodec.Read(new ReadOnlySequence<byte>(payload.ToArray()), aliases);
    }

    internal static ReadOnlySequence<byte> MultiSegment(byte[] payload, int splitAt)
    {
        if (splitAt <= 0 || splitAt >= payload.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(splitAt), splitAt, "The split must leave two non-empty segments.");
        }

        var first = new MemorySegment(payload.AsMemory(0, splitAt));
        MemorySegment second = first.Append(payload.AsMemory(splitAt));
        return new ReadOnlySequence<byte>(first, 0, second, second.Memory.Length);
    }

    internal sealed class MemorySegment : ReadOnlySequenceSegment<byte>
    {
        internal MemorySegment(ReadOnlyMemory<byte> memory)
        {
            Memory = memory;
        }

        internal MemorySegment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new MemorySegment(memory)
            {
                RunningIndex = RunningIndex + Memory.Length,
            };
            Next = next;
            return next;
        }
    }

    internal sealed record NoRequirementsPolicy : SnapshotSpawnPolicy
    {
        public override ulong RequiredMask(EntityKind kind)
        {
            return 0;
        }
    }
}

/// <summary>
/// Builds deliberately malformed snapshot payloads that the strict encoder
/// refuses to produce.
/// </summary>
internal sealed class SnapshotWireBuilder
{
    private readonly List<(uint Id, Guid Key)> _aliases = [];
    private readonly List<byte[]> _spawns = [];
    private readonly List<byte[]> _updates = [];
    private readonly List<byte[]> _despawns = [];
    private ushort? _aliasCount;
    private ushort? _spawnCount;
    private ushort? _updateCount;
    private ushort? _despawnCount;

    /// <summary>
    /// Overrides the declared section counts without writing the matching records,
    /// so a test can exercise the decoder's count limits.
    /// </summary>
    internal SnapshotWireBuilder DeclareCounts(
        ushort? aliases = null,
        ushort? spawns = null,
        ushort? updates = null,
        ushort? despawns = null)
    {
        _aliasCount = aliases;
        _spawnCount = spawns;
        _updateCount = updates;
        _despawnCount = despawns;
        return this;
    }

    internal SnapshotWireBuilder Alias(uint id, EntityKey key)
    {
        _aliases.Add((id, key.Value));
        return this;
    }

    internal SnapshotWireBuilder Spawn(uint id, byte kind, byte[] components)
    {
        var writer = new ArrayBufferWriter<byte>();
        Span<byte> prefix = writer.GetSpan(7);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix, id);
        prefix[4] = kind;
        BinaryPrimitives.WriteUInt16LittleEndian(prefix.Slice(5), (ushort)components.Length);
        writer.Advance(7);
        components.CopyTo(writer.GetSpan(components.Length));
        writer.Advance(components.Length);
        _spawns.Add(writer.WrittenSpan.ToArray());
        return this;
    }

    internal SnapshotWireBuilder Update(uint id, ulong mask, byte[] components)
    {
        var writer = new ArrayBufferWriter<byte>();
        Span<byte> prefix = writer.GetSpan(14);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix, id);
        BinaryPrimitives.WriteUInt64LittleEndian(prefix.Slice(4), mask);
        BinaryPrimitives.WriteUInt16LittleEndian(prefix.Slice(12), (ushort)components.Length);
        writer.Advance(14);
        components.CopyTo(writer.GetSpan(components.Length));
        writer.Advance(components.Length);
        _updates.Add(writer.WrittenSpan.ToArray());
        return this;
    }

    internal SnapshotWireBuilder Despawn(uint id)
    {
        Span<byte> entry = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(entry, id);
        _despawns.Add(entry.ToArray());
        return this;
    }

    internal byte[] Build(in SnapshotHeader header)
    {
        var writer = new ArrayBufferWriter<byte>();
        Span<byte> fixedHeader = writer.GetSpan(SnapshotCodec.HeaderSize);
        BinaryPrimitives.WriteUInt64LittleEndian(fixedHeader, header.ServerTick);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedHeader.Slice(8), header.SnapshotSequence);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedHeader.Slice(12), header.BaselineSequence);
        BinaryPrimitives.WriteUInt32LittleEndian(fixedHeader.Slice(16), header.AckInputSequence);
        header.Zone.Value.TryWriteBytes(fixedHeader.Slice(20, 16));
        fixedHeader[36] = (byte)header.Flags;
        writer.Advance(SnapshotCodec.HeaderSize);

        WriteCount(writer, _aliasCount ?? (ushort)_aliases.Count);
        foreach ((uint id, Guid key) in _aliases)
        {
            Span<byte> entry = writer.GetSpan(20);
            BinaryPrimitives.WriteUInt32LittleEndian(entry, id);
            key.TryWriteBytes(entry.Slice(4, 16));
            writer.Advance(20);
        }

        WriteCount(writer, _spawnCount ?? (ushort)_spawns.Count);
        foreach (byte[] spawn in _spawns)
        {
            spawn.CopyTo(writer.GetSpan(spawn.Length));
            writer.Advance(spawn.Length);
        }

        WriteCount(writer, _updateCount ?? (ushort)_updates.Count);
        foreach (byte[] update in _updates)
        {
            update.CopyTo(writer.GetSpan(update.Length));
            writer.Advance(update.Length);
        }

        WriteCount(writer, _despawnCount ?? (ushort)_despawns.Count);
        foreach (byte[] despawn in _despawns)
        {
            despawn.CopyTo(writer.GetSpan(despawn.Length));
            writer.Advance(despawn.Length);
        }

        return writer.WrittenSpan.ToArray();
    }

    private static void WriteCount(ArrayBufferWriter<byte> writer, ushort count)
    {
        Span<byte> destination = writer.GetSpan(2);
        BinaryPrimitives.WriteUInt16LittleEndian(destination, count);
        writer.Advance(2);
    }
}
