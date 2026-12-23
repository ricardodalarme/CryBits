using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Vitals = CryBits.Contracts.Components.Vitals;

namespace CryBits.Server.Replication;

/// <summary>
/// Encodes and decodes the body of one snapshot component entry.
/// </summary>
/// <remarks>
/// <para>
/// A snapshot component set is the sequence of <c>u16 component id, u16 length, bytes[length]</c>
/// entries the W5-D codec frames. This type owns the <c>bytes[length]</c> part: the deterministic
/// little-endian body of every component the server replicates. The W5-D codec never interprets a body,
/// so the layout is a replication contract between this server codec and the client projection.
/// </para>
/// <para>
/// The layouts are fixed-width and documented per method. The five components the merged W8-A
/// <c>ReplicaComponentBodyReader</c> projects are byte-identical to that reader:
/// <c>Position</c> (17 bytes), <c>Movement</c> (3), <c>Vitals</c> (16), <c>Appearance</c> (23), and
/// <c>Inventory</c> (<c>2 + 21 * slotCount</c>). A parity test pins those five against the real client
/// reader, so a drift fails the build instead of desynchronizing a client at runtime.
/// </para>
/// <para>
/// A body never carries a server-only value. Process-local <see cref="EntityHandle"/> targets of
/// <c>NpcState</c>, <c>Combat</c>, and <c>Aggro</c>, the queued <c>PathFollow</c> path, the
/// <c>Spawn</c> bookkeeping, and the <c>ZoneTransfer</c> record stay out of the wire body: a client
/// predicts from <c>Position</c> and <c>Movement</c> instead (ADR-040) and must never learn a server
/// handle. The read methods of those components therefore produce a value with the server-only field
/// reset, which is exactly what a body can express.
/// </para>
/// <para>
/// Every integer is little-endian and every length prefix is a <c>u16</c>, so a body never exceeds
/// <see cref="MaxBodyBytes"/>. Writers throw <see cref="ArgumentOutOfRangeException"/> for a value the
/// wire cannot represent; readers return <see langword="false"/> for a body whose length or internal
/// shape does not match instead of throwing, so the server projection can degrade like an unknown id.
/// </para>
/// </remarks>
public static class SnapshotComponentBodyCodec
{
    /// <summary>The size of a stable identity (asset, definition, map, or zone) on the wire.</summary>
    public const int GuidSize = 16;

    /// <summary>The size of a <c>Position</c> body.</summary>
    public const int PositionBodySize = 17;

    /// <summary>The size of a <c>Movement</c> body.</summary>
    public const int MovementBodySize = 3;

    /// <summary>The size of a <c>Vitals</c> body.</summary>
    public const int VitalsBodySize = 16;

    /// <summary>The size of an <c>Appearance</c> body.</summary>
    public const int AppearanceBodySize = 39;

    /// <summary>The size of one <c>Inventory</c> or <c>EquipmentState</c> slot.</summary>
    public const int ItemSlotSize = 1 + GuidSize + sizeof(int);

    /// <summary>The size of one <c>HotbarState</c> binding.</summary>
    public const int HotbarSlotSize = 1 + GuidSize + 1;

    /// <summary>The size of one <c>QuestLog</c> entry.</summary>
    public const int QuestLogSlotSize = GuidSize + (4 * sizeof(int)) + 1;

    /// <summary>The size of a <c>QuestLog</c> body.</summary>
    public const int QuestLogBodySize = sizeof(ushort) + (QuestLog.Capacity * QuestLogSlotSize);

    /// <summary>The size of the fixed part of a <c>PlayerProfile</c> body.</summary>
    public const int PlayerProfileHeaderSize = GuidSize + 1 + 1;

    /// <summary>The size of a <c>NpcState</c> body.</summary>
    public const int NpcStateBodySize = GuidSize + sizeof(int) + sizeof(long);

    /// <summary>The size of a <c>GroundItem</c> body.</summary>
    public const int GroundItemBodySize = GuidSize + sizeof(int) + sizeof(long);

    /// <summary>The size of a <c>Progression</c> body.</summary>
    public const int ProgressionBodySize = sizeof(long) + (7 * sizeof(int)) + (StatValues.Capacity * sizeof(int));

    /// <summary>The size of a <c>CustomVitals</c> body.</summary>
    public const int CustomVitalsBodySize = CustomVitals.Capacity * 2 * sizeof(int);

    /// <summary>The size of a <c>Combat</c> body.</summary>
    public const int CombatBodySize = sizeof(int) + (5 * sizeof(long));

    /// <summary>The size of an <c>Aggro</c> body.</summary>
    public const int AggroBodySize = sizeof(int) + sizeof(long);

    /// <summary>The size of a <c>PathFollow</c> body.</summary>
    public const int PathFollowBodySize = (2 * sizeof(int)) + 1;

    /// <summary>The size of a <c>Spawn</c> body.</summary>
    public const int SpawnBodySize = GuidSize + (2 * sizeof(int)) + sizeof(int) + sizeof(long) + GuidSize;

    /// <summary>The size of a <c>ZoneTransfer</c> body.</summary>
    public const int ZoneTransferBodySize = (2 * GuidSize) + (2 * sizeof(int)) + 1;

    /// <summary>The largest body a single component entry can carry.</summary>
    public const int MaxBodyBytes = ushort.MaxValue;

    /// <summary>Writes the body of a <c>Position</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Placement to encode.</param>
    /// <remarks>
    /// <c>i32 tileX, i32 tileY, i32 worldX, i32 worldY, u8 facing</c>. The map is zone state and is not
    /// part of the body. A facing outside the five declared directions is written as
    /// <see cref="CryBits.Core.Math.Direction.None"/>, which is what the client projection also clamps
    /// to.
    /// </remarks>
    public static void WritePosition(IBufferWriter<byte> writer, in Position value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(PositionBodySize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.Tile.X);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(int)), value.Tile.Y);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(2 * sizeof(int)), value.World.X);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(3 * sizeof(int)), value.World.Y);
        body[4 * sizeof(int)] = EncodeDirection(value.Facing);
        writer.Advance(PositionBodySize);
    }

    /// <summary>Reads the body of a <c>Position</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded placement with an empty map.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadPosition(ReadOnlySpan<byte> body, out Position value)
    {
        if (body.Length != PositionBodySize)
        {
            value = default;
            return false;
        }

        byte facing = body[4 * sizeof(int)];
        value = new Position(
            MapId.Empty,
            new CryBits.Core.Math.WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body.Slice(2 * sizeof(int))),
                BinaryPrimitives.ReadInt32LittleEndian(body.Slice(3 * sizeof(int)))),
            facing <= (byte)CryBits.Core.Math.Direction.Left
                ? (CryBits.Core.Math.Direction)facing
                : CryBits.Core.Math.Direction.None);
        return true;
    }

    /// <summary>Writes the body of a <c>Movement</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Movement to encode.</param>
    /// <remarks><c>u8 heading, u8 pace, u8 moving</c>. The position carries where the entity is.</remarks>
    public static void WriteMovement(IBufferWriter<byte> writer, in Movement value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(MovementBodySize);
        body[0] = value.Heading;
        body[1] = value.Mode == MovementMode.Run ? (byte)1 : (byte)0;
        body[2] = value.Moving ? (byte)1 : (byte)0;
        writer.Advance(MovementBodySize);
    }

    /// <summary>Reads the body of a <c>Movement</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded movement without server-only input state.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadMovement(ReadOnlySpan<byte> body, out Movement value)
    {
        if (body.Length != MovementBodySize)
        {
            value = default;
            return false;
        }

        value = new Movement(
            body[0],
            body[1] == (byte)MovementMode.Run ? MovementMode.Run : MovementMode.Walk,
            0,
            body[2] != 0);
        return true;
    }

    /// <summary>Writes the body of a <c>Vitals</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Vitals to encode.</param>
    /// <remarks><c>i32 hp, i32 mp, i32 maxHp, i32 maxMp</c>.</remarks>
    public static void WriteVitals(IBufferWriter<byte> writer, in Vitals value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(VitalsBodySize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.Hp);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(int)), value.Mp);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(2 * sizeof(int)), value.MaxHp);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(3 * sizeof(int)), value.MaxMp);
        writer.Advance(VitalsBodySize);
    }

    /// <summary>Reads the body of a <c>Vitals</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded vitals.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadVitals(ReadOnlySpan<byte> body, out Vitals value)
    {
        if (body.Length != VitalsBodySize)
        {
            value = default;
            return false;
        }

        value = new Vitals(
            BinaryPrimitives.ReadInt32LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(int))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(2 * sizeof(int))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(3 * sizeof(int))));
        return true;
    }

    /// <summary>Writes the body of a <c>CustomVitals</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Content-defined vital pools to encode.</param>
    /// <remarks>For each of the 14 pools, <c>i32 current, i32 maximum</c>, in catalog order.</remarks>
    public static void WriteCustomVitals(IBufferWriter<byte> writer, in CustomVitals value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(CustomVitalsBodySize);
        for (var index = 0; index < CustomVitals.Capacity; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                body.Slice(index * 2 * sizeof(int)),
                value.Current(index));
            BinaryPrimitives.WriteInt32LittleEndian(
                body.Slice((index * 2 * sizeof(int)) + sizeof(int)),
                value.Maximum(index));
        }

        writer.Advance(CustomVitalsBodySize);
    }

    /// <summary>Reads the body of a <c>CustomVitals</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded content-defined vital pools.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadCustomVitals(ReadOnlySpan<byte> body, out CustomVitals value)
    {
        if (body.Length != CustomVitalsBodySize)
        {
            value = default;
            return false;
        }

        var pools = default(CustomVitals);
        for (var index = 0; index < CustomVitals.Capacity; index++)
        {
            var current = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(index * 2 * sizeof(int)));
            var maximum = BinaryPrimitives.ReadInt32LittleEndian(
                body.Slice((index * 2 * sizeof(int)) + sizeof(int)));
            pools = pools.With(index, current, maximum);
        }

        value = pools;
        return true;
    }

    /// <summary>Writes the body of an <c>Appearance</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Appearance to encode.</param>
    /// <remarks><c>16-byte sprite asset, i32 palette, u8 gender, u8 hair, u8 body, 16-byte look id</c>.</remarks>
    public static void WriteAppearance(IBufferWriter<byte> writer, in Appearance value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(AppearanceBodySize);
        if (!value.Sprite.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The sprite asset identity could not be encoded.", nameof(value));
        }

        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(GuidSize), value.Palette);
        body[GuidSize + sizeof(int)] = value.Gender;
        body[GuidSize + sizeof(int) + 1] = value.Hair;
        body[GuidSize + sizeof(int) + 2] = value.Body;
        if (!value.Look.Value.TryWriteBytes(body.Slice(AppearanceBodySize - GuidSize)))
        {
            throw new ArgumentException("The look identity could not be encoded.", nameof(value));
        }

        writer.Advance(AppearanceBodySize);
    }

    /// <summary>Reads the body of an <c>Appearance</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded appearance.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadAppearance(ReadOnlySpan<byte> body, out Appearance value)
    {
        if (body.Length != AppearanceBodySize)
        {
            value = default;
            return false;
        }

        value = new Appearance(
            new AssetId(new Guid(body.Slice(0, GuidSize))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(GuidSize)),
            body[GuidSize + sizeof(int)],
            body[GuidSize + sizeof(int) + 1],
            body[GuidSize + sizeof(int) + 2],
            new ContentId<CryBits.Content.Definitions.LookDefinition>(
                new Guid(body.Slice(AppearanceBodySize - GuidSize))));
        return true;
    }

    /// <summary>Writes the body of a <c>PlayerProfile</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Profile to encode.</param>
    /// <remarks>
    /// <c>16-byte class, u8 accessLevel, u8 nameLength, UTF-8 name bytes</c>. The access level is
    /// replicated because an administrator badge is a client-visible distinction, not a secret.
    /// </remarks>
    public static void WritePlayerProfile(IBufferWriter<byte> writer, in PlayerProfile value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        // Copy the inline string out of the property result first. `value.Name` returns a temporary, and
        // a span over that temporary does not survive the statement in which it is taken.
        FixedString64 name = value.Name;
        ReadOnlySpan<byte> nameBytes = name.AsSpan();
        int total = checked(PlayerProfileHeaderSize + nameBytes.Length);
        Span<byte> body = writer.GetSpan(total);

        if (!value.Class.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The class identity could not be encoded.", nameof(value));
        }

        body[GuidSize] = value.AccessLevel;
        body[GuidSize + 1] = checked((byte)nameBytes.Length);
        nameBytes.CopyTo(body.Slice(PlayerProfileHeaderSize));
        writer.Advance(total);
    }

    /// <summary>Reads the body of a <c>PlayerProfile</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded profile.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadPlayerProfile(ReadOnlySpan<byte> body, out PlayerProfile value)
    {
        if (body.Length < PlayerProfileHeaderSize)
        {
            value = default;
            return false;
        }

        int nameLength = body[GuidSize + 1];
        if (body.Length != PlayerProfileHeaderSize + nameLength)
        {
            value = default;
            return false;
        }

        ReadOnlySpan<byte> name = body.Slice(PlayerProfileHeaderSize, nameLength);
        value = new PlayerProfile(
            FixedString64.From(Encoding.UTF8.GetString(name)),
            new ContentId<ClassDefinition>(new Guid(body.Slice(0, GuidSize))),
            body[GuidSize]);
        return true;
    }

    /// <summary>Writes the body of an <c>NpcState</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">State to encode.</param>
    /// <remarks>
    /// <c>16-byte definition, i32 spawnIndex, i64 respawnTick</c>. The focus target is a server handle
    /// and is never encoded; a client infers an NPC's target from the combat events it already receives.
    /// </remarks>
    public static void WriteNpcState(IBufferWriter<byte> writer, in NpcState value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(NpcStateBodySize);
        if (!value.Definition.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The NPC definition identity could not be encoded.", nameof(value));
        }

        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(GuidSize), value.SpawnIndex);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(GuidSize + sizeof(int)), value.RespawnTick);
        writer.Advance(NpcStateBodySize);
    }

    /// <summary>Reads the body of an <c>NpcState</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded state with no target.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadNpcState(ReadOnlySpan<byte> body, out NpcState value)
    {
        if (body.Length != NpcStateBodySize)
        {
            value = default;
            return false;
        }

        value = new NpcState(
            new ContentId<NpcDefinition>(new Guid(body.Slice(0, GuidSize))),
            EntityHandle.None,
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(GuidSize)),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice(GuidSize + sizeof(int))));
        return true;
    }

    /// <summary>Writes the body of a <c>GroundItem</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Stack to encode.</param>
    /// <remarks><c>16-byte item, i32 amount, i64 despawnTick</c>.</remarks>
    public static void WriteGroundItem(IBufferWriter<byte> writer, in GroundItem value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(GroundItemBodySize);
        if (!value.Item.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The item identity could not be encoded.", nameof(value));
        }

        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(GuidSize), value.Amount);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(GuidSize + sizeof(int)), value.DespawnTick);
        writer.Advance(GroundItemBodySize);
    }

    /// <summary>Reads the body of a <c>GroundItem</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded stack.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadGroundItem(ReadOnlySpan<byte> body, out GroundItem value)
    {
        if (body.Length != GroundItemBodySize)
        {
            value = default;
            return false;
        }

        value = new GroundItem(
            new ContentId<ItemDefinition>(new Guid(body.Slice(0, GuidSize))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(GuidSize)),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice(GuidSize + sizeof(int))));
        return true;
    }

    /// <summary>Writes the body of an <c>InventoryState</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Inventory to encode.</param>
    /// <remarks>
    /// <c>u16 slotCount</c>, then per slot <c>u8 present</c> followed, when present, by
    /// <c>16-byte item, i32 amount</c>. The slot count is always <see cref="InventoryState.Capacity"/>,
    /// and an absent slot still occupies its 21-byte entry: that is the merged W8-A projection layout,
    /// so the body is readable by the client the engine ships today. The changed-field information is
    /// the component mask bit (<c>SnapshotComponentId.Inventory</c>): an update carries this body only
    /// when a slot actually changed.
    /// </remarks>
    public static void WriteInventory(IBufferWriter<byte> writer, in InventoryState value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteSlots(writer, value.Slots, InventoryState.Capacity);
    }

    /// <summary>Reads the body of an <c>InventoryState</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded inventory.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadInventory(ReadOnlySpan<byte> body, out InventoryState value)
    {
        value = InventoryState.Empty;
        if (!TryReadSlots(body, out ItemStack[] slots) || slots.Length != InventoryState.Capacity)
        {
            // The server always writes the full fixed-width body, so a short or padded slot count is a
            // malformed body, not a valid smaller inventory.
            return false;
        }

        var result = InventoryState.Empty;
        for (var index = 0; index < slots.Length; index++)
        {
            result = result.WithSlot(index, slots[index]);
        }

        value = result;
        return true;
    }

    /// <summary>Writes the body of an <c>EquipmentState</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Equipment to encode.</param>
    /// <remarks><c>u16 slotCount</c>, then one 21-byte entry per equipment slot.</remarks>
    public static void WriteEquipment(IBufferWriter<byte> writer, in EquipmentState value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteSlots(writer, value.Slots, EquipmentState.Capacity);
    }

    /// <summary>Reads the body of an <c>EquipmentState</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded equipment.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadEquipment(ReadOnlySpan<byte> body, out EquipmentState value)
    {
        value = EquipmentState.Empty;
        if (!TryReadSlots(body, out ItemStack[] slots) || slots.Length != EquipmentState.Capacity)
        {
            return false;
        }

        var result = EquipmentState.Empty;
        for (var index = 0; index < EquipmentState.Capacity; index++)
        {
            result = result.With(index, slots[index]);
        }

        value = result;
        return true;
    }

    /// <summary>Writes the body of a <c>HotbarState</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Hotbar to encode.</param>
    /// <remarks><c>u16 slotCount</c>, then per binding <c>u8 present, 16-byte item, u8 slotType</c>.</remarks>
    public static void WriteHotbar(IBufferWriter<byte> writer, in HotbarState value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ReadOnlySpan<HotbarSlot> slots = value.Slots;
        int total = sizeof(ushort) + (slots.Length * HotbarSlotSize);
        Span<byte> body = writer.GetSpan(total);
        BinaryPrimitives.WriteUInt16LittleEndian(body, checked((ushort)slots.Length));

        var offset = sizeof(ushort);
        for (var index = 0; index < slots.Length; index++)
        {
            HotbarSlot slot = slots[index];
            body[offset] = slot.IsEmpty ? (byte)0 : (byte)1;
            if (!slot.Item.Value.TryWriteBytes(body.Slice(offset + 1, GuidSize)))
            {
                throw new ArgumentException("The hotbar item identity could not be encoded.", nameof(value));
            }

            body[offset + 1 + GuidSize] = (byte)slot.Type;
            offset += HotbarSlotSize;
        }

        writer.Advance(total);
    }

    /// <summary>Reads the body of a <c>HotbarState</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded hotbar.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadHotbar(ReadOnlySpan<byte> body, out HotbarState value)
    {
        value = HotbarState.Empty;
        if (body.Length < sizeof(ushort))
        {
            return false;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (count != HotbarState.Capacity || body.Length != sizeof(ushort) + (count * HotbarSlotSize))
        {
            return false;
        }

        var result = HotbarState.Empty;
        var offset = sizeof(ushort);
        for (var index = 0; index < count; index++)
        {
            bool present = body[offset] != 0;
            var item = new ContentId<ItemDefinition>(
                new Guid(body.Slice(offset + 1, GuidSize)));
            var type = (SlotType)body[offset + 1 + GuidSize];
            result = result.With(index, present ? new HotbarSlot(item, type) : HotbarSlot.Empty);
            offset += HotbarSlotSize;
        }

        value = result;
        return true;
    }

    /// <summary>Writes the body of a <c>QuestLog</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Quest log to encode.</param>
    /// <remarks>
    /// <c>u16 slotCount</c>, then per slot <c>16-byte quest, i32 kills0, i32 kills1, i32 kills2,
    /// i32 kills3, u8 done</c>. Empty slots carry an all-zero entry, so the body is fixed width.
    /// </remarks>
    public static void WriteQuestLog(IBufferWriter<byte> writer, in QuestLog value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(QuestLogBodySize);
        BinaryPrimitives.WriteUInt16LittleEndian(body, QuestLog.Capacity);

        var offset = sizeof(ushort);
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            QuestEntry entry = value[slot];
            if (!entry.Quest.Value.TryWriteBytes(body.Slice(offset, GuidSize)))
            {
                throw new ArgumentException("A quest identity could not be encoded.", nameof(value));
            }

            offset += GuidSize;
            BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), entry.Kills0);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), entry.Kills1);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), entry.Kills2);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), entry.Kills3);
            offset += sizeof(int);
            body[offset] = entry.Done ? (byte)1 : (byte)0;
            offset++;
        }

        writer.Advance(QuestLogBodySize);
    }

    /// <summary>Reads the body of a <c>QuestLog</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded quest log.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadQuestLog(ReadOnlySpan<byte> body, out QuestLog value)
    {
        value = default;
        if (body.Length != QuestLogBodySize)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(body) != QuestLog.Capacity)
        {
            return false;
        }

        var log = default(QuestLog);
        var offset = sizeof(ushort);
        for (var slot = 0; slot < QuestLog.Capacity; slot++)
        {
            var quest = new ContentId<QuestDefinition>(new Guid(body.Slice(offset, GuidSize)));
            offset += GuidSize;

            var kills0 = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
            offset += sizeof(int);
            var kills1 = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
            offset += sizeof(int);
            var kills2 = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
            offset += sizeof(int);
            var kills3 = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
            offset += sizeof(int);
            var done = body[offset] != 0;
            offset++;

            log = log.With(slot, new QuestEntry(quest, kills0, kills1, kills2, kills3, done));
        }

        value = log;
        return true;
    }

    /// <summary>Writes the body of a <c>Progression</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Progression to encode.</param>
    /// <remarks>
    /// <c>i64 experience, i32 level, i32 statPoints, i32 strength, i32 endurance, i32 intelligence,
    /// i32 agility, i32 will</c>.
    /// </remarks>
    public static void WriteProgression(IBufferWriter<byte> writer, in Progression value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(ProgressionBodySize);
        BinaryPrimitives.WriteInt64LittleEndian(body, value.Experience);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long)), value.Level);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + sizeof(int)), value.StatPoints);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + (2 * sizeof(int))), value.Strength);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + (3 * sizeof(int))), value.Endurance);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + (4 * sizeof(int))), value.Intelligence);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + (5 * sizeof(int))), value.Agility);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long) + (6 * sizeof(int))), value.Will);
        var custom = value.CustomStats.Values;
        for (var index = 0; index < StatValues.Capacity; index++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(
                body.Slice(sizeof(long) + ((7 + index) * sizeof(int))),
                custom[index]);
        }

        writer.Advance(ProgressionBodySize);
    }

    /// <summary>Reads the body of a <c>Progression</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded progression.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadProgression(ReadOnlySpan<byte> body, out Progression value)
    {
        if (body.Length != ProgressionBodySize)
        {
            value = default;
            return false;
        }

        var custom = StatValues.Zero;
        for (var index = 0; index < StatValues.Capacity; index++)
        {
            custom = custom.With(
                index,
                BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + ((7 + index) * sizeof(int)))));
        }

        value = new Progression(
            BinaryPrimitives.ReadInt64LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + sizeof(int))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + (2 * sizeof(int)))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + (3 * sizeof(int)))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + (4 * sizeof(int)))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + (5 * sizeof(int)))),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long) + (6 * sizeof(int)))),
            custom);
        return true;
    }

    /// <summary>Writes the body of a <c>Combat</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Combat state to encode.</param>
    /// <remarks><c>i64 lastAttackTick, i32 cooldownTicks, i64 lastHitTick, i64 fightUntilTick, i64 aggressionTick,
    /// i64 protectedUntilTick</c>. The target is a server handle.</remarks>
    public static void WriteCombat(IBufferWriter<byte> writer, in Combat value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(CombatBodySize);
        BinaryPrimitives.WriteInt64LittleEndian(body, value.LastAttackTick);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(long)), value.CooldownTicks);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(sizeof(long) + sizeof(int)), value.LastHitTick);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice((2 * sizeof(long)) + sizeof(int)), value.FightUntilTick);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice((3 * sizeof(long)) + sizeof(int)), value.AggressionTick);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice((4 * sizeof(long)) + sizeof(int)), value.ProtectedUntilTick);
        writer.Advance(CombatBodySize);
    }

    /// <summary>Reads the body of a <c>Combat</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded combat state with no target.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadCombat(ReadOnlySpan<byte> body, out Combat value)
    {
        if (body.Length != CombatBodySize)
        {
            value = default;
            return false;
        }

        value = new Combat(
            EntityHandle.None,
            BinaryPrimitives.ReadInt64LittleEndian(body),
            BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(long))),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice(sizeof(long) + sizeof(int))),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice((2 * sizeof(long)) + sizeof(int))),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice((3 * sizeof(long)) + sizeof(int))),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice((4 * sizeof(long)) + sizeof(int))));
        return true;
    }

    /// <summary>Writes the body of an <c>Aggro</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Threat state to encode.</param>
    /// <remarks><c>i32 threat, i64 lastUpdatedTick</c>. The target is a server handle.</remarks>
    public static void WriteAggro(IBufferWriter<byte> writer, in Aggro value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(AggroBodySize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.Threat);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(sizeof(int)), value.LastUpdatedTick);
        writer.Advance(AggroBodySize);
    }

    /// <summary>Reads the body of an <c>Aggro</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded threat state with no target.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadAggro(ReadOnlySpan<byte> body, out Aggro value)
    {
        if (body.Length != AggroBodySize)
        {
            value = default;
            return false;
        }

        value = new Aggro(
            EntityHandle.None,
            BinaryPrimitives.ReadInt32LittleEndian(body),
            BinaryPrimitives.ReadInt64LittleEndian(body.Slice(sizeof(int))));
        return true;
    }

    /// <summary>Writes the body of a <c>PathFollow</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Path to encode.</param>
    /// <remarks><c>u64 steps0, u64 steps1, u8 length, u8 index</c>.</remarks>
    public static void WritePathFollow(IBufferWriter<byte> writer, in PathFollow value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(PathFollowBodySize);
        BinaryPrimitives.WriteInt32LittleEndian(body, value.Waypoint.X);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(sizeof(int)), value.Waypoint.Y);
        body[2 * sizeof(int)] = value.Active ? (byte)1 : (byte)0;
        writer.Advance(PathFollowBodySize);
    }

    /// <summary>Reads the body of a <c>PathFollow</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded path.</param>
    /// <returns><see langword="true"/> when the body has the declared shape and the path is consistent.</returns>
    public static bool TryReadPathFollow(ReadOnlySpan<byte> body, out PathFollow value)
    {
        value = PathFollow.Empty;
        if (body.Length != PathFollowBodySize)
        {
            return false;
        }

        value = new PathFollow(
            new CryBits.Core.Math.WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body),
                BinaryPrimitives.ReadInt32LittleEndian(body.Slice(sizeof(int)))),
            body[2 * sizeof(int)] != 0);
        return true;
    }

    /// <summary>Writes the body of a <c>Spawn</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Spawn binding to encode.</param>
    /// <remarks>
    /// <c>16-byte definition, i32 spawnTileX, i32 spawnTileY, i32 respawnSeconds, i64 respawnAtTick,
    /// 16-byte spawnMap</c>.
    /// </remarks>
    public static void WriteSpawn(IBufferWriter<byte> writer, in Spawn value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(SpawnBodySize);
        if (!value.Definition.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The NPC definition identity could not be encoded.", nameof(value));
        }

        var offset = GuidSize;
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), value.SpawnTile.X);
        offset += sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), value.SpawnTile.Y);
        offset += sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), value.RespawnSeconds);
        offset += sizeof(int);
        BinaryPrimitives.WriteInt64LittleEndian(body.Slice(offset), value.RespawnAtTick);
        offset += sizeof(long);

        if (!value.SpawnMap.Value.TryWriteBytes(body.Slice(offset, GuidSize)))
        {
            throw new ArgumentException("The spawn map identity could not be encoded.", nameof(value));
        }

        writer.Advance(SpawnBodySize);
    }

    /// <summary>Reads the body of a <c>Spawn</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded spawn binding.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadSpawn(ReadOnlySpan<byte> body, out Spawn value)
    {
        if (body.Length != SpawnBodySize)
        {
            value = default;
            return false;
        }

        var offset = GuidSize;
        int spawnX = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
        offset += sizeof(int);
        int spawnY = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
        offset += sizeof(int);
        int respawnSeconds = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
        offset += sizeof(int);
        long respawnAtTick = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(offset));
        offset += sizeof(long);

        value = new Spawn(
            new ContentId<NpcDefinition>(new Guid(body.Slice(0, GuidSize))),
            new CryBits.Core.Math.TilePosition(spawnX, spawnY),
            respawnSeconds,
            respawnAtTick,
            new MapId(new Guid(body.Slice(offset, GuidSize))));
        return true;
    }

    /// <summary>Writes the body of a <c>ZoneTransfer</c> component.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="value">Transfer to encode.</param>
    /// <remarks>
    /// <c>16-byte targetZone, 16-byte targetMap, i32 tileX, i32 tileY, u8 state</c>. The target zone id
    /// is a client-visible identity; a client never receives the transfer's server bookkeeping.
    /// </remarks>
    public static void WriteZoneTransfer(IBufferWriter<byte> writer, in ZoneTransfer value)
    {
        ArgumentNullException.ThrowIfNull(writer);

        Span<byte> body = writer.GetSpan(ZoneTransferBodySize);
        if (!value.TargetZone.Value.TryWriteBytes(body.Slice(0, GuidSize)))
        {
            throw new ArgumentException("The target zone identity could not be encoded.", nameof(value));
        }

        if (!value.TargetMap.Value.TryWriteBytes(body.Slice(GuidSize, GuidSize)))
        {
            throw new ArgumentException("The target map identity could not be encoded.", nameof(value));
        }

        var offset = 2 * GuidSize;
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), value.TargetPosition.X);
        offset += sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), value.TargetPosition.Y);
        offset += sizeof(int);
        body[offset] = (byte)value.State;
        writer.Advance(ZoneTransferBodySize);
    }

    /// <summary>Reads the body of a <c>ZoneTransfer</c> component.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="value">Decoded transfer.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    public static bool TryReadZoneTransfer(ReadOnlySpan<byte> body, out ZoneTransfer value)
    {
        value = default;
        if (body.Length != ZoneTransferBodySize)
        {
            return false;
        }

        var offset = 2 * GuidSize;
        int x = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
        offset += sizeof(int);
        int y = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
        offset += sizeof(int);

        var state = (TransferState)body[offset];
        if (!Enum.IsDefined(state))
        {
            return false;
        }

        value = new ZoneTransfer(
            new ZoneId(new Guid(body.Slice(0, GuidSize))),
            new MapId(new Guid(body.Slice(GuidSize, GuidSize))),
            new CryBits.Core.Math.TilePosition(x, y),
            state);
        return true;
    }

    /// <summary>Writes a fixed-slot item family body.</summary>
    /// <param name="writer">Destination buffer writer.</param>
    /// <param name="slots">Slots to encode, in slot order.</param>
    /// <param name="capacity">The declared slot count.</param>
    private static void WriteSlots(IBufferWriter<byte> writer, ReadOnlySpan<ItemStack> slots, int capacity)
    {
        if (slots.Length < capacity)
        {
            throw new ArgumentException(
                "The slot buffer holds " + slots.Length.ToString(CultureInfo.InvariantCulture)
                    + " slot(s) but the body declares " + capacity.ToString(CultureInfo.InvariantCulture) + ".",
                nameof(slots));
        }

        int total = sizeof(ushort) + (capacity * ItemSlotSize);
        Span<byte> body = writer.GetSpan(total);
        BinaryPrimitives.WriteUInt16LittleEndian(body, checked((ushort)capacity));

        var offset = sizeof(ushort);
        for (var index = 0; index < capacity; index++)
        {
            ItemStack slot = slots[index];
            bool present = !slot.IsEmpty;
            body[offset] = present ? (byte)1 : (byte)0;

            if (present)
            {
                if (!slot.Item.Value.TryWriteBytes(body.Slice(offset + 1, GuidSize)))
                {
                    throw new ArgumentException("An item identity could not be encoded.", nameof(slots));
                }

                BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset + 1 + GuidSize), slot.Amount);
            }
            else
            {
                body.Slice(offset + 1, GuidSize).Clear();
                BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset + 1 + GuidSize), 0);
            }

            offset += ItemSlotSize;
        }

        writer.Advance(total);
    }

    /// <summary>Reads a fixed-slot item family body.</summary>
    /// <param name="body">Encoded body.</param>
    /// <param name="slots">Decoded slots, in slot order.</param>
    /// <returns><see langword="true"/> when the body has the declared shape.</returns>
    private static bool TryReadSlots(ReadOnlySpan<byte> body, out ItemStack[] slots)
    {
        slots = [];
        if (body.Length < sizeof(ushort))
        {
            return false;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (body.Length != sizeof(ushort) + (count * ItemSlotSize))
        {
            return false;
        }

        slots = new ItemStack[count];
        var offset = sizeof(ushort);
        for (var index = 0; index < count; index++)
        {
            if (body[offset] != 0)
            {
                slots[index] = new ItemStack(
                    new ContentId<ItemDefinition>(
                        new Guid(body.Slice(offset + 1, GuidSize))),
                    BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset + 1 + GuidSize)));
            }

            offset += ItemSlotSize;
        }

        return true;
    }

    /// <summary>Clamps a direction onto the declared wire range.</summary>
    /// <param name="direction">Direction to encode.</param>
    /// <returns>The direction byte, or zero for an out-of-range value.</returns>
    private static byte EncodeDirection(CryBits.Core.Math.Direction direction) =>
        direction is >= CryBits.Core.Math.Direction.None and <= CryBits.Core.Math.Direction.Left
            ? (byte)direction
            : (byte)CryBits.Core.Math.Direction.None;
}
