using CryBits.Networking.Snapshots;
using CryBits.Contracts.Components;
using System.Buffers;
using System.Buffers.Binary;

namespace CryBits.Server.Replication;

/// <summary>
/// Composes one snapshot component set: <c>u16 id, u16 length, body</c> entries in ascending id order.
/// </summary>
/// <remarks>
/// <para>
/// The writer owns a reusable buffer, so encoding a spawn or an update allocates only the exact-size copy
/// <see cref="ToMemory"/> returns. The W5-D codec requires a <see cref="ReadOnlyMemory{T}"/> per record,
/// which is why the copy exists; there is no per-entry allocation and no LINQ in the write path.
/// </para>
/// <para>
/// <see cref="Mask"/> is derived from the entries actually written, never from a caller-supplied mask.
/// That keeps the update mask and the component set in agreement, which the W5-D encoder enforces.
/// </para>
/// </remarks>
public sealed class SnapshotComponentSetWriter
{
    private const int EntryHeaderSize = 4;

    private readonly ArrayBufferWriter<byte> _buffer = new(256);

    /// <summary>The changed-component mask of the entries written so far.</summary>
    public ulong Mask { get; private set; }

    /// <summary>The number of body bytes written so far, excluding entry headers.</summary>
    public int BodyBytes { get; private set; }

    /// <summary>The number of entries written so far.</summary>
    public int Count { get; private set; }

    /// <summary>The encoded length of the whole set, including entry headers.</summary>
    public int Length => _buffer.WrittenCount;

    /// <summary>Clears the set so the writer can be reused for the next entity.</summary>
    public void Reset()
    {
        _buffer.ResetWrittenCount();
        Mask = 0;
        BodyBytes = 0;
        Count = 0;
    }

    /// <summary>Writes a <c>Position</c> entry.</summary>
    /// <param name="value">Placement to encode.</param>
    public void WritePosition(in Position value)
    {
        Begin(SnapshotComponentId.Position, SnapshotComponentBodyCodec.PositionBodySize);
        SnapshotComponentBodyCodec.WritePosition(_buffer, value);
    }

    /// <summary>Writes a <c>Movement</c> entry.</summary>
    /// <param name="value">Movement to encode.</param>
    public void WriteMovement(in Movement value)
    {
        Begin(SnapshotComponentId.Movement, SnapshotComponentBodyCodec.MovementBodySize);
        SnapshotComponentBodyCodec.WriteMovement(_buffer, value);
    }

    /// <summary>Writes a <c>Vitals</c> entry.</summary>
    /// <param name="value">Vitals to encode.</param>
    public void WriteVitals(in Vitals value)
    {
        Begin(SnapshotComponentId.Vitals, SnapshotComponentBodyCodec.VitalsBodySize);
        SnapshotComponentBodyCodec.WriteVitals(_buffer, value);
    }

    /// <summary>Writes an <c>Appearance</c> entry.</summary>
    /// <param name="value">Appearance to encode.</param>
    public void WriteAppearance(in Appearance value)
    {
        Begin(SnapshotComponentId.Appearance, SnapshotComponentBodyCodec.AppearanceBodySize);
        SnapshotComponentBodyCodec.WriteAppearance(_buffer, value);
    }

    /// <summary>Writes a <c>PlayerProfile</c> entry.</summary>
    /// <param name="value">Profile to encode.</param>
    public void WritePlayerProfile(in PlayerProfile value)
    {
        Begin(
            SnapshotComponentId.PlayerProfile,
            SnapshotComponentBodyCodec.PlayerProfileHeaderSize + value.Name.Length);
        SnapshotComponentBodyCodec.WritePlayerProfile(_buffer, value);
    }

    /// <summary>Writes an <c>NpcState</c> entry.</summary>
    /// <param name="value">State to encode.</param>
    public void WriteNpcState(in NpcState value)
    {
        Begin(SnapshotComponentId.NpcState, SnapshotComponentBodyCodec.NpcStateBodySize);
        SnapshotComponentBodyCodec.WriteNpcState(_buffer, value);
    }

    /// <summary>Writes a <c>GroundItem</c> entry.</summary>
    /// <param name="value">Stack to encode.</param>
    public void WriteGroundItem(in GroundItem value)
    {
        Begin(SnapshotComponentId.GroundItem, SnapshotComponentBodyCodec.GroundItemBodySize);
        SnapshotComponentBodyCodec.WriteGroundItem(_buffer, value);
    }

    /// <summary>Writes an <c>InventoryState</c> entry.</summary>
    /// <param name="value">Inventory to encode.</param>
    public void WriteInventory(in InventoryState value)
    {
        Begin(
            SnapshotComponentId.Inventory,
            sizeof(ushort) + (InventoryState.Capacity * SnapshotComponentBodyCodec.ItemSlotSize));
        SnapshotComponentBodyCodec.WriteInventory(_buffer, value);
    }

    /// <summary>Writes only the slots of <c>InventoryState</c> that changed since <paramref name="previous"/>.</summary>
    /// <param name="previous">The last inventory state acknowledged by this observer.</param>
    /// <param name="current">The current inventory state.</param>
    /// <param name="forceSlotMask">Bitmask of slot indices that must be emitted even if equal to <paramref name="previous"/>.</param>
    public void WriteInventoryDelta(
        in InventoryState previous,
        in InventoryState current,
        uint forceSlotMask = 0)
    {
        Begin(
            SnapshotComponentId.Inventory,
            SnapshotComponentBodyCodec.InventoryDeltaBodySize(previous, current, forceSlotMask));
        SnapshotComponentBodyCodec.WriteInventoryDelta(_buffer, previous, current, forceSlotMask);
    }

    /// <summary>Writes an <c>EquipmentState</c> entry.</summary>
    /// <param name="value">Equipment to encode.</param>
    public void WriteEquipment(in EquipmentState value)
    {
        Begin(
            SnapshotComponentId.Equipment,
            sizeof(ushort) + (EquipmentState.Capacity * SnapshotComponentBodyCodec.ItemSlotSize));
        SnapshotComponentBodyCodec.WriteEquipment(_buffer, value);
    }

    /// <summary>Writes a <c>HotbarState</c> entry.</summary>
    /// <param name="value">Hotbar to encode.</param>
    public void WriteHotbar(in HotbarState value)
    {
        Begin(
            SnapshotComponentId.Hotbar,
            sizeof(ushort) + (HotbarState.Capacity * SnapshotComponentBodyCodec.HotbarSlotSize));
        SnapshotComponentBodyCodec.WriteHotbar(_buffer, value);
    }

    /// <summary>Writes a <c>QuestLog</c> entry.</summary>
    /// <param name="value">Quest log to encode.</param>
    public void WriteQuestLog(in QuestLog value)
    {
        Begin(SnapshotComponentId.QuestLog, SnapshotComponentBodyCodec.QuestLogBodySize);
        SnapshotComponentBodyCodec.WriteQuestLog(_buffer, value);
    }

    /// <summary>Writes a <c>CustomVitals</c> entry.</summary>
    /// <param name="value">Content-defined vital pools to encode.</param>
    public void WriteCustomVitals(in CustomVitals value)
    {
        Begin(SnapshotComponentId.CustomVitals, SnapshotComponentBodyCodec.CustomVitalsBodySize);
        SnapshotComponentBodyCodec.WriteCustomVitals(_buffer, value);
    }

    /// <summary>Writes an <c>ActiveStatuses</c> entry.</summary>
    /// <param name="value">Active status effects to encode.</param>
    public void WriteActiveStatuses(in ActiveStatuses value)
    {
        Begin(SnapshotComponentId.ActiveStatuses, SnapshotComponentBodyCodec.ActiveStatusesBodySize(in value));
        SnapshotComponentBodyCodec.WriteActiveStatuses(_buffer, value);
    }

    /// <summary>Writes a <c>Spellbook</c> entry.</summary>
    /// <param name="value">Known spells to encode.</param>
    public void WriteSpellbook(in Spellbook value)
    {
        Begin(SnapshotComponentId.Spellbook, SnapshotComponentBodyCodec.SpellbookBodySize(in value));
        SnapshotComponentBodyCodec.WriteSpellbook(_buffer, value);
    }

    /// <summary>Writes an <c>Emote</c> entry.</summary>
    /// <param name="value">The animation the player started.</param>
    public void WriteEmote(in Emote value)
    {
        Begin(SnapshotComponentId.Emote, SnapshotComponentBodyCodec.EmoteBodySize(in value));
        SnapshotComponentBodyCodec.WriteEmote(_buffer, value);
    }

    /// <summary>Writes a <c>Casting</c> entry.</summary>
    /// <param name="value">The cast and projectiles to encode.</param>
    public void WriteCasting(in Casting value)
    {
        Begin(SnapshotComponentId.Casting, SnapshotComponentBodyCodec.CastingBodySize(in value));
        SnapshotComponentBodyCodec.WriteCasting(_buffer, value);
    }

    /// <summary>Writes a <c>NameStyle</c> entry.</summary>
    /// <param name="value">The title and name colour.</param>
    public void WriteNameStyle(in NameStyle value)
    {
        Begin(SnapshotComponentId.NameStyle, SnapshotComponentBodyCodec.NameStyleBodySize(in value));
        SnapshotComponentBodyCodec.WriteNameStyle(_buffer, value);
    }

    /// <summary>Writes a <c>TextValues</c> entry.</summary>
    /// <param name="value">The values of the text codes.</param>
    public void WriteTextValues(in TextValues value)
    {
        Begin(SnapshotComponentId.TextValues, SnapshotComponentBodyCodec.TextValuesBodySize(in value));
        SnapshotComponentBodyCodec.WriteTextValues(_buffer, value);
    }

    /// <summary>Writes an <c>EventViews</c> entry.</summary>
    /// <param name="value">The event pages the player sees.</param>
    public void WriteEventViews(in EventViews value)
    {
        Begin(SnapshotComponentId.EventViews, SnapshotComponentBodyCodec.EventViewsBodySize(in value));
        SnapshotComponentBodyCodec.WriteEventViews(_buffer, value);
    }

    /// <summary>Writes a <c>Progression</c> entry.</summary>
    /// <param name="value">Progression to encode.</param>
    public void WriteProgression(in Progression value)
    {
        Begin(SnapshotComponentId.Progression, SnapshotComponentBodyCodec.ProgressionBodySize);
        SnapshotComponentBodyCodec.WriteProgression(_buffer, value);
    }

    /// <summary>Writes a <c>Combat</c> entry.</summary>
    /// <param name="value">Combat state to encode.</param>
    public void WriteCombat(in Combat value)
    {
        Begin(SnapshotComponentId.Combat, SnapshotComponentBodyCodec.CombatBodySize);
        SnapshotComponentBodyCodec.WriteCombat(_buffer, value);
    }

    /// <summary>Writes an <c>Aggro</c> entry.</summary>
    /// <param name="value">Threat state to encode.</param>
    public void WriteAggro(in Aggro value)
    {
        Begin(SnapshotComponentId.Aggro, SnapshotComponentBodyCodec.AggroBodySize);
        SnapshotComponentBodyCodec.WriteAggro(_buffer, value);
    }

    /// <summary>Writes a <c>PathFollow</c> entry.</summary>
    /// <param name="value">Path to encode.</param>
    public void WritePathFollow(in PathFollow value)
    {
        Begin(SnapshotComponentId.PathFollow, SnapshotComponentBodyCodec.PathFollowBodySize);
        SnapshotComponentBodyCodec.WritePathFollow(_buffer, value);
    }

    /// <summary>Writes a <c>Spawn</c> entry.</summary>
    /// <param name="value">Spawn binding to encode.</param>
    public void WriteSpawn(in Spawn value)
    {
        Begin(SnapshotComponentId.Spawn, SnapshotComponentBodyCodec.SpawnBodySize);
        SnapshotComponentBodyCodec.WriteSpawn(_buffer, value);
    }

    /// <summary>Writes a <c>ZoneTransfer</c> entry.</summary>
    /// <param name="value">Transfer to encode.</param>
    public void WriteZoneTransfer(in ZoneTransfer value)
    {
        Begin(SnapshotComponentId.ZoneTransfer, SnapshotComponentBodyCodec.ZoneTransferBodySize);
        SnapshotComponentBodyCodec.WriteZoneTransfer(_buffer, value);
    }

    /// <summary>Returns an exact-size copy of the encoded set.</summary>
    /// <returns>The component set bytes, or an empty memory when no entry was written.</returns>
    public ReadOnlyMemory<byte> ToMemory() =>
        _buffer.WrittenCount == 0
            ? ReadOnlyMemory<byte>.Empty
            : _buffer.WrittenSpan.ToArray();

    /// <summary>Writes one entry header and records the mask bit.</summary>
    /// <param name="componentId">Wire component id.</param>
    /// <param name="bodyLength">Body length the following write will produce.</param>
    private void Begin(ushort componentId, int bodyLength)
    {
        Span<byte> header = _buffer.GetSpan(EntryHeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(header, componentId);
        BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(sizeof(ushort)), checked((ushort)bodyLength));
        _buffer.Advance(EntryHeaderSize);

        Mask |= SnapshotComponentId.Mask(componentId);
        BodyBytes += bodyLength;
        Count++;
    }
}
