using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;
using System.Text;

namespace CryBits.CodeGen.Snapshots;

/// <summary>
/// Generates <c>CryBits.Server.Replication.SnapshotComponentBodyCodec</c> from the replicated components
/// declared in <c>CryBits.Contracts.Components</c> (E06-04).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class SnapshotCodecGenerator : IIncrementalGenerator
{
    private const string TriggerType = "CryBits.Server.Replication.SnapshotComponentSetWriter";

    private static readonly DiagnosticDescriptor MissingMemberDiagnostic = new(
        "CBS001",
        "Replicated component schema mismatch",
        "Replicated component '{0}' is missing expected member '{1}' required by SnapshotComponentBodyCodec",
        "CryBits.CodeGen",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly (string MetadataName, string[] ExpectedMembers)[] ReplicatedComponents =
    [
        ("CryBits.Contracts.Movement.Position", ["Tile", "World", "Facing"]),
        ("CryBits.Contracts.Movement.MovementState", ["Heading", "Mode", "Moving"]),
        ("CryBits.Gameplay.Shared.Characters.Appearance", ["Sprite", "Palette", "Gender", "Hair", "Body", "Look"]),
        ("CryBits.Gameplay.Shared.Inventory.InventoryState", ["Capacity", "Slots"]),
        ("CryBits.Gameplay.Shared.Equipment.EquipmentState", ["Slots"]),
        ("CryBits.Gameplay.Shared.Progression.ProgressionState", ["Experience", "Level", "StatPoints", "Strength", "Endurance", "Intelligence", "Agility", "Will", "CustomStats"]),
    ];

    private sealed class GenerationModel(
        bool enabled,
        ImmutableArray<(string Component, string Member)> missingMembers,
        ImmutableArray<string> inspectedSchemas)
    {
        public bool Enabled { get; } = enabled;
        public ImmutableArray<(string Component, string Member)> MissingMembers { get; } = missingMembers;
        public ImmutableArray<string> InspectedSchemas { get; } = inspectedSchemas;
    }

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var modelProvider = context.CompilationProvider.Select(static (compilation, _) =>
        {
            if (compilation.GetTypeByMetadataName(TriggerType) is not { } trigger
                || !SymbolEqualityComparer.Default.Equals(trigger.ContainingAssembly, compilation.Assembly))
            {
                return new GenerationModel(false, [], []);
            }

            var missing = ImmutableArray.CreateBuilder<(string Component, string Member)>();
            var schemas = ImmutableArray.CreateBuilder<string>(ReplicatedComponents.Length);

            foreach (var (metadataName, expectedMembers) in ReplicatedComponents)
            {
                if (compilation.GetTypeByMetadataName(metadataName) is not { } symbol)
                {
                    return new GenerationModel(false, [], []);
                }

                var memberNames = symbol.GetMembers()
                    .Where(m => m.DeclaredAccessibility == Accessibility.Public)
                    .Select(m => m.Name)
                    .ToImmutableHashSet(System.StringComparer.Ordinal);

                foreach (var expected in expectedMembers)
                {
                    if (!memberNames.Contains(expected))
                    {
                        missing.Add((symbol.Name, expected));
                    }
                }

                var publicProps = symbol.GetMembers()
                    .OfType<IPropertySymbol>()
                    .Where(p => !p.IsStatic && p.DeclaredAccessibility == Accessibility.Public)
                    .Select(p => $"{p.Name}:{p.Type.Name}")
                    .OrderBy(static s => s, System.StringComparer.Ordinal);
                schemas.Add($"{symbol.Name}({string.Join(",", publicProps)})");
            }

            return new GenerationModel(true, missing.ToImmutable(), schemas.ToImmutable());
        });

        context.RegisterSourceOutput(modelProvider, static (production, model) =>
        {
            if (!model.Enabled)
            {
                return;
            }

            foreach (var (component, member) in model.MissingMembers)
            {
                production.ReportDiagnostic(Diagnostic.Create(MissingMemberDiagnostic, Location.None, component, member));
            }

            if (!model.MissingMembers.IsEmpty)
            {
                return;
            }

            production.AddSource(
                "SnapshotComponentBodyCodec.g.cs",
                SourceText.From(BuildSource(model.InspectedSchemas), Encoding.UTF8));
        });
    }

    private static string BuildSource(ImmutableArray<string> inspectedSchemas)
    {
        var schemaLiterals = string.Join(
            ",\n                ",
            inspectedSchemas.Select(static s => $"\"{s.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""));
        return EmitCodec()
            .Replace("/*__SCHEMA_COUNT__*/", inspectedSchemas.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("/*__SCHEMAS__*/", schemaLiterals);
    }

    private static string EmitCodec() =>
        """
        // <auto-generated/>
        #nullable enable

        using CryBits.Content.Definitions;
        using CryBits.Gameplay.Shared.Ai;
        using CryBits.Gameplay.Shared.Characters;
        using CryBits.Gameplay.Shared.Chat;
        using CryBits.Gameplay.Shared.Combat;
        using CryBits.Gameplay.Shared.Equipment;
        using CryBits.Gameplay.Shared.Events;
        using CryBits.Gameplay.Shared.GroundItems;
        using CryBits.Gameplay.Shared.Hotbar;
        using CryBits.Gameplay.Shared.Inventory;
        using CryBits.Gameplay.Shared.Maps;
        using CryBits.Contracts.Movement;
        using CryBits.Gameplay.Shared.Progression;
        using CryBits.Gameplay.Shared.Quests;
        using CryBits.Gameplay.Shared.Spawning;
        using CryBits.Gameplay.Shared.Statuses;
        using CryBits.Gameplay.Shared.Vitals;
        using CryBits.Core.Collections;
        using CryBits.Core.Ids;
        using CryBits.Networking.Snapshots;
        using System;
        using System.Buffers;
        using System.Buffers.Binary;
        using System.Globalization;
        using System.Text;

        namespace CryBits.Server.Replication;

        /// <summary>
        /// Generated codec for snapshot component bodies, including changed-slot inventory deltas and
        /// owner-only visibility metadata.
        /// </summary>
        public static class SnapshotComponentBodyCodec
        {
            /// <summary>The size of a stable identity (asset, definition, map, or zone) on the wire.</summary>
            public const int GuidSize = 16;

            /// <summary>The size of a <c>Position</c> body.</summary>
            public const int PositionBodySize = 17;

            /// <summary>The size of a <c>Movement</c> body.</summary>
            public const int MovementBodySize = 3;

            /// <summary>The size of an <c>Appearance</c> body.</summary>
            public const int AppearanceBodySize = 39;

            /// <summary>The size of one <c>Inventory</c> or <c>EquipmentState</c> slot.</summary>
            public const int ItemSlotSize = 1 + GuidSize + sizeof(int);

            /// <summary>The size of a full <c>Inventory</c> body.</summary>
            public const int InventoryBodySize = sizeof(ushort) + (InventoryState.Capacity * ItemSlotSize);

            /// <summary>Wire marker distinguishing a changed-slot inventory delta from a full slot array.</summary>
            public const ushort InventoryDeltaMarker = ushort.MaxValue;

            /// <summary>Header size of a changed-slot inventory delta (<c>u16 marker, u16 changedCount</c>).</summary>
            public const int InventoryDeltaHeaderSize = 2 * sizeof(ushort);

            /// <summary>Number of replicated component symbols verified by the source generator.</summary>
            public const int ReplicatedComponentCount = /*__SCHEMA_COUNT__*/;

            /// <summary>Roslyn-inspected schemas of all replicated component types.</summary>
            public static readonly string[] ReplicatedComponentSchemas =
            [
                /*__SCHEMAS__*/
            ];

            /// <summary>The size of a <c>Progression</c> body.</summary>
            public const int ProgressionBodySize = sizeof(long) + (7 * sizeof(int)) + (StatValues.Capacity * sizeof(int));

            /// <summary>The largest body a single component entry can carry.</summary>
            public const int MaxBodyBytes = ushort.MaxValue;

            /// <summary>Writes the body of a <c>Position</c> component.</summary>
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
            public static void WriteMovement(IBufferWriter<byte> writer, in MovementState value)
            {
                ArgumentNullException.ThrowIfNull(writer);

                Span<byte> body = writer.GetSpan(MovementBodySize);
                body[0] = value.Heading;
                body[1] = value.Mode == MovementMode.Run ? (byte)1 : (byte)0;
                body[2] = value.Moving ? (byte)1 : (byte)0;
                writer.Advance(MovementBodySize);
            }

            /// <summary>Reads the body of a <c>Movement</c> component.</summary>
            public static bool TryReadMovement(ReadOnlySpan<byte> body, out MovementState value)
            {
                if (body.Length != MovementBodySize)
                {
                    value = default;
                    return false;
                }

                value = new MovementState(
                    body[0],
                    body[1] == (byte)MovementMode.Run ? MovementMode.Run : MovementMode.Walk,
                    0,
                    body[2] != 0);
                return true;
            }

            /// <summary>Writes the body of an <c>Appearance</c> component.</summary>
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
                    new ContentId<LookDefinition>(new Guid(body.Slice(AppearanceBodySize - GuidSize))));
                return true;
            }

            /// <summary>Writes the full body of an <c>InventoryState</c> component.</summary>
            public static void WriteInventory(IBufferWriter<byte> writer, in InventoryState value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                WriteSlots(writer, value.Slots, UsedSlots(value));
            }

            /// <summary>The size of the body <see cref="WriteInventory"/> writes.</summary>
            public static int InventoryBodySizeOf(in InventoryState value) =>
                sizeof(ushort) + (UsedSlots(value) * ItemSlotSize);

            // Nothing after the last used slot travels; the reader fills the rest with empty ones.
            private static int UsedSlots(in InventoryState value)
            {
                var used = InventoryState.Capacity;
                while (used > 0 && value.GetSlot(used - 1).IsEmpty)
                {
                    used--;
                }

                return used;
            }

            /// <summary>Returns a bitmask of slots that changed or are forced by <paramref name="forceSlotMask"/>.</summary>
            public static ulong InventoryDeltaSlotMask(
                in InventoryState previous,
                in InventoryState current,
                ulong forceSlotMask = 0)
            {
                ulong mask = forceSlotMask;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    if (!previous.GetSlot(index).Equals(current.GetSlot(index)))
                    {
                        mask |= 1UL << index;
                    }
                }

                return mask;
            }

            /// <summary>Computes the byte size of a changed-slot delta between two inventories.</summary>
            public static int InventoryDeltaBodySize(
                in InventoryState previous,
                in InventoryState current,
                ulong forceSlotMask = 0)
            {
                var size = InventoryDeltaHeaderSize;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    var oldSlot = previous.GetSlot(index);
                    var newSlot = current.GetSlot(index);
                    if ((forceSlotMask & (1UL << index)) == 0 && oldSlot.Equals(newSlot))
                    {
                        continue;
                    }

                    size += sizeof(ushort) + 1 + (newSlot.IsEmpty ? 0 : GuidSize + sizeof(int));
                }

                return size;
            }

            /// <summary>Writes only the slots that changed between <paramref name="previous"/> and <paramref name="current"/>, plus any slots in <paramref name="forceSlotMask"/>.</summary>
            public static void WriteInventoryDelta(
                IBufferWriter<byte> writer,
                in InventoryState previous,
                in InventoryState current,
                ulong forceSlotMask = 0)
            {
                ArgumentNullException.ThrowIfNull(writer);

                var changed = 0;
                var total = InventoryDeltaHeaderSize;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    var newSlot = current.GetSlot(index);
                    if ((forceSlotMask & (1UL << index)) == 0 && previous.GetSlot(index).Equals(newSlot))
                    {
                        continue;
                    }

                    changed++;
                    total += sizeof(ushort) + 1 + (newSlot.IsEmpty ? 0 : GuidSize + sizeof(int));
                }

                Span<byte> body = writer.GetSpan(total);
                BinaryPrimitives.WriteUInt16LittleEndian(body, InventoryDeltaMarker);
                BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(sizeof(ushort)), checked((ushort)changed));

                var offset = InventoryDeltaHeaderSize;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    var newSlot = current.GetSlot(index);
                    if ((forceSlotMask & (1UL << index)) == 0 && previous.GetSlot(index).Equals(newSlot))
                    {
                        continue;
                    }

                    BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(offset), checked((ushort)index));
                    offset += sizeof(ushort);
                    if (newSlot.IsEmpty)
                    {
                        body[offset++] = 0;
                    }
                    else
                    {
                        body[offset++] = 1;
                        if (!newSlot.Item.Value.TryWriteBytes(body.Slice(offset, GuidSize)))
                        {
                            throw new ArgumentException("An item identity could not be encoded.", nameof(current));
                        }

                        offset += GuidSize;
                        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), newSlot.Amount);
                        offset += sizeof(int);
                    }
                }

                writer.Advance(total);
            }

            /// <summary>Reads a full <c>InventoryState</c> body.</summary>
            public static bool TryReadInventory(ReadOnlySpan<byte> body, out InventoryState value)
            {
                value = InventoryState.Empty;
                if (!TryReadSlots(body, out ItemStack[] slots) || slots.Length > InventoryState.Capacity)
                {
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

            /// <summary>
            /// Reads either a changed-slot inventory delta (merging onto <paramref name="baseline"/>) or a full inventory body.
            /// </summary>
            public static bool TryReadInventoryDelta(
                ReadOnlySpan<byte> body,
                in InventoryState baseline,
                out InventoryState value)
            {
                value = baseline;
                if (body.Length < sizeof(ushort))
                {
                    return false;
                }

                ushort header = BinaryPrimitives.ReadUInt16LittleEndian(body);
                if (header != InventoryDeltaMarker)
                {
                    return TryReadInventory(body, out value);
                }

                if (body.Length < InventoryDeltaHeaderSize)
                {
                    return false;
                }

                int changed = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(sizeof(ushort)));
                if (changed > InventoryState.Capacity)
                {
                    return false;
                }

                Span<bool> seen = stackalloc bool[InventoryState.Capacity];
                var result = baseline;
                var offset = InventoryDeltaHeaderSize;
                for (var i = 0; i < changed; i++)
                {
                    if (offset + sizeof(ushort) + 1 > body.Length)
                    {
                        return false;
                    }

                    int slotIndex = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(offset));
                    offset += sizeof(ushort);
                    if (slotIndex >= InventoryState.Capacity || seen[slotIndex])
                    {
                        return false;
                    }

                    seen[slotIndex] = true;

                    bool present = body[offset++] != 0;
                    if (!present)
                    {
                        result = result.WithSlot(slotIndex, ItemStack.Empty);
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
                        result = result.WithSlot(slotIndex, new ItemStack(item, amount));
                    }
                }

                if (offset != body.Length)
                {
                    return false;
                }

                value = result;
                return true;
            }

            /// <summary>Writes the body of an <c>EquipmentState</c> component.</summary>
            public static void WriteEquipment(IBufferWriter<byte> writer, in EquipmentState value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                WriteSlots(writer, value.Slots, EquipmentState.Capacity);
            }

            /// <summary>Reads the body of an <c>EquipmentState</c> component.</summary>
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

            /// <summary>Writes the body of a <c>Progression</c> component.</summary>
            public static void WriteProgression(IBufferWriter<byte> writer, in ProgressionState value)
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
            public static bool TryReadProgression(ReadOnlySpan<byte> body, out ProgressionState value)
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

                value = new ProgressionState(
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

            private static byte EncodeDirection(CryBits.Core.Math.Direction direction) =>
                direction is >= CryBits.Core.Math.Direction.None and <= CryBits.Core.Math.Direction.Left
                    ? (byte)direction
                    : (byte)CryBits.Core.Math.Direction.None;
        }
        """;
}
