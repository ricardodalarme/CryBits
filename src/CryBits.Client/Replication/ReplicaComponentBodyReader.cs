using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Networking.Snapshots;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace CryBits.Client.Replication;

/// <summary>
/// The default projection from snapshot component bodies to presentation views.
/// </summary>
/// <remarks>
/// <para>
/// A component set is a sequence of <c>u16 id, u16 length, bytes[length]</c> entries, exactly the
/// envelope the protocol codec already validated. This reader understands the components the
/// presentation layer renders and drops every other id, so a newer server can add a component without
/// breaking an older client.
/// </para>
/// <para>
/// All integers are little-endian. A body must match its declared length exactly; a body that is too
/// short, too long, or internally inconsistent is dropped like an unknown id, and a truncated entry
/// header ends the scan. Facing values outside the four cardinal directions plus
/// <see cref="Direction.None"/> are dropped to <see cref="Direction.None"/> rather than surfacing an
/// out-of-range value to a renderer.
/// </para>
/// <para>
/// The layouts are:
/// </para>
/// <list type="bullet">
/// <item><description><c>Position</c> (17): <c>i32 tileX, i32 tileY, i32 worldX, i32 worldY, u8 facing</c>.</description></item>
/// <item><description><c>Movement</c> (3): <c>u8 heading, u8 pace, u8 moving</c>.</description></item>
/// <item><description><c>Vitals</c> (16): <c>i32 hp, i32 mp, i32 maxHp, i32 maxMp</c>.</description></item>
/// <item><description>
/// <c>Appearance</c> (39): <c>16-byte asset id, i32 palette, u8 gender, u8 hair, u8 body, 16-byte look id</c>.
/// </description></item>
/// <item><description>
/// <c>Inventory</c> (<c>2 + n * 21</c>): <c>u16 slotCount</c>, then per slot <c>u8 present</c> followed,
/// when present, by <c>16-byte item id, i32 amount</c>.
/// </description></item>
/// <item><description>
/// <c>QuestLog</c> (<c>2 + 128 * 33 = 4226</c>): <c>u16 slotCount</c>, then per slot <c>16-byte quest id,
/// i32 kills0, i32 kills1, i32 kills2, i32 kills3, u8 done</c>. The slot count must be 32.
/// </description></item>
/// <item><description>
/// <c>Hotbar</c> (<c>2 + 10 * 18 = 182</c>): <c>u16 slotCount</c>, then per slot <c>u8 present</c>
/// followed by <c>16-byte item id, u8 slotType</c>. The slot count must be 10 and the slot type must be
/// one of the declared values.
/// </description></item>
/// </list>
/// <para>
/// The canonical body layout is not owned here. Per ADR-034, W7-F owns the replication and
/// component-body codec (including the <c>Movement</c> body, protocol id 2) and W4-H owns the inventory
/// changed-field mask and slot layout; this reader is the client's provisional projection of those
/// layouts until the canonical codec supersedes it behind <see cref="IReplicaComponentReader"/>. A
/// mismatch must degrade, not crash: a body whose length or internal shape does not match is dropped
/// exactly like an unknown id, and the component is absent. Prediction then seeds an idle step, so a
/// body this build cannot read stops the character instead of throwing on the frame path. The golden
/// vector and parity tests pin the provisional layout so a silent drift fails the build.
/// </para>
/// </remarks>
public sealed class ReplicaComponentBodyReader : IReplicaComponentReader
{
    private const int EntryHeaderSize = 4;
    private const int PositionBodySize = 17;
    private const int MovementBodySize = 3;
    private const int VitalsBodySize = 16;
    private const int AppearanceBodySize = 39;
    private const int InventoryHeaderSize = 2;
    private const int InventorySlotSize = 1 + 16 + sizeof(int);
    private const int GuidSize = 16;
    private const int QuestLogHeaderSize = sizeof(ushort);
    private const int QuestLogCapacity = QuestLogView.Capacity;
    private const int QuestLogSlotSize = GuidSize + (4 * sizeof(int)) + 1;
    private const int QuestLogBodySize = QuestLogHeaderSize + (QuestLogCapacity * QuestLogSlotSize);
    private const int HotbarHeaderSize = sizeof(ushort);
    private const int HotbarSlotSize = 1 + GuidSize + 1;
    private const int HotbarBodySize = HotbarHeaderSize + (HotbarView.Capacity * HotbarSlotSize);
    private const int CustomVitalsCapacity = 14;
    private const int CustomVitalsBodySize = CustomVitalsCapacity * 2 * sizeof(int);

    /// <summary>The default reader.</summary>
    public static ReplicaComponentBodyReader Default { get; } = new();

    /// <inheritdoc />
    public ReplicaComponentSet Read(ReadOnlySpan<byte> components)
    {
        PositionView? position = null;
        MovementView? movement = null;
        VitalsView? vitals = null;
        AppearanceView? appearance = null;
        InventoryView? inventory = null;
        InventoryDeltaView? inventoryDelta = null;
        InventoryView? equipment = null;
        ProfileView? profile = null;
        ProgressionView? progression = null;
        ContentId<NpcDefinition>? npc = null;
        GroundItemView? groundItem = null;
        QuestLogView? questLog = null;
        HotbarView? hotbar = null;
        CustomVitalsView? customVitals = null;
        ActiveStatusesView? activeStatuses = null;
        SpellbookView? spellbook = null;
        CastingView? casting = null;
        EventViewsView? events = null;
        EmoteView? emote = null;
        NameStyleView? nameStyle = null;
        ImmutableArray<string>? textValues = null;

        var offset = 0;
        while (components.Length - offset >= EntryHeaderSize)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(components[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(components[(offset + sizeof(ushort))..]);
            offset += EntryHeaderSize;

            if (length > components.Length - offset)
            {
                // The envelope is already validated by the protocol codec; a truncated entry here can
                // only come from a body this build does not understand. Stop scanning and keep what
                // was decoded.
                break;
            }

            ReadOnlySpan<byte> body = components.Slice(offset, length);
            offset += length;

            switch (id)
            {
                case SnapshotComponentId.Position:
                    if (TryReadPosition(body, out PositionView decodedPosition))
                    {
                        position = decodedPosition;
                    }

                    break;

                case SnapshotComponentId.Movement:
                    if (TryReadMovement(body, out MovementView decodedMovement))
                    {
                        movement = decodedMovement;
                    }

                    break;

                case SnapshotComponentId.Vitals:
                    if (body.Length == VitalsBodySize)
                    {
                        vitals = new VitalsView(
                            BinaryPrimitives.ReadInt32LittleEndian(body),
                            BinaryPrimitives.ReadInt32LittleEndian(body[sizeof(int)..]),
                            BinaryPrimitives.ReadInt32LittleEndian(body[(2 * sizeof(int))..]),
                            BinaryPrimitives.ReadInt32LittleEndian(body[(3 * sizeof(int))..]));
                    }

                    break;

                case SnapshotComponentId.Appearance:
                    if (TryReadAppearance(body, out AppearanceView decodedAppearance))
                    {
                        appearance = decodedAppearance;
                    }

                    break;

                case SnapshotComponentId.Inventory:
                    if (body.Length >= InventoryHeaderSize
                        && BinaryPrimitives.ReadUInt16LittleEndian(body) == ushort.MaxValue)
                    {
                        if (TryReadInventoryDeltaView(body, out InventoryDeltaView decodedDelta))
                        {
                            inventoryDelta = decodedDelta;
                            inventory = null;
                        }
                    }
                    else if (TryReadInventory(body, out InventoryView decodedInventory))
                    {
                        inventory = decodedInventory;
                        inventoryDelta = null;
                    }

                    break;

                case SnapshotComponentId.Equipment:
                    if (TryReadInventory(body, out InventoryView decodedEquipment))
                    {
                        equipment = decodedEquipment;
                    }

                    break;

                // u8[16] class, u8 access level, u8 name length, UTF-8 name.
                case SnapshotComponentId.PlayerProfile:
                    if (body.Length >= GuidSize + 2 && body.Length == GuidSize + 2 + body[GuidSize + 1])
                    {
                        profile = new ProfileView(
                            System.Text.Encoding.UTF8.GetString(body[(GuidSize + 2)..]),
                            new ContentId<ClassDefinition>(new Guid(body[..GuidSize])));
                    }

                    break;

                // i64 experience, then i32 level, stat points, five attributes and 32 custom stats.
                case SnapshotComponentId.Progression:
                    if (body.Length == sizeof(long) + ((7 + 32) * sizeof(int)))
                    {
                        var custom = ImmutableArray.CreateBuilder<int>(32);
                        for (var index = 0; index < 32; index++)
                        {
                            custom.Add(ReadInt(body, 7 + index));
                        }

                        progression = new ProgressionView(
                            BinaryPrimitives.ReadInt64LittleEndian(body),
                            ReadInt(body, 0),
                            ReadInt(body, 1),
                            ReadInt(body, 2),
                            ReadInt(body, 3),
                            ReadInt(body, 4),
                            ReadInt(body, 5),
                            ReadInt(body, 6),
                            custom.MoveToImmutable());
                    }

                    break;

                // u8[16] definition, i32 spawn index, i64 respawn tick.
                case SnapshotComponentId.NpcState:
                    if (body.Length == GuidSize + sizeof(int) + sizeof(long))
                    {
                        npc = new ContentId<NpcDefinition>(new Guid(body[..GuidSize]));
                    }

                    break;

                // u8[16] item, i32 amount, i64 despawn tick.
                case SnapshotComponentId.GroundItem:
                    if (body.Length == GuidSize + sizeof(int) + sizeof(long))
                    {
                        groundItem = new GroundItemView(
                            new ContentId<ItemDefinition>(new Guid(body[..GuidSize])),
                            BinaryPrimitives.ReadInt32LittleEndian(body[GuidSize..]));
                    }

                    break;

                // u16 slot count, then per slot u8[16] quest, i32 kills[4], u8 done.
                case SnapshotComponentId.QuestLog:
                    if (TryReadQuestLog(body, out QuestLogView decodedQuestLog))
                    {
                        questLog = decodedQuestLog;
                    }

                    break;

                // u16 slot count, then per slot u8 present, u8[16] item, u8 slot type.
                case SnapshotComponentId.Hotbar:
                    if (TryReadHotbar(body, out HotbarView decodedHotbar))
                    {
                        hotbar = decodedHotbar;
                    }

                    break;

                case SnapshotComponentId.CustomVitals:
                    if (body.Length == CustomVitalsBodySize)
                    {
                        var currents = ImmutableArray.CreateBuilder<int>(CustomVitalsCapacity);
                        var maximums = ImmutableArray.CreateBuilder<int>(CustomVitalsCapacity);
                        for (var index = 0; index < CustomVitalsCapacity; index++)
                        {
                            currents.Add(BinaryPrimitives.ReadInt32LittleEndian(body[(index * 2 * sizeof(int))..]));
                            maximums.Add(BinaryPrimitives.ReadInt32LittleEndian(
                                body[((index * 2 * sizeof(int)) + sizeof(int))..]));
                        }

                        customVitals = new CustomVitalsView(currents.MoveToImmutable(), maximums.MoveToImmutable());
                    }

                    break;

                case SnapshotComponentId.ActiveStatuses:
                    if (body.Length >= 1)
                    {
                        const int entrySize = 16 + 16 + 8 + 4 + 1;
                        var count = body[0];
                        if (count <= 16 && body.Length == 1 + (count * entrySize))
                        {
                            var entries = ImmutableArray.CreateBuilder<ActiveStatusView>(count);
                            var statusOffset = 1;
                            for (var index = 0; index < count; index++)
                            {
                                var statusId = new ContentId<StatusDefinition>(new Guid(body.Slice(statusOffset, 16)));
                                statusOffset += 16;
                                var caster = new EntityKey(new Guid(body.Slice(statusOffset, 16)));
                                statusOffset += 16;
                                var expiresAt = BinaryPrimitives.ReadInt64LittleEndian(body[statusOffset..]);
                                statusOffset += 8;
                                var shield = BinaryPrimitives.ReadInt32LittleEndian(body[statusOffset..]);
                                statusOffset += 4;
                                var stacks = body[statusOffset++];
                                entries.Add(new ActiveStatusView(statusId, caster, expiresAt, shield, stacks));
                            }

                            activeStatuses = new ActiveStatusesView(entries.MoveToImmutable());
                        }
                    }

                    break;

                case SnapshotComponentId.Spellbook:
                    if (body.Length >= 1 && body.Length == 1 + (body[0] * 24))
                    {
                        var known = ImmutableArray.CreateBuilder<KnownSpellView>(body[0]);
                        for (var index = 0; index < body[0]; index++)
                        {
                            var entry = body.Slice(1 + (index * 24), 24);
                            known.Add(new KnownSpellView(
                                new ContentId<SpellDefinition>(new Guid(entry[..16])),
                                BinaryPrimitives.ReadInt64LittleEndian(entry[16..])));
                        }

                        spellbook = new SpellbookView(known.MoveToImmutable());
                    }

                    break;

                case SnapshotComponentId.Emote:
                    if (body.Length >= sizeof(long))
                    {
                        emote = new EmoteView(
                            System.Text.Encoding.UTF8.GetString(body[sizeof(long)..]),
                            BinaryPrimitives.ReadInt64LittleEndian(body));
                    }

                    break;

                case SnapshotComponentId.NameStyle:
                    if (body.Length >= sizeof(uint))
                    {
                        nameStyle = new NameStyleView(
                            System.Text.Encoding.UTF8.GetString(body[sizeof(uint)..]),
                            BinaryPrimitives.ReadUInt32LittleEndian(body));
                    }

                    break;

                case SnapshotComponentId.TextValues:
                    if (TryReadTextValues(body, out var shown))
                    {
                        textValues = shown;
                    }

                    break;

                case SnapshotComponentId.Casting:
                    if (body.Length >= 33 && body.Length == 33 + (body[32] * 32))
                    {
                        var shots = ImmutableArray.CreateBuilder<ProjectileView>(body[32]);
                        for (var index = 0; index < body[32]; index++)
                        {
                            var entry = body.Slice(33 + (index * 32), 32);
                            shots.Add(new ProjectileView(
                                new ContentId<SpellDefinition>(new Guid(entry[..16])),
                                BinaryPrimitives.ReadInt32LittleEndian(entry[16..]),
                                BinaryPrimitives.ReadInt32LittleEndian(entry[20..]),
                                BinaryPrimitives.ReadInt32LittleEndian(entry[24..]),
                                BinaryPrimitives.ReadInt32LittleEndian(entry[28..])));
                        }

                        casting = new CastingView(
                            new ContentId<SpellDefinition>(new Guid(body[..16])),
                            BinaryPrimitives.ReadInt64LittleEndian(body[16..]),
                            BinaryPrimitives.ReadInt64LittleEndian(body[24..]),
                            shots.MoveToImmutable());
                    }

                    break;

                case SnapshotComponentId.EventViews:
                    if (body.Length >= 42 && body.Length == 42 + (body[32] * 4))
                    {
                        var seen = ImmutableArray.CreateBuilder<EventSeen>(body[32]);
                        for (var index = 0; index < body[32]; index++)
                        {
                            var packed = BinaryPrimitives.ReadUInt32LittleEndian(body[(42 + (index * 4))..]);
                            seen.Add(new EventSeen((int)(packed >> 8), (int)(packed & 0xFF)));
                        }

                        events = new EventViewsView(
                            new MapId(new Guid(body[..16])),
                            seen.MoveToImmutable(),
                            new ContentId<EventDefinition>(new Guid(body.Slice(16, 16))),
                            body[33],
                            BinaryPrimitives.ReadInt32LittleEndian(body[34..]),
                            BinaryPrimitives.ReadInt32LittleEndian(body[38..]));
                    }

                    break;

                default:
                    // Unknown component: forward compatible by design.
                    break;
            }
        }

        return new ReplicaComponentSet(position, vitals, appearance, inventory, movement)
        {
            InventoryDelta = inventoryDelta,
            Equipment = equipment,
            Profile = profile,
            Progression = progression,
            Npc = npc,
            GroundItem = groundItem,
            QuestLog = questLog,
            Hotbar = hotbar,
            CustomVitals = customVitals,
            ActiveStatuses = activeStatuses,
            Spellbook = spellbook,
            Casting = casting,
            Events = events,
            Emote = emote,
            NameStyle = nameStyle,
            TextValues = textValues,
        };
    }

    private static int ReadInt(ReadOnlySpan<byte> body, int index) =>
        BinaryPrimitives.ReadInt32LittleEndian(body[(sizeof(long) + (index * sizeof(int)))..]);

    private static bool TryReadPosition(ReadOnlySpan<byte> body, out PositionView position)
    {
        position = PositionView.Zero;
        if (body.Length != PositionBodySize)
        {
            return false;
        }

        byte facing = body[4 * sizeof(int)];
        position = new PositionView(
            new TilePosition(
                BinaryPrimitives.ReadInt32LittleEndian(body),
                BinaryPrimitives.ReadInt32LittleEndian(body[sizeof(int)..])),
            new WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body[(2 * sizeof(int))..]),
                BinaryPrimitives.ReadInt32LittleEndian(body[(3 * sizeof(int))..])),
            facing <= (byte)Direction.Left ? (Direction)facing : Direction.None);

        return true;
    }

    private static bool TryReadMovement(ReadOnlySpan<byte> body, out MovementView movement)
    {
        movement = MovementView.Idle;
        if (body.Length != MovementBodySize)
        {
            return false;
        }

        movement = new MovementView(
            body[0],
            body[1] == (byte)MovementPace.Run ? MovementPace.Run : MovementPace.Walk,
            body[2] != 0);
        return true;
    }

    private static bool TryReadAppearance(ReadOnlySpan<byte> body, out AppearanceView appearance)
    {
        appearance = AppearanceView.Blank;
        if (body.Length != AppearanceBodySize)
        {
            return false;
        }

        appearance = new AppearanceView(
            new AssetId(new Guid(body[..GuidSize])),
            BinaryPrimitives.ReadInt32LittleEndian(body[GuidSize..]),
            body[GuidSize + sizeof(int)],
            body[GuidSize + sizeof(int) + 1],
            body[GuidSize + sizeof(int) + 2],
            new ContentId<LookDefinition>(new Guid(body[(AppearanceBodySize - GuidSize)..])));

        return true;
    }

    private static bool TryReadTextValues(ReadOnlySpan<byte> body, out ImmutableArray<string> values)
    {
        values = [];
        if (body.IsEmpty)
        {
            return false;
        }

        var read = ImmutableArray.CreateBuilder<string>(body[0]);
        var offset = 1;
        for (var index = 0; index < body[0]; index++)
        {
            if (offset >= body.Length || offset + 1 + body[offset] > body.Length)
            {
                return false;
            }

            read.Add(System.Text.Encoding.UTF8.GetString(body.Slice(offset + 1, body[offset])));
            offset += 1 + body[offset];
        }

        values = read.ToImmutable();
        return true;
    }

    /// <summary>
    /// Decodes a changed-slot inventory delta (or full inventory body) and merges it onto <paramref name="baseline"/>.
    /// </summary>
    public static bool TryReadInventoryDelta(
        ReadOnlySpan<byte> body,
        InventoryView baseline,
        out InventoryView inventory)
    {
        inventory = baseline;
        if (baseline is null || baseline.Slots.IsDefault)
        {
            return false;
        }

        if (body.Length < InventoryHeaderSize)
        {
            return false;
        }

        ushort header = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (header != ushort.MaxValue)
        {
            return TryReadInventory(body, out inventory);
        }

        if (!TryReadInventoryDeltaView(body, baseline.Slots.Length, out InventoryDeltaView delta))
        {
            return false;
        }

        inventory = delta.Apply(baseline);
        return true;
    }

    private static bool TryReadInventoryDeltaView(ReadOnlySpan<byte> body, out InventoryDeltaView delta) =>
        TryReadInventoryDeltaView(body, CryBits.Contracts.Components.InventoryState.Capacity, out delta);

    private static bool TryReadInventoryDeltaView(
        ReadOnlySpan<byte> body,
        int maxSlots,
        out InventoryDeltaView delta)
    {
        delta = new InventoryDeltaView([]);
        if (maxSlots < 0 || body.Length < 2 * InventoryHeaderSize)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(body) != ushort.MaxValue)
        {
            return false;
        }

        int changed = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(InventoryHeaderSize));
        if (changed > maxSlots)
        {
            return false;
        }

        Span<bool> seen = maxSlots <= 256 ? stackalloc bool[maxSlots] : new bool[maxSlots];
        var changes = ImmutableArray.CreateBuilder<InventorySlotChange>(changed);
        var offset = 2 * InventoryHeaderSize;
        for (var i = 0; i < changed; i++)
        {
            if (offset + sizeof(ushort) + 1 > body.Length)
            {
                return false;
            }

            int slotIndex = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(offset));
            offset += sizeof(ushort);
            if (slotIndex >= maxSlots || seen[slotIndex])
            {
                return false;
            }

            seen[slotIndex] = true;
            bool present = body[offset++] != 0;
            if (!present)
            {
                changes.Add(new InventorySlotChange(slotIndex, InventorySlotView.Empty));
            }
            else
            {
                if (offset + GuidSize + sizeof(int) > body.Length)
                {
                    return false;
                }

                var item = new ContentId<ItemDefinition>(new Guid(body.Slice(offset, GuidSize)));
                offset += GuidSize;
                int amount = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
                offset += sizeof(int);
                changes.Add(new InventorySlotChange(slotIndex, new InventorySlotView(item, amount)));
            }
        }

        if (offset != body.Length)
        {
            return false;
        }

        delta = new InventoryDeltaView(changes.MoveToImmutable());
        return true;
    }

    private static bool TryReadInventory(ReadOnlySpan<byte> body, out InventoryView inventory)
    {
        inventory = InventoryView.CreateEmpty(0);
        if (body.Length < InventoryHeaderSize)
        {
            return false;
        }

        int slots = BinaryPrimitives.ReadUInt16LittleEndian(body);
        if (body.Length != InventoryHeaderSize + (slots * InventorySlotSize))
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<InventorySlotView>(slots);
        var offset = InventoryHeaderSize;
        for (var index = 0; index < slots; index++)
        {
            bool present = body[offset] != 0;
            offset++;

            if (!present)
            {
                builder.Add(InventorySlotView.Empty);
                offset += GuidSize + sizeof(int);
                continue;
            }

            builder.Add(new InventorySlotView(
                new ContentId<ItemDefinition>(new Guid(body.Slice(offset, GuidSize))),
                BinaryPrimitives.ReadInt32LittleEndian(body[(offset + GuidSize)..])));
            offset += GuidSize + sizeof(int);
        }

        inventory = new InventoryView(builder.MoveToImmutable());
        return true;
    }

    private static bool TryReadHotbar(ReadOnlySpan<byte> body, out HotbarView hotbar)
    {
        hotbar = HotbarView.Empty;
        if (body.Length != HotbarBodySize)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(body) != HotbarView.Capacity)
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<HotbarSlotView>(HotbarView.Capacity);
        var offset = HotbarHeaderSize;
        for (var slot = 0; slot < HotbarView.Capacity; slot++)
        {
            bool present = body[offset] != 0;
            byte type = body[offset + 1 + GuidSize];
            if (!present)
            {
                builder.Add(HotbarSlotView.Empty);
                offset += HotbarSlotSize;
                continue;
            }

            if (type > (byte)HotbarSlotType.Spell)
            {
                return false;
            }

            builder.Add(new HotbarSlotView(
                new ContentId<ItemDefinition>(new Guid(body.Slice(offset + 1, GuidSize))),
                (HotbarSlotType)type));
            offset += HotbarSlotSize;
        }

        hotbar = new HotbarView(builder.MoveToImmutable());
        return true;
    }

    private static bool TryReadQuestLog(ReadOnlySpan<byte> body, out QuestLogView questLog)
    {
        questLog = QuestLogView.Empty;
        if (body.Length != QuestLogBodySize)
        {
            return false;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(body) != QuestLogCapacity)
        {
            return false;
        }

        var builder = ImmutableArray.CreateBuilder<QuestEntryView>(QuestLogCapacity);
        var offset = QuestLogHeaderSize;
        for (var slot = 0; slot < QuestLogCapacity; slot++)
        {
            var quest = new ContentId<QuestDefinition>(new Guid(body.Slice(offset, GuidSize)));
            offset += GuidSize;

            int kills0 = BinaryPrimitives.ReadInt32LittleEndian(body[offset..]);
            offset += sizeof(int);
            int kills1 = BinaryPrimitives.ReadInt32LittleEndian(body[offset..]);
            offset += sizeof(int);
            int kills2 = BinaryPrimitives.ReadInt32LittleEndian(body[offset..]);
            offset += sizeof(int);
            int kills3 = BinaryPrimitives.ReadInt32LittleEndian(body[offset..]);
            offset += sizeof(int);
            bool done = body[offset] != 0;
            offset++;

            builder.Add(new QuestEntryView(quest, kills0, kills1, kills2, kills3, done));
        }

        questLog = new QuestLogView(builder.MoveToImmutable());
        return true;
    }
}
