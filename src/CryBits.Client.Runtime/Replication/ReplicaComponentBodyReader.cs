using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Presentation.Views;
using CryBits.Protocol.Snapshots;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace CryBits.Client.Runtime.Replication;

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
/// <item><description>
/// <c>Movement</c> (11): <c>i32 targetX, i32 targetY, u8 direction, u8 pace, u8 moving</c>. The
/// destination tile and the speed are derived by the client, exactly as ADR-040 requires.
/// </description></item>
/// <item><description><c>Vitals</c> (16): <c>i32 hp, i32 mp, i32 maxHp, i32 maxMp</c>.</description></item>
/// <item><description>
/// <c>Appearance</c> (23): <c>16-byte asset id, i32 palette, u8 gender, u8 hair, u8 body</c>.
/// </description></item>
/// <item><description>
/// <c>Inventory</c> (<c>2 + n * 21</c>): <c>u16 slotCount</c>, then per slot <c>u8 present</c> followed,
/// when present, by <c>16-byte item id, i32 amount</c>.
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
    private const int MovementBodySize = 11;
    private const int VitalsBodySize = 16;
    private const int AppearanceBodySize = 23;
    private const int InventoryHeaderSize = 2;
    private const int InventorySlotSize = 1 + 16 + sizeof(int);
    private const int GuidSize = 16;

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
                    if (TryReadInventory(body, out InventoryView decodedInventory))
                    {
                        inventory = decodedInventory;
                    }

                    break;

                default:
                    // Unknown component: forward compatible by design.
                    break;
            }
        }

        return new ReplicaComponentSet(position, vitals, appearance, inventory, movement);
    }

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

        byte direction = body[2 * sizeof(int)];
        byte pace = body[(2 * sizeof(int)) + 1];
        byte moving = body[(2 * sizeof(int)) + 2];

        movement = new MovementView(
            new WorldPosition(
                BinaryPrimitives.ReadInt32LittleEndian(body),
                BinaryPrimitives.ReadInt32LittleEndian(body[sizeof(int)..])),
            direction <= (byte)Direction.Left ? (Direction)direction : Direction.None,
            pace <= (byte)MovementPace.Run ? (MovementPace)pace : MovementPace.Walk,
            moving != 0);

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
            body[GuidSize + sizeof(int) + 2]);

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
