using CryBits.Gameplay.Shared.Registration;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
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
/// <item><description><c>MovementState</c> (3): <c>u8 heading, u8 pace, u8 moving</c>.</description></item>
/// <item><description>
/// <c>Appearance</c> (39): <c>16-byte asset id, i32 palette, u8 gender, u8 hair, u8 body, 16-byte look id</c>.
/// </description></item>
/// <item><description>
/// <c>Inventory</c> (<c>2 + n * 21</c>): <c>u16 slotCount</c>, then per slot <c>u8 present</c> followed,
/// when present, by <c>16-byte item id, i32 amount</c>.
/// </description></item>
/// </list>
/// <para>
/// The canonical body layout is not owned here. Per ADR-034, W7-F owns the replication and
/// component-body codec (including the <c>MovementState</c> body, protocol id 2) and W4-H owns the inventory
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
    private const int AppearanceBodySize = 39;
    private const int InventoryHeaderSize = 2;
    private const int InventorySlotSize = 1 + 16 + sizeof(int);
    private const int GuidSize = 16;

    private readonly Dictionary<ushort, Func<ReadOnlySpan<byte>, object?>> _shared = [];

    /// <summary>Creates a reader for the components of a game.</summary>
    /// <param name="game">The game whose seen components are read as their structs.</param>
    public ReplicaComponentBodyReader(GameModel game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.VisitComponents(new Readers(this, [.. game.OwnerComponents, .. game.PublicComponents]));
    }

    /// <summary>The reader for the engine's own components.</summary>
    public static ReplicaComponentBodyReader Default { get; } = new(RpgShared.Model);

    private sealed class Readers(ReplicaComponentBodyReader reader, HashSet<ushort> seen) : IComponentVisitor
    {
        public void Component<T>(string name, ushort number)
            where T : unmanaged
        {
            if (seen.Contains(number))
            {
                reader._shared[number] = static body => ComponentBytes.TryRead<T>(body, out var value) ? value : null;
            }
        }
    }

    /// <inheritdoc />
    public ReplicaComponentSet Read(ReadOnlySpan<byte> components)
    {
        PositionView? position = null;
        MovementView? movement = null;
        AppearanceView? appearance = null;
        InventoryView? inventory = null;
        InventoryDeltaView? inventoryDelta = null;
        InventoryView? equipment = null;
        ProgressionView? progression = null;
        ImmutableArray<object>.Builder? shared = null;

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
                    else if (TryReadBag(body, out InventoryView decodedInventory))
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

                default:
                    if (_shared.TryGetValue(id, out var read) && read(body) is { } component)
                    {
                        (shared ??= ImmutableArray.CreateBuilder<object>()).Add(component);
                    }

                    // Unknown component: forward compatible by design.
                    break;
            }
        }

        return new ReplicaComponentSet(position, appearance, inventory, movement)
        {
            InventoryDelta = inventoryDelta,
            Equipment = equipment,
            Progression = progression,
            Components = shared?.ToImmutable() ?? [],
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
            return TryReadBag(body, out inventory);
        }

        if (!TryReadInventoryDeltaView(body, baseline.Slots.Length, out InventoryDeltaView delta))
        {
            return false;
        }

        inventory = delta.Apply(baseline);
        return true;
    }

    private static bool TryReadInventoryDeltaView(ReadOnlySpan<byte> body, out InventoryDeltaView delta) =>
        TryReadInventoryDeltaView(body, CryBits.Gameplay.Shared.Inventory.InventoryState.Capacity, out delta);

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

    // A bag stops at its last used slot on the wire.
    private static bool TryReadBag(ReadOnlySpan<byte> body, out InventoryView inventory)
    {
        if (!TryReadInventory(body, out inventory)
            || inventory.Slots.Length > CryBits.Gameplay.Shared.Inventory.InventoryState.Capacity)
        {
            return false;
        }

        var empty = CryBits.Gameplay.Shared.Inventory.InventoryState.Capacity - inventory.Slots.Length;
        inventory = new InventoryView([.. inventory.Slots, .. Enumerable.Repeat(InventorySlotView.Empty, empty)]);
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

}
