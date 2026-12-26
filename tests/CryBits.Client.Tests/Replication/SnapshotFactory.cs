using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Contracts.Modules;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;
using System.Buffers;
using System.Buffers.Binary;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// Builds protocol snapshot payloads and component bodies for the client tests.
/// </summary>
/// <remarks>
/// The tests drive the real codec instead of hand-writing payloads, so a replica test exercises the
/// same bytes a server would send. Component bodies use the presentation projection layouts
/// documented on <c>ReplicaComponentBodyReader</c>.
/// </remarks>
internal static class SnapshotFactory
{
    public static readonly ZoneId Zone = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));

    public static byte[] Encode(
        uint snapshotSequence,
        uint baselineSequence = 0,
        uint ackInputSequence = 0,
        bool keyframe = false,
        ulong serverTick = 100,
        EntitySpawnSnapshot[]? spawns = null,
        EntityUpdateSnapshot[]? updates = null,
        EntityDespawnSnapshot[]? despawns = null,
        ZoneId? zone = null,
        MapId? map = null)
    {
        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(
                serverTick,
                snapshotSequence,
                baselineSequence,
                ackInputSequence,
                zone ?? Zone,
                keyframe ? SnapshotFlags.Keyframe : SnapshotFlags.None,
                map ?? default),
            spawns ?? [],
            updates ?? [],
            despawns ?? []);

        return writer.WrittenSpan.ToArray();
    }

    public static SnapshotReadResult Decode(byte[] payload, SnapshotAliasTable? aliases = null)
    {
        var sequence = new ReadOnlySequence<byte>(payload);
        return aliases is null
            ? SnapshotCodec.Read(sequence)
            : SnapshotCodec.Read(sequence, aliases);
    }

    public static EntitySpawnSnapshot PlayerSpawn(uint alias, EntityKey key, int tileX, int tileY)
    {
        return new EntitySpawnSnapshot(
            new WireEntityId(alias),
            key,
            EntityKind.Player,
            Set(
                (1, Position(tileX, tileY, (tileX * WorldUnits.PerTile) + 512, (tileY * WorldUnits.PerTile) + 512, Direction.Down)),
                (2, Movement()),
                (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), Vitals(100, 50, 100, 50)),
                (3, Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)),
                (99, [0x01, 0x02])));
    }

    public static EntitySpawnSnapshot GroundItemSpawn(uint alias, EntityKey key, int tileX, int tileY)
    {
        return new EntitySpawnSnapshot(
            new WireEntityId(alias),
            key,
            EntityKind.GroundItem,
            Set(
                (1, Position(tileX, tileY, tileX * WorldUnits.PerTile, tileY * WorldUnits.PerTile, Direction.None)),
                (3, Appearance(Guid.Parse("33333333-3333-3333-3333-333333333333"), 0, 0, 0, 0)),
                (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.GroundItems.GroundItem>(), [0x00])));
    }

    /// <summary>Builds a spawn from a caller-supplied component set.</summary>
    public static EntitySpawnSnapshot Spawn(uint alias, EntityKey key, EntityKind kind, byte[] components)
    {
        return new EntitySpawnSnapshot(new WireEntityId(alias), key, kind, components);
    }

    public static EntityUpdateSnapshot Update(uint alias, ReplicaComponentMask components)
    {
        return new EntityUpdateSnapshot(new WireEntityId(alias), components.Mask, components.Body);
    }

    public static EntityDespawnSnapshot Despawn(uint alias) => new(new WireEntityId(alias));

    public static byte[] Set(params (ushort Id, byte[] Body)[] entries)
    {
        var length = 0;
        foreach ((_, byte[] body) in entries)
        {
            length += 4 + body.Length;
        }

        var set = new byte[length];
        var offset = 0;
        foreach ((ushort id, byte[] body) in entries)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(set.AsSpan(offset), id);
            BinaryPrimitives.WriteUInt16LittleEndian(set.AsSpan(offset + 2), (ushort)body.Length);
            body.CopyTo(set, offset + 4);
            offset += 4 + body.Length;
        }

        return set;
    }

    public static byte[] Position(int tileX, int tileY, int worldX, int worldY, Direction facing)
    {
        var body = new byte[17];
        BinaryPrimitives.WriteInt32LittleEndian(body, tileX);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(4), tileY);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(8), worldX);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(12), worldY);
        body[16] = (byte)facing;
        return body;
    }

    public static byte[] Vitals(int hp, int mp, int maxHp, int maxMp)
    {
        var body = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(body, hp);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(4), mp);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(8), maxHp);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(12), maxMp);
        return body;
    }

    public static byte[] Profile(Guid classId, string name)
    {
        var profile = new CryBits.Gameplay.Shared.Characters.PlayerProfile(
            CryBits.Core.Collections.FixedString64.From(name), new(classId), 0);
        return ComponentBytes.Of(in profile).ToArray();
    }

    public static byte[] Movement()
    {
        // An idle movement body: the required-component policy is satisfied and the client seeds an idle
        // step, which is correct for a freshly spawned entity.
        return Movement(heading: 0, moving: false);
    }

    public static byte[] Movement(byte heading, bool moving) => [heading, 0, moving ? (byte)1 : (byte)0];

    public static byte[] Appearance(Guid sprite, int palette, byte gender, byte hair, byte body, Guid? look = null)
    {
        var bytes = new byte[39];
        sprite.TryWriteBytes(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), palette);
        bytes[20] = gender;
        bytes[21] = hair;
        bytes[22] = body;
        (look ?? Guid.Empty).TryWriteBytes(bytes.AsSpan(23));
        return bytes;
    }

    public static byte[] Inventory(IReadOnlyList<(Guid? Item, int Amount)> slots)
    {
        var length = 2 + (slots.Count * 21);
        var bytes = new byte[length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)slots.Count);

        var offset = 2;
        foreach ((Guid? item, int amount) in slots)
        {
            if (item is { } value)
            {
                bytes[offset] = 1;
                value.TryWriteBytes(bytes.AsSpan(offset + 1));
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 17), amount);
            }

            offset += 21;
        }

        return bytes;
    }

    public static byte[] Spellbook(params Guid[] known)
    {
        var book = CryBits.Gameplay.Shared.Spells.Spellbook.Empty;
        foreach (var spell in known)
        {
            _ = book.TryLearn(new ContentId<SpellDefinition>(spell), out book);
        }

        return ComponentBytes.Of(in book).ToArray();
    }

    public static byte[] Hotbar(params (int Index, Guid Item, SlotType Type)[] entries)
    {
        HotbarState hotbar = HotbarState.Empty;
        foreach ((int index, Guid item, SlotType type) in entries)
        {
            hotbar = hotbar.With(index, new HotbarSlot(new ContentId<ItemDefinition>(item), type));
        }

        return CryBits.Contracts.Modules.ComponentBytes.Of(in hotbar).ToArray();
    }

    public static EntityKey NewKey(byte seed)
    {
        Span<byte> bytes = stackalloc byte[16];
        bytes.Fill(seed);
        return new EntityKey(new Guid(bytes));
    }
}

/// <summary>
/// A component set body plus the changed-component mask the codec requires on an update.
/// </summary>
internal readonly record struct ReplicaComponentMask(ulong Mask, byte[] Body)
{
    public static ReplicaComponentMask Position(int tileX, int tileY, int worldX, int worldY, Direction facing)
    {
        return new ReplicaComponentMask(
            SnapshotComponentId.Mask(SnapshotComponentId.Position),
            SnapshotFactory.Set((SnapshotComponentId.Position, SnapshotFactory.Position(tileX, tileY, worldX, worldY, facing))));
    }

    public static ReplicaComponentMask Vitals(int hp, int mp, int maxHp, int maxMp)
    {
        return new ReplicaComponentMask(
            SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>()),
            SnapshotFactory.Set((CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), SnapshotFactory.Vitals(hp, mp, maxHp, maxMp))));
    }

    public static ReplicaComponentMask Inventory(params (Guid? Item, int Amount)[] slots)
    {
        return new ReplicaComponentMask(
            SnapshotComponentId.Mask(SnapshotComponentId.Inventory),
            SnapshotFactory.Set((SnapshotComponentId.Inventory, SnapshotFactory.Inventory(slots))));
    }

    public static ReplicaComponentMask Equipment(params (Guid? Item, int Amount)[] slots)
    {
        return new ReplicaComponentMask(
            SnapshotComponentId.Mask(SnapshotComponentId.Equipment),
            SnapshotFactory.Set((SnapshotComponentId.Equipment, SnapshotFactory.Inventory(slots))));
    }

    public static ReplicaComponentMask Hotbar(params (int Index, Guid Item, SlotType Type)[] slots)
    {
        return new ReplicaComponentMask(
            SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Hotbar.HotbarState>()),
            SnapshotFactory.Set((CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Hotbar.HotbarState>(), SnapshotFactory.Hotbar(slots))));
    }

    public static ReplicaComponentMask Spellbook(params Guid[] known) => new(
        SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Spellbook>()),
        SnapshotFactory.Set((CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Spells.Spellbook>(), SnapshotFactory.Spellbook(known))));

    public static ReplicaComponentMask Unknown(ushort id, byte[] body)
    {
        return new ReplicaComponentMask(0, SnapshotFactory.Set((id, body)));
    }
}
