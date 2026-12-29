using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Encodes and decodes zone snapshots and their delta records.
/// </summary>
/// <remarks>
/// <para>
/// The wire layout is little-endian and starts with the fixed
/// <see cref="HeaderSize"/>-byte header fields (server tick through flags),
/// immediately followed by the <c>u16</c> alias count, the alias entries, the
/// <c>u16</c> spawn count and spawn records, the <c>u16</c> update count and
/// update records, and finally the <c>u16</c> despawn count and despawn records.
/// The four section counts are part of the header prefix, so the encoded size is
/// <see cref="HeaderSize"/> plus four <c>u16</c> counts plus the records. Every
/// record uses a fixed prefix followed by its component set. An alias appears in
/// at most one of the spawn, update, and despawn sections: a snapshot that spawns
/// and also updates or despawns the same alias is ambiguous and rejected.
/// </para>
/// <para>
/// A component set is a sequence of <c>u16 componentId, u16 length, bytes</c>
/// entries. The codec validates the envelope, the duplicate ids, and the mask
/// consistency, but leaves each component body opaque: the simulation owns the
/// component payload format. Component ids this build does not know are skipped
/// safely, which keeps older clients forward-compatible. An update mask must
/// name exactly the components of its set. Aliases
/// this client has never seen are rejected when a
/// <see cref="SnapshotAliasTable"/> is supplied.
/// </para>
/// <para>
/// Decoding is side-effect free: it validates against a supplied
/// <see cref="SnapshotAliasTable"/> but never mutates it, because a decoded
/// snapshot may still be superseded or rejected by
/// <see cref="SnapshotBaselineTracker"/>. The caller commits the replica alias
/// table with <see cref="SnapshotAliasTable.Apply(in SnapshotReadResult)"/> only
/// after the snapshot is applied, which removes despawned aliases and keeps the
/// table from growing without bound.
/// </para>
/// <para>
/// This codec only frames the opaque component bodies. The inventory changed-field
/// mask and every component-body payload format are owned by W7-F and W4-H; the
/// protocol layer treats a body as bytes and never interprets it.
/// </para>
/// <para>
/// Decoding never throws for malformed input: every failure becomes a
/// <see cref="SnapshotReadResult"/> with a <see cref="SnapshotError"/>. Encoding
/// throws <see cref="ArgumentException"/> for an inconsistent caller-supplied
/// snapshot, because that is a caller defect rather than untrusted input.
/// </para>
/// </remarks>
public static class SnapshotCodec
{
    /// <summary>
    /// Size of the fixed snapshot header fields in bytes: <c>u64 server_tick,
    /// u32 snapshot_seq, u32 baseline_seq, u32 ack_input_seq, uuid zone_id,
    /// u8 flags, uuid map_id</c>. The prefix emitted before the alias entries is 55 bytes: these
    /// fields plus the <c>u16</c> alias count. The full header prefix is
    /// <see cref="HeaderSize"/> + <c>4 * sizeof(ushort)</c> (61) bytes because the
    /// spawn, update, and despawn section counts follow the alias entries.
    /// </summary>
    public const int HeaderSize = 53;

    /// <summary>Largest snapshot payload the codec accepts (1 MiB).</summary>
    public const int MaxSnapshotBytes = 1024 * 1024;

    private const int AliasEntrySize = 20;
    private const int SpawnPrefixSize = 7;
    private const int UpdatePrefixSize = 6;
    private const int DespawnEntrySize = 4;
    private const int ComponentEntryHeaderSize = 4;
    private const int SectionCountSize = sizeof(ushort);

    private const SnapshotFlags KnownFlags = SnapshotFlags.Keyframe | SnapshotFlags.Fragment | SnapshotFlags.HasSocial;

    /// <summary>Encodes one snapshot with the default limits.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="header">Snapshot header.</param>
    /// <param name="spawns">Spawn records, in wire order.</param>
    /// <param name="updates">Update records, in wire order.</param>
    /// <param name="despawns">Despawn records, in wire order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The snapshot is inconsistent with the wire contract.</exception>
    public static void Write(
        IBufferWriter<byte> writer,
        in SnapshotHeader header,
        ReadOnlySpan<EntitySpawnSnapshot> spawns,
        ReadOnlySpan<EntityUpdateSnapshot> updates,
        ReadOnlySpan<EntityDespawnSnapshot> despawns
    )
    {
        Write(writer, header, spawns, updates, despawns, SnapshotCodecOptions.Default);
    }

    /// <summary>Encodes one snapshot with explicit limits.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="header">Snapshot header.</param>
    /// <param name="spawns">Spawn records, in wire order.</param>
    /// <param name="updates">Update records, in wire order.</param>
    /// <param name="despawns">Despawn records, in wire order.</param>
    /// <param name="options">Encoder limits and the game whose spawn requirements apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The snapshot is inconsistent with the wire contract.</exception>
    public static void Write(
        IBufferWriter<byte> writer,
        in SnapshotHeader header,
        ReadOnlySpan<EntitySpawnSnapshot> spawns,
        ReadOnlySpan<EntityUpdateSnapshot> updates,
        ReadOnlySpan<EntityDespawnSnapshot> despawns,
        SnapshotCodecOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(writer);
        ValidateOptions(options);

        if ((header.Flags & ~KnownFlags) != 0)
        {
            throw new ArgumentException("Unknown snapshot flag " + header.Flags + ".", nameof(header));
        }

        if ((header.Flags & SnapshotFlags.Keyframe) != 0 && updates.Length > 0)
        {
            throw new ArgumentException(
                "A keyframe cannot carry update records; its live set is exactly its spawn set.",
                nameof(updates)
            );
        }

        ValidateSectionCount(nameof(spawns), spawns.Length, options);
        ValidateSectionCount(nameof(updates), updates.Length, options);
        ValidateSectionCount(nameof(despawns), despawns.Length, options);

        var aliases = new Dictionary<uint, EntityKey>(spawns.Length);
        var seen = new HashSet<uint>(spawns.Length);
        long total = HeaderSize + (4 * SectionCountSize);

        for (var i = 0; i < spawns.Length; i++)
        {
            var spawn = spawns[i];
            if (spawn.Id.IsNone)
            {
                throw new ArgumentException("A spawn cannot use the none alias.", nameof(spawns));
            }

            if (!Enum.IsDefined(spawn.Kind))
            {
                throw new ArgumentException("Unknown entity kind " + spawn.Kind + ".", nameof(spawns));
            }

            if (!seen.Add(spawn.Id.Value))
            {
                throw new ArgumentException("Alias " + spawn.Id + " appears in more than one spawn.", nameof(spawns));
            }

            aliases[spawn.Id.Value] = spawn.Key;

            var present = ScanComponentsForWrite(spawn.Components.Span, options, nameof(spawns));
            var missing = Required(options, spawn.Kind);
            missing.ExceptWith(present);
            if (!missing.IsEmpty)
            {
                throw new ArgumentException(
                    "A " + spawn.Kind + " spawn is missing required component(s) " + Names(missing) + ".",
                    nameof(spawns)
                );
            }

            total = checked(total + SpawnPrefixSize + spawn.Components.Length);
        }

        total = checked(total + (aliases.Count * (long)AliasEntrySize));

        seen.Clear();
        seen.EnsureCapacity(updates.Length);
        for (var i = 0; i < updates.Length; i++)
        {
            var update = updates[i];
            if (update.Id.IsNone)
            {
                throw new ArgumentException("An update cannot use the none alias.", nameof(updates));
            }

            if (aliases.ContainsKey(update.Id.Value))
            {
                throw new ArgumentException(
                    "Alias " + update.Id + " appears in both the spawn and update sections.",
                    nameof(updates)
                );
            }

            if (!seen.Add(update.Id.Value))
            {
                throw new ArgumentException(
                    "Alias " + update.Id + " appears in more than one update.",
                    nameof(updates)
                );
            }

            _ = ScanComponentsForWrite(update.Components.Span, options, nameof(updates));

            total = checked(total + UpdatePrefixSize + update.Components.Length);
        }

        seen.Clear();
        seen.EnsureCapacity(despawns.Length);
        for (var i = 0; i < despawns.Length; i++)
        {
            var despawn = despawns[i];
            if (despawn.Id.IsNone)
            {
                throw new ArgumentException("A despawn cannot use the none alias.", nameof(despawns));
            }

            if (aliases.ContainsKey(despawn.Id.Value))
            {
                throw new ArgumentException(
                    "Alias " + despawn.Id + " appears in both the spawn and despawn sections.",
                    nameof(despawns)
                );
            }

            if (!seen.Add(despawn.Id.Value))
            {
                throw new ArgumentException(
                    "Alias " + despawn.Id + " appears in more than one despawn.",
                    nameof(despawns)
                );
            }

            total = checked(total + DespawnEntrySize);
        }

        if (total > options.MaxSnapshotBytes)
        {
            throw new ArgumentException(
                "The snapshot needs "
                    + total.ToString(CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the "
                    + options.MaxSnapshotBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit.",
                nameof(spawns)
            );
        }

        var requested = checked((int)total);
        var destination = writer.GetSpan(requested);
        var offset = WriteHeader(destination, header, aliases.Count);
        offset = WriteAliases(destination, offset, aliases);
        offset = WriteSpawns(destination, offset, spawns);
        offset = WriteUpdates(destination, offset, updates);
        offset = WriteDespawns(destination, offset, despawns);
        if (offset != requested)
        {
            throw new InvalidOperationException(
                "The snapshot encoder wrote "
                    + offset.ToString(CultureInfo.InvariantCulture)
                    + " byte(s) but reserved "
                    + requested.ToString(CultureInfo.InvariantCulture)
                    + "."
            );
        }

        writer.Advance(offset);
    }

    /// <summary>Decodes one snapshot with the default limits.</summary>
    /// <param name="payload">Snapshot payload, exactly as encoded.</param>
    /// <returns>The decoded snapshot or a structured failure. Never throws for malformed input.</returns>
    public static SnapshotReadResult Read(ReadOnlySequence<byte> payload)
    {
        return ReadCore(payload, null, SnapshotCodecOptions.Default);
    }

    /// <summary>Decodes one snapshot with explicit limits.</summary>
    /// <param name="payload">Snapshot payload, exactly as encoded.</param>
    /// <param name="options">Decoder limits and the game whose spawn requirements apply.</param>
    /// <returns>The decoded snapshot or a structured failure. Never throws for malformed input.</returns>
    public static SnapshotReadResult Read(ReadOnlySequence<byte> payload, SnapshotCodecOptions options)
    {
        return ReadCore(payload, null, options);
    }

    /// <summary>
    /// Decodes one snapshot and validates referenced aliases against the session
    /// alias table.
    /// </summary>
    /// <param name="payload">Snapshot payload, exactly as encoded.</param>
    /// <param name="aliases">
    /// Session alias table used to reject unknown aliases. Decoding never mutates
    /// it; the caller commits the snapshot with
    /// <see cref="SnapshotAliasTable.Apply(in SnapshotReadResult)"/> after it
    /// survives the baseline check.
    /// </param>
    /// <returns>The decoded snapshot or a structured failure. Never throws for malformed input.</returns>
    /// <remarks>
    /// Use this overload on a client that maintains replica state: an update or
    /// despawn for an alias the client has never seen is a protocol error, while a
    /// spawn introduces the alias. Without a table the codec can only validate the
    /// payload internally, because a delta legitimately references aliases created
    /// by earlier snapshots. A delta spawn that rebinds a still-bound alias to
    /// a different key is rejected, but the same rebind in a
    /// <see cref="SnapshotFlags.Keyframe"/> is accepted because a keyframe is
    /// authoritative and replaces the replica's alias bindings wholesale. Decoding
    /// is side-effect free so a snapshot that the baseline tracker later supersedes
    /// cannot leak alias bindings.
    /// </remarks>
    public static SnapshotReadResult Read(ReadOnlySequence<byte> payload, SnapshotAliasTable aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        return ReadCore(payload, aliases, SnapshotCodecOptions.Default);
    }

    /// <summary>Decodes one snapshot with explicit limits and a session alias table.</summary>
    /// <param name="payload">Snapshot payload, exactly as encoded.</param>
    /// <param name="aliases">Session alias table used to reject unknown aliases.</param>
    /// <param name="options">Decoder limits and the game whose spawn requirements apply.</param>
    /// <returns>The decoded snapshot or a structured failure. Never throws for malformed input.</returns>
    public static SnapshotReadResult Read(
        ReadOnlySequence<byte> payload,
        SnapshotAliasTable aliases,
        SnapshotCodecOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(aliases);
        return ReadCore(payload, aliases, options);
    }

    private static SnapshotReadResult ReadCore(
        ReadOnlySequence<byte> payload,
        SnapshotAliasTable? aliasTable,
        SnapshotCodecOptions options
    )
    {
        ValidateOptions(options);

        if (payload.Length > options.MaxSnapshotBytes)
        {
            return Failure(
                SnapshotErrorCode.OversizeSnapshot,
                "The payload carries "
                    + payload.Length.ToString(CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the "
                    + options.MaxSnapshotBytes.ToString(CultureInfo.InvariantCulture)
                    + "-byte limit."
            );
        }

        var span = payload.IsSingleSegment ? payload.FirstSpan : payload.ToArray();
        var cursor = new Cursor(span);

        if (!TryReadHeader(ref cursor, out var header, out var error))
        {
            return Failure(error);
        }

        if (!TryReadAliases(ref cursor, options, out var payloadAliases, out error))
        {
            return Failure(error);
        }

        if (
            !TryReadSpawns(
                ref cursor,
                options,
                payloadAliases,
                aliasTable,
                (header.Flags & SnapshotFlags.Keyframe) != 0,
                out var spawns,
                out error
            )
        )
        {
            return Failure(error);
        }

        if (
            !TryReadUpdates(
                ref cursor,
                options,
                payloadAliases,
                aliasTable,
                (header.Flags & SnapshotFlags.Keyframe) != 0,
                out var updates,
                out error
            )
        )
        {
            return Failure(error);
        }

        if (!TryReadDespawns(ref cursor, options, payloadAliases, aliasTable, out var despawns, out error))
        {
            return Failure(error);
        }

        if (cursor.Remaining != 0)
        {
            return Failure(
                SnapshotErrorCode.TrailingBytes,
                "The snapshot ends with "
                    + cursor.Remaining.ToString(CultureInfo.InvariantCulture)
                    + " undeclared byte(s)."
            );
        }

        if (!TryValidateSectionConflicts(spawns, updates, despawns, out error))
        {
            return Failure(error);
        }

        return new SnapshotReadResult(true, header, spawns, updates, despawns, null);
    }

    private static bool TryValidateSectionConflicts(
        EntitySpawnSnapshot[] spawns,
        EntityUpdateSnapshot[] updates,
        EntityDespawnSnapshot[] despawns,
        out SnapshotError? error
    )
    {
        error = null;
        if (spawns.Length == 0)
        {
            return true;
        }

        var spawned = new HashSet<uint>(spawns.Length);
        for (var i = 0; i < spawns.Length; i++)
        {
            spawned.Add(spawns[i].Id.Value);
        }

        for (var i = 0; i < updates.Length; i++)
        {
            if (spawned.Contains(updates[i].Id.Value))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.ConflictingAlias,
                    "Alias " + updates[i].Id + " appears in both the spawn and update sections."
                );
                return false;
            }
        }

        for (var i = 0; i < despawns.Length; i++)
        {
            if (spawned.Contains(despawns[i].Id.Value))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.ConflictingAlias,
                    "Alias " + despawns[i].Id + " appears in both the spawn and despawn sections."
                );
                return false;
            }
        }

        return true;
    }

    private static bool TryReadHeader(ref Cursor cursor, out SnapshotHeader header, out SnapshotError? error)
    {
        header = default;
        error = null;

        if (cursor.Remaining < HeaderSize)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedHeader,
                "A snapshot header needs "
                    + HeaderSize.ToString(CultureInfo.InvariantCulture)
                    + " byte(s) but the payload carries "
                    + cursor.Remaining.ToString(CultureInfo.InvariantCulture)
                    + "."
            );
            return false;
        }

        cursor.ReadUInt64(out var serverTick);
        cursor.ReadUInt32(out var snapshotSequence);
        cursor.ReadUInt32(out var baselineSequence);
        cursor.ReadUInt32(out var ackInputSequence);
        cursor.ReadBytes(16, out var zone);
        cursor.ReadUInt8(out var flags);
        cursor.ReadBytes(16, out var map);

        var typedFlags = (SnapshotFlags)flags;
        if ((typedFlags & ~KnownFlags) != 0)
        {
            error = new SnapshotError(
                SnapshotErrorCode.UnknownFlags,
                "Flags 0x"
                    + flags.ToString("x2", CultureInfo.InvariantCulture)
                    + " set a bit this protocol version does not define."
            );
            return false;
        }

        header = new SnapshotHeader(
            serverTick,
            snapshotSequence,
            baselineSequence,
            ackInputSequence,
            new ZoneId(new Guid(zone)),
            typedFlags,
            new MapId(new Guid(map))
        );
        return true;
    }

    private static bool TryReadAliases(
        ref Cursor cursor,
        SnapshotCodecOptions options,
        out Dictionary<uint, EntityKey> aliases,
        out SnapshotError? error
    )
    {
        aliases = [];
        error = null;

        if (!TryReadCount(ref cursor, options, out var count, out error))
        {
            return false;
        }

        if ((long)count * AliasEntrySize > cursor.Remaining)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedPayload,
                "The alias table declares "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " entr(ies) but the payload is too short."
            );
            return false;
        }

        aliases.EnsureCapacity(count);
        for (var i = 0; i < count; i++)
        {
            cursor.ReadUInt32(out var id);
            cursor.ReadBytes(16, out var key);
            if (id == WireEntityId.None.Value)
            {
                error = new SnapshotError(
                    SnapshotErrorCode.UnknownAlias,
                    "The alias table contains the reserved none alias."
                );
                return false;
            }

            if (!aliases.TryAdd(id, new EntityKey(new Guid(key))))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.DuplicateAlias,
                    "Alias " + new WireEntityId(id) + " appears more than once in the alias table."
                );
                return false;
            }
        }

        return true;
    }

    private static bool TryReadSpawns(
        ref Cursor cursor,
        SnapshotCodecOptions options,
        Dictionary<uint, EntityKey> payloadAliases,
        SnapshotAliasTable? aliasTable,
        bool isKeyframe,
        out EntitySpawnSnapshot[] spawns,
        out SnapshotError? error
    )
    {
        spawns = [];
        error = null;

        if (!TryReadCount(ref cursor, options, out var count, out error))
        {
            return false;
        }

        if ((long)count * SpawnPrefixSize > cursor.Remaining)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedPayload,
                "The spawn section declares "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " record(s) but the payload is too short."
            );
            return false;
        }

        var result = new EntitySpawnSnapshot[count];
        var seen = new HashSet<uint>(count);
        for (var i = 0; i < count; i++)
        {
            cursor.ReadUInt32(out var id);
            cursor.ReadUInt8(out var kindByte);
            var kind = (EntityKind)kindByte;
            if (!Enum.IsDefined(kind))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.UnknownKind,
                    "Spawn "
                        + new WireEntityId(id)
                        + " declares unknown entity kind "
                        + kindByte.ToString(CultureInfo.InvariantCulture)
                        + "."
                );
                return false;
            }

            if (!seen.Add(id))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.DuplicateEntity,
                    "Alias " + new WireEntityId(id) + " appears in more than one spawn."
                );
                return false;
            }

            if (!payloadAliases.TryGetValue(id, out var key))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.UnknownAlias,
                    "Spawn " + new WireEntityId(id) + " has no alias record in this snapshot."
                );
                return false;
            }

            // A keyframe is authoritative: it redefines every alias in the zone, so a
            // spawn may reuse an alias the client still maps to another key. A delta
            // may not, because it relies on the ordering the client already observed.
            if (
                !isKeyframe
                && aliasTable is not null
                && aliasTable.TryGet(new WireEntityId(id), out var known)
                && known != key
            )
            {
                error = new SnapshotError(
                    SnapshotErrorCode.DuplicateAlias,
                    "Spawn " + new WireEntityId(id) + " rebinds an alias without an explicit despawn."
                );
                return false;
            }

            if (!cursor.TryReadComponentSet(options, out var components, out var present, out error))
            {
                return false;
            }

            var missing = Required(options, kind);
            missing.ExceptWith(present);
            if (!missing.IsEmpty)
            {
                error = new SnapshotError(
                    SnapshotErrorCode.SpawnMissingRequiredComponent,
                    "A " + kind + " spawn is missing required component(s) " + Names(missing) + "."
                );
                return false;
            }

            result[i] = new EntitySpawnSnapshot(new WireEntityId(id), key, kind, components);
        }

        spawns = result;
        return true;
    }

    private static bool TryReadUpdates(
        ref Cursor cursor,
        SnapshotCodecOptions options,
        Dictionary<uint, EntityKey> payloadAliases,
        SnapshotAliasTable? aliasTable,
        bool isKeyframe,
        out EntityUpdateSnapshot[] updates,
        out SnapshotError? error
    )
    {
        updates = [];
        error = null;

        if (!TryReadCount(ref cursor, options, out var count, out error))
        {
            return false;
        }

        if (isKeyframe && count > 0)
        {
            error = new SnapshotError(
                SnapshotErrorCode.KeyframeUpdate,
                "A keyframe carries "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " update record(s); a keyframe's live set is exactly its spawn set."
            );
            return false;
        }

        if ((long)count * UpdatePrefixSize > cursor.Remaining)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedPayload,
                "The update section declares "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " record(s) but the payload is too short."
            );
            return false;
        }

        var result = new EntityUpdateSnapshot[count];
        var seen = new HashSet<uint>(count);
        for (var i = 0; i < count; i++)
        {
            cursor.ReadUInt32(out var id);

            if (!seen.Add(id))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.DuplicateEntity,
                    "Alias " + new WireEntityId(id) + " appears in more than one update."
                );
                return false;
            }

            if (aliasTable is not null && !IsKnownAlias(id, payloadAliases, aliasTable))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.UnknownAlias,
                    "Update " + new WireEntityId(id) + " refers to an alias this receiver has never seen."
                );
                return false;
            }

            if (!cursor.TryReadComponentSet(options, out var components, out _, out error))
            {
                return false;
            }

            result[i] = new EntityUpdateSnapshot(new WireEntityId(id), components);
        }

        updates = result;
        return true;
    }

    private static bool TryReadDespawns(
        ref Cursor cursor,
        SnapshotCodecOptions options,
        Dictionary<uint, EntityKey> payloadAliases,
        SnapshotAliasTable? aliasTable,
        out EntityDespawnSnapshot[] despawns,
        out SnapshotError? error
    )
    {
        despawns = [];
        error = null;

        if (!TryReadCount(ref cursor, options, out var count, out error))
        {
            return false;
        }

        if ((long)count * DespawnEntrySize > cursor.Remaining)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedPayload,
                "The despawn section declares "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " record(s) but the payload is too short."
            );
            return false;
        }

        var result = new EntityDespawnSnapshot[count];
        var seen = new HashSet<uint>(count);
        for (var i = 0; i < count; i++)
        {
            cursor.ReadUInt32(out var id);
            if (!seen.Add(id))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.DuplicateEntity,
                    "Alias " + new WireEntityId(id) + " appears in more than one despawn."
                );
                return false;
            }

            if (aliasTable is not null && !IsKnownAlias(id, payloadAliases, aliasTable))
            {
                error = new SnapshotError(
                    SnapshotErrorCode.UnknownAlias,
                    "Despawn " + new WireEntityId(id) + " refers to an alias this receiver has never seen."
                );
                return false;
            }

            result[i] = new EntityDespawnSnapshot(new WireEntityId(id));
        }

        despawns = result;
        return true;
    }

    private static bool IsKnownAlias(uint id, Dictionary<uint, EntityKey> payloadAliases, SnapshotAliasTable aliasTable)
    {
        return payloadAliases.ContainsKey(id) || aliasTable.TryGet(new WireEntityId(id), out _);
    }

    private static bool TryReadCount(
        ref Cursor cursor,
        SnapshotCodecOptions options,
        out int count,
        out SnapshotError? error
    )
    {
        error = null;
        if (cursor.Remaining < sizeof(ushort))
        {
            count = 0;
            error = new SnapshotError(
                SnapshotErrorCode.TruncatedPayload,
                "A section count is missing from the payload."
            );
            return false;
        }

        cursor.ReadUInt16(out var rawCount);
        count = rawCount;
        if (count > options.MaxEntitiesPerSection)
        {
            error = new SnapshotError(
                SnapshotErrorCode.TooManyEntities,
                "A section declares "
                    + count.ToString(CultureInfo.InvariantCulture)
                    + " record(s), exceeding the "
                    + options.MaxEntitiesPerSection.ToString(CultureInfo.InvariantCulture)
                    + "-record limit."
            );
            return false;
        }

        return true;
    }

    private static int WriteHeader(Span<byte> destination, in SnapshotHeader header, int aliasCount)
    {
        var offset = 0;
        BinaryPrimitives.WriteUInt64LittleEndian(destination[offset..], header.ServerTick);
        offset += sizeof(ulong);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], header.SnapshotSequence);
        offset += sizeof(uint);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], header.BaselineSequence);
        offset += sizeof(uint);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], header.AckInputSequence);
        offset += sizeof(uint);

        if (!header.Zone.Value.TryWriteBytes(destination.Slice(offset, 16)))
        {
            throw new ArgumentException("The zone identity could not be encoded.", nameof(header));
        }

        offset += 16;
        destination[offset] = (byte)header.Flags;
        offset++;
        if (!header.Map.Value.TryWriteBytes(destination.Slice(offset, 16)))
        {
            throw new ArgumentException("The map identity could not be encoded.", nameof(header));
        }

        offset += 16;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], (ushort)aliasCount);
        return offset + sizeof(ushort);
    }

    private static int WriteAliases(Span<byte> destination, int offset, Dictionary<uint, EntityKey> aliases)
    {
        var ids = new uint[aliases.Count];
        aliases.Keys.CopyTo(ids, 0);
        Array.Sort(ids);

        foreach (var id in ids)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], id);
            offset += sizeof(uint);
            if (!aliases[id].Value.TryWriteBytes(destination.Slice(offset, 16)))
            {
                throw new ArgumentException("An entity key could not be encoded.", nameof(aliases));
            }

            offset += 16;
        }

        return offset;
    }

    private static int WriteSpawns(Span<byte> destination, int offset, ReadOnlySpan<EntitySpawnSnapshot> spawns)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], (ushort)spawns.Length);
        offset += sizeof(ushort);

        for (var i = 0; i < spawns.Length; i++)
        {
            var spawn = spawns[i];
            BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], spawn.Id.Value);
            offset += sizeof(uint);
            destination[offset] = (byte)spawn.Kind;
            offset++;
            BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], checked((ushort)spawn.Components.Length));
            offset += sizeof(ushort);
            spawn.Components.Span.CopyTo(destination[offset..]);
            offset += spawn.Components.Length;
        }

        return offset;
    }

    private static int WriteUpdates(Span<byte> destination, int offset, ReadOnlySpan<EntityUpdateSnapshot> updates)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], (ushort)updates.Length);
        offset += sizeof(ushort);

        for (var i = 0; i < updates.Length; i++)
        {
            var update = updates[i];
            BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], update.Id.Value);
            offset += sizeof(uint);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], checked((ushort)update.Components.Length));
            offset += sizeof(ushort);
            update.Components.Span.CopyTo(destination[offset..]);
            offset += update.Components.Length;
        }

        return offset;
    }

    private static int WriteDespawns(Span<byte> destination, int offset, ReadOnlySpan<EntityDespawnSnapshot> despawns)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(destination[offset..], (ushort)despawns.Length);
        offset += sizeof(ushort);

        for (var i = 0; i < despawns.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(destination[offset..], despawns[i].Id.Value);
            offset += sizeof(uint);
        }

        return offset;
    }

    private static BitSet256 ScanComponentsForWrite(
        ReadOnlySpan<byte> components,
        SnapshotCodecOptions options,
        string parameterName
    )
    {
        if (components.Length > ushort.MaxValue)
        {
            throw new ArgumentException(
                "A component set carries "
                    + components.Length.ToString(CultureInfo.InvariantCulture)
                    + " byte(s), exceeding the "
                    + ushort.MaxValue.ToString(CultureInfo.InvariantCulture)
                    + "-byte length field.",
                parameterName
            );
        }

        if (!TryScanComponents(components, options.MaxComponentsPerEntity, out var present, out _, out var error))
        {
            throw new ArgumentException(error?.ToString() ?? "Invalid component set.", parameterName);
        }

        return present;
    }

    private static string Names(BitSet256 ids)
    {
        var names = new List<string>(ids.Count);
        foreach (var id in ids)
        {
            names.Add(id.ToString(CultureInfo.InvariantCulture));
        }

        return string.Join(", ", names);
    }

    private static bool TryScanComponents(
        ReadOnlySpan<byte> components,
        int maxComponents,
        out BitSet256 present,
        out int count,
        out SnapshotError? error
    )
    {
        present = default;
        count = 0;
        error = null;

        var offset = 0;
        while (offset < components.Length)
        {
            if (components.Length - offset < ComponentEntryHeaderSize)
            {
                error = new SnapshotError(
                    SnapshotErrorCode.TruncatedComponent,
                    "A component entry at offset "
                        + offset.ToString(CultureInfo.InvariantCulture)
                        + " is shorter than its header."
                );
                return false;
            }

            var id = BinaryPrimitives.ReadUInt16LittleEndian(components[offset..]);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(components[(offset + sizeof(ushort))..]);
            offset += ComponentEntryHeaderSize;

            if (length > components.Length - offset)
            {
                error = new SnapshotError(
                    SnapshotErrorCode.TruncatedComponent,
                    "Component "
                        + id.ToString(CultureInfo.InvariantCulture)
                        + " declares "
                        + length.ToString(CultureInfo.InvariantCulture)
                        + " byte(s) but only "
                        + (components.Length - offset).ToString(CultureInfo.InvariantCulture)
                        + " remain."
                );
                return false;
            }

            count++;
            if (count > maxComponents)
            {
                error = new SnapshotError(
                    SnapshotErrorCode.TooManyComponents,
                    "A component set declares more than "
                        + maxComponents.ToString(CultureInfo.InvariantCulture)
                        + " component(s)."
                );
                return false;
            }

            // Numbers past the capacity belong to no component this build can have, so they are only skipped.
            if (id < BitSet256.Capacity)
            {
                if (present.Has(id))
                {
                    error = new SnapshotError(
                        SnapshotErrorCode.DuplicateComponent,
                        "Component " + id.ToString(CultureInfo.InvariantCulture) + " appears more than once in the set."
                    );
                    return false;
                }

                present.Set(id);
            }

            offset += length;
        }

        return true;
    }

    private static void ValidateSectionCount(string name, int count, SnapshotCodecOptions options)
    {
        if (count > options.MaxEntitiesPerSection)
        {
            throw new ArgumentOutOfRangeException(
                name,
                count,
                "A snapshot section may carry at most "
                    + options.MaxEntitiesPerSection.ToString(CultureInfo.InvariantCulture)
                    + " record(s)."
            );
        }
    }

    private static void ValidateOptions(SnapshotCodecOptions options)
    {
        if (options.MaxSnapshotBytes is <= 0 or > MaxSnapshotBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxSnapshotBytes,
                "The snapshot size limit must be between 1 and "
                    + MaxSnapshotBytes.ToString(CultureInfo.InvariantCulture)
                    + "."
            );
        }

        if (options.MaxEntitiesPerSection is <= 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxEntitiesPerSection,
                "The entity limit must be between 1 and " + ushort.MaxValue.ToString(CultureInfo.InvariantCulture) + "."
            );
        }

        if (options.MaxComponentsPerEntity is <= 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                options.MaxComponentsPerEntity,
                "The component limit must be between 1 and "
                    + ushort.MaxValue.ToString(CultureInfo.InvariantCulture)
                    + "."
            );
        }
    }

    private static BitSet256 Required(SnapshotCodecOptions options, EntityKind kind) =>
        options.Game?.RequiredComponents(kind) ?? default;

    private static SnapshotReadResult Failure(SnapshotError? error)
    {
        return new SnapshotReadResult(
            false,
            default,
            Array.Empty<EntitySpawnSnapshot>(),
            Array.Empty<EntityUpdateSnapshot>(),
            Array.Empty<EntityDespawnSnapshot>(),
            error
        );
    }

    private static SnapshotReadResult Failure(SnapshotErrorCode code, string detail)
    {
        return Failure(new SnapshotError(code, detail));
    }

    private ref struct Cursor
    {
        private readonly ReadOnlySpan<byte> _span;
        private int _offset;

        public Cursor(ReadOnlySpan<byte> span)
        {
            _span = span;
            _offset = 0;
        }

        public readonly int Remaining => _span.Length - _offset;

        public void ReadUInt8(out byte value)
        {
            value = _span[_offset];
            _offset++;
        }

        public void ReadUInt16(out ushort value)
        {
            value = BinaryPrimitives.ReadUInt16LittleEndian(_span[_offset..]);
            _offset += sizeof(ushort);
        }

        public void ReadUInt32(out uint value)
        {
            value = BinaryPrimitives.ReadUInt32LittleEndian(_span[_offset..]);
            _offset += sizeof(uint);
        }

        public void ReadUInt64(out ulong value)
        {
            value = BinaryPrimitives.ReadUInt64LittleEndian(_span[_offset..]);
            _offset += sizeof(ulong);
        }

        public void ReadBytes(int length, out ReadOnlySpan<byte> value)
        {
            value = _span.Slice(_offset, length);
            _offset += length;
        }

        public bool TryReadComponentSet(
            SnapshotCodecOptions options,
            out ReadOnlyMemory<byte> components,
            out BitSet256 present,
            out SnapshotError? error
        )
        {
            components = default;
            if (Remaining < sizeof(ushort))
            {
                present = default;
                error = new SnapshotError(
                    SnapshotErrorCode.TruncatedComponent,
                    "A component set is missing its length prefix."
                );
                return false;
            }

            var length = BinaryPrimitives.ReadUInt16LittleEndian(_span[_offset..]);
            _offset += sizeof(ushort);
            if (length > Remaining)
            {
                present = default;
                error = new SnapshotError(
                    SnapshotErrorCode.TruncatedPayload,
                    "A component set declares "
                        + length.ToString(CultureInfo.InvariantCulture)
                        + " byte(s) but only "
                        + Remaining.ToString(CultureInfo.InvariantCulture)
                        + " remain."
                );
                return false;
            }

            var body = _span.Slice(_offset, length);
            _offset += length;
            if (!TryScanComponents(body, options.MaxComponentsPerEntity, out present, out _, out error))
            {
                return false;
            }

            components = body.ToArray();
            return true;
        }
    }
}
