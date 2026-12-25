using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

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
        ("CryBits.Contracts.Components.Emote", ["Name", "StartTick"]),
        ("CryBits.Contracts.Components.NameStyle", ["Title", "Color"]),
        ("CryBits.Contracts.Components.TextValues", ["Count"]),
        ("CryBits.Contracts.Components.Position", ["Tile", "World", "Facing"]),
        ("CryBits.Contracts.Components.Movement", ["Heading", "Mode", "Moving"]),
        ("CryBits.Contracts.Components.Vitals", ["Hp", "Mp", "MaxHp", "MaxMp"]),
        ("CryBits.Contracts.Components.Appearance", ["Sprite", "Palette", "Gender", "Hair", "Body", "Look"]),
        ("CryBits.Contracts.Components.PlayerProfile", ["Class", "AccessLevel", "Name"]),
        ("CryBits.Contracts.Components.NpcState", ["Definition", "RespawnTick"]),
        ("CryBits.Contracts.Components.GroundItem", ["Item", "Amount", "DespawnTick"]),
        ("CryBits.Contracts.Components.InventoryState", ["Capacity", "Slots"]),
        ("CryBits.Contracts.Components.EquipmentState", ["Slots"]),
        ("CryBits.Contracts.Components.HotbarState", ["Capacity", "Slots"]),
        ("CryBits.Contracts.Components.QuestLog", ["Capacity"]),
        ("CryBits.Contracts.Components.CustomVitals", ["Capacity", "Current", "Maximum"]),
        ("CryBits.Contracts.Components.ActiveStatuses", ["Capacity", "ActiveCount", "Slots"]),
        ("CryBits.Contracts.Components.Spellbook", ["Capacity", "Slots"]),
        ("CryBits.Contracts.Components.Casting", ["ProjectileCapacity", "Spell", "Target", "StartTick", "FinishTick", "StartX", "StartY", "IsCasting", "Projectiles"]),
        ("CryBits.Contracts.Components.EventViews", ["Capacity", "Map", "Count", "Prompt"]),
        ("CryBits.Contracts.Components.Progression", ["Experience", "Level", "StatPoints", "Strength", "Endurance", "Intelligence", "Agility", "Will", "CustomStats"]),
        ("CryBits.Contracts.Components.Combat", ["LastAttackTick", "CooldownTicks", "FightUntilTick", "LastHitTick"]),
        ("CryBits.Contracts.Components.Aggro", ["Threat", "LastUpdatedTick"]),
        ("CryBits.Contracts.Components.PathFollow", ["Waypoint", "Active"]),
        ("CryBits.Contracts.Components.Spawn", ["Definition", "SpawnTile", "RespawnSeconds", "RespawnAtTick"]),
        ("CryBits.Contracts.Components.ZoneTransfer", ["TargetZone", "TargetMap", "TargetPosition"]),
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
        using CryBits.Contracts.Components;
        using CryBits.Core.Collections;
        using CryBits.Core.Ids;
        using CryBits.Networking.Snapshots;
        using System;
        using System.Buffers;
        using System.Buffers.Binary;
        using System.Globalization;
        using System.Text;
        using Vitals = CryBits.Contracts.Components.Vitals;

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

            /// <summary>The size of a <c>Vitals</c> body.</summary>
            public const int VitalsBodySize = 16;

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

            /// <summary>The size of one active status wire entry: statusId(16) + caster(16) + expiresAtTick(8) + shield(4) + stacks(1) = 45 bytes.</summary>
            public const int ActiveStatusEntrySize = GuidSize + GuidSize + sizeof(long) + sizeof(int) + 1;

            /// <summary>Returns the exact encoded byte size of an <see cref="ActiveStatuses"/> body.</summary>
            public static int ActiveStatusesBodySize(in ActiveStatuses value) =>
                1 + (value.ActiveCount * ActiveStatusEntrySize);

            /// <summary>Returns the encoded size of a <see cref="Spellbook"/> body.</summary>
            public static int SpellbookBodySize(in Spellbook value)
            {
                var count = 0;
                var slots = value.Slots;
                for (var i = 0; i < slots.Length; i++)
                {
                    count += slots[i].IsEmpty ? 0 : 1;
                }

                return 1 + (count * (GuidSize + sizeof(long)));
            }

            /// <summary>Returns the encoded size of a <see cref="Casting"/> body.</summary>
            public static int CastingBodySize(in Casting value)
            {
                var count = 0;
                var projectiles = value.Projectiles;
                for (var i = 0; i < projectiles.Length; i++)
                {
                    count += projectiles[i].IsEmpty ? 0 : 1;
                }

                return GuidSize + (2 * sizeof(long)) + 1 + (count * (GuidSize + (4 * sizeof(int))));
            }

            /// <summary>Returns the encoded size of an <see cref="EventViews"/> body.</summary>
            public static int EventViewsBodySize(in EventViews value) =>
                (2 * GuidSize) + 2 + (2 * sizeof(int)) + (value.Count * sizeof(uint));

            /// <summary>Writes the pages a player sees and what an event asks them.</summary>
            public static void WriteEventViews(IBufferWriter<byte> writer, in EventViews value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = EventViewsBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                value.Map.Value.TryWriteBytes(body.Slice(0, GuidSize));
                var prompt = value.Prompt;
                prompt.Event.Value.TryWriteBytes(body.Slice(GuidSize, GuidSize));
                body[2 * GuidSize] = (byte)value.Count;
                body[(2 * GuidSize) + 1] = (byte)prompt.Page;
                BinaryPrimitives.WriteInt32LittleEndian(body.Slice((2 * GuidSize) + 2), prompt.Step);
                BinaryPrimitives.WriteInt32LittleEndian(body.Slice((2 * GuidSize) + 2 + sizeof(int)), prompt.Choices);
                var offset = (2 * GuidSize) + 2 + (2 * sizeof(int));
                for (var i = 0; i < value.Count; i++)
                {
                    var view = value[i];
                    BinaryPrimitives.WriteUInt32LittleEndian(
                        body.Slice(offset), ((uint)view.Placement << 8) | (byte)view.Page);
                    offset += sizeof(uint);
                }

                writer.Advance(size);
            }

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

            /// <summary>Returns whether <paramref name="componentId"/> is private to the owning player.</summary>
            public static bool IsOwnerOnlyComponent(ushort componentId) => componentId switch
            {
                SnapshotComponentId.Inventory => true,
                SnapshotComponentId.Hotbar => true,
                SnapshotComponentId.Progression => true,
                SnapshotComponentId.QuestLog => true,
                SnapshotComponentId.CustomVitals => true,
                _ => false,
            };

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

            /// <summary>Writes the compact variable-length body of an <see cref="ActiveStatuses"/> component.</summary>
            public static void WriteActiveStatuses(IBufferWriter<byte> writer, in ActiveStatuses value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var count = value.ActiveCount;
                var size = 1 + (count * ActiveStatusEntrySize);
                Span<byte> body = writer.GetSpan(size);
                body[0] = (byte)count;

                var offset = 1;
                var slots = value.Slots;
                for (var i = 0; i < slots.Length; i++)
                {
                    var slot = slots[i];
                    if (slot.IsEmpty)
                    {
                        continue;
                    }

                    slot.StatusId.Value.TryWriteBytes(body.Slice(offset, GuidSize));
                    offset += GuidSize;
                    slot.Caster.Value.TryWriteBytes(body.Slice(offset, GuidSize));
                    offset += GuidSize;
                    BinaryPrimitives.WriteInt64LittleEndian(body.Slice(offset), slot.ExpiresAtTick);
                    offset += sizeof(long);
                    BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), slot.ShieldRemaining);
                    offset += sizeof(int);
                    body[offset++] = slot.Stacks;
                }

                writer.Advance(size);
            }

            /// <summary>Reads the body of an <see cref="ActiveStatuses"/> component.</summary>
            public static bool TryReadActiveStatuses(ReadOnlySpan<byte> body, out ActiveStatuses value)
            {
                value = ActiveStatuses.Empty;
                if (body.Length < 1)
                {
                    return false;
                }

                var count = body[0];
                if (count > ActiveStatuses.Capacity || body.Length != 1 + (count * ActiveStatusEntrySize))
                {
                    return false;
                }

                var offset = 1;
                var result = ActiveStatuses.Empty;
                for (var i = 0; i < count; i++)
                {
                    var statusId = new ContentId<StatusDefinition>(new Guid(body.Slice(offset, GuidSize)));
                    offset += GuidSize;
                    var caster = new EntityKey(new Guid(body.Slice(offset, GuidSize)));
                    offset += GuidSize;
                    var expiresAt = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(offset));
                    offset += sizeof(long);
                    var shield = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(offset));
                    offset += sizeof(int);
                    var stacks = body[offset++];
                    result = result.WithSlot(i, new StatusInstance(statusId, caster, expiresAt, 0, shield, stacks));
                }

                value = result;
                return true;
            }

            /// <summary>Writes the known spells and when each is ready.</summary>
            public static void WriteSpellbook(IBufferWriter<byte> writer, in Spellbook value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = SpellbookBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                body[0] = (byte)((size - 1) / (GuidSize + sizeof(long)));
                var offset = 1;
                var slots = value.Slots;
                for (var i = 0; i < slots.Length; i++)
                {
                    if (slots[i].IsEmpty)
                    {
                        continue;
                    }

                    slots[i].Spell.Value.TryWriteBytes(body.Slice(offset, GuidSize));
                    BinaryPrimitives.WriteInt64LittleEndian(body.Slice(offset + GuidSize), slots[i].ReadyAtTick);
                    offset += GuidSize + sizeof(long);
                }

                writer.Advance(size);
            }

            /// <summary>Reads the body of a <see cref="Spellbook"/> component.</summary>
            public static bool TryReadSpellbook(ReadOnlySpan<byte> body, out Spellbook value)
            {
                value = Spellbook.Empty;
                if (body.Length < 1 || body[0] > Spellbook.Capacity || body.Length != 1 + (body[0] * (GuidSize + sizeof(long))))
                {
                    return false;
                }

                var result = Spellbook.Empty;
                for (var i = 0; i < body[0]; i++)
                {
                    var offset = 1 + (i * (GuidSize + sizeof(long)));
                    var spell = new ContentId<SpellDefinition>(new Guid(body.Slice(offset, GuidSize)));
                    var ready = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(offset + GuidSize));
                    result = result.WithSlot(i, new SpellSlot(spell, ready));
                }

                value = result;
                return true;
            }

            /// <summary>Returns the encoded size of an <see cref="Emote"/> body.</summary>
            public static int EmoteBodySize(in Emote value) => sizeof(long) + value.Name.Length;

            /// <summary>Writes the animation a player started: its start tick and its name.</summary>
            public static void WriteEmote(IBufferWriter<byte> writer, in Emote value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = EmoteBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                BinaryPrimitives.WriteInt64LittleEndian(body, value.StartTick);
                var name = value.Name;
                name.CopyTo(body.Slice(sizeof(long)));
                writer.Advance(size);
            }

            /// <summary>Returns the encoded size of a <see cref="NameStyle"/> body.</summary>
            public static int NameStyleBodySize(in NameStyle value) => sizeof(uint) + value.Title.Length;

            /// <summary>Writes a name's style: its colour and the key of its title.</summary>
            public static void WriteNameStyle(IBufferWriter<byte> writer, in NameStyle value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = NameStyleBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                BinaryPrimitives.WriteUInt32LittleEndian(body, value.Color);
                var title = value.Title;
                title.CopyTo(body.Slice(sizeof(uint)));
                writer.Advance(size);
            }

            /// <summary>Returns the encoded size of a <see cref="TextValues"/> body.</summary>
            public static int TextValuesBodySize(in TextValues value)
            {
                var size = 1;
                for (var index = 0; index < value.Count; index++)
                {
                    size += 1 + value[index].Length;
                }

                return size;
            }

            /// <summary>Writes the text code values: their number, then each with its length.</summary>
            public static void WriteTextValues(IBufferWriter<byte> writer, in TextValues value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = TextValuesBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                body[0] = (byte)value.Count;
                var offset = 1;
                for (var index = 0; index < value.Count; index++)
                {
                    var text = value[index];
                    body[offset] = (byte)text.Length;
                    text.CopyTo(body.Slice(offset + 1));
                    offset += 1 + text.Length;
                }

                writer.Advance(size);
            }

            /// <summary>Writes what observers see of a cast: the spell, its timing and the projectiles.</summary>
            public static void WriteCasting(IBufferWriter<byte> writer, in Casting value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                var size = CastingBodySize(in value);
                Span<byte> body = writer.GetSpan(size);
                value.Spell.Value.TryWriteBytes(body.Slice(0, GuidSize));
                BinaryPrimitives.WriteInt64LittleEndian(body.Slice(GuidSize), value.StartTick);
                BinaryPrimitives.WriteInt64LittleEndian(body.Slice(GuidSize + sizeof(long)), value.FinishTick);
                var head = GuidSize + (2 * sizeof(long));
                body[head] = (byte)((size - head - 1) / (GuidSize + (4 * sizeof(int))));
                var offset = head + 1;
                var projectiles = value.Projectiles;
                for (var i = 0; i < projectiles.Length; i++)
                {
                    var shot = projectiles[i];
                    if (shot.IsEmpty)
                    {
                        continue;
                    }

                    shot.Source.TryWriteBytes(body.Slice(offset, GuidSize));
                    offset += GuidSize;
                    BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset), shot.X);
                    BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset + 4), shot.Y);
                    BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset + 8), shot.VelocityX);
                    BinaryPrimitives.WriteInt32LittleEndian(body.Slice(offset + 12), shot.VelocityY);
                    offset += 4 * sizeof(int);
                }

                writer.Advance(size);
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

            /// <summary>Writes the body of a <c>PlayerProfile</c> component.</summary>
            public static void WritePlayerProfile(IBufferWriter<byte> writer, in PlayerProfile value)
            {
                ArgumentNullException.ThrowIfNull(writer);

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

            /// <summary>Writes the full body of an <c>InventoryState</c> component.</summary>
            public static void WriteInventory(IBufferWriter<byte> writer, in InventoryState value)
            {
                ArgumentNullException.ThrowIfNull(writer);
                WriteSlots(writer, value.Slots, InventoryState.Capacity);
            }

            /// <summary>Returns a bitmask of slots that changed or are forced by <paramref name="forceSlotMask"/>.</summary>
            public static uint InventoryDeltaSlotMask(
                in InventoryState previous,
                in InventoryState current,
                uint forceSlotMask = 0)
            {
                uint mask = forceSlotMask;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    if (!previous.GetSlot(index).Equals(current.GetSlot(index)))
                    {
                        mask |= 1u << index;
                    }
                }

                return mask;
            }

            /// <summary>Computes the byte size of a changed-slot delta between two inventories.</summary>
            public static int InventoryDeltaBodySize(
                in InventoryState previous,
                in InventoryState current,
                uint forceSlotMask = 0)
            {
                var size = InventoryDeltaHeaderSize;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    var oldSlot = previous.GetSlot(index);
                    var newSlot = current.GetSlot(index);
                    if ((forceSlotMask & (1u << index)) == 0 && oldSlot.Equals(newSlot))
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
                uint forceSlotMask = 0)
            {
                ArgumentNullException.ThrowIfNull(writer);

                var changed = 0;
                var total = InventoryDeltaHeaderSize;
                for (var index = 0; index < InventoryState.Capacity; index++)
                {
                    var newSlot = current.GetSlot(index);
                    if ((forceSlotMask & (1u << index)) == 0 && previous.GetSlot(index).Equals(newSlot))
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
                    if ((forceSlotMask & (1u << index)) == 0 && previous.GetSlot(index).Equals(newSlot))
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
                if (!TryReadSlots(body, out ItemStack[] slots) || slots.Length != InventoryState.Capacity)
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

            /// <summary>Writes the body of a <c>HotbarState</c> component.</summary>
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
                    var item = new ContentId<ItemDefinition>(new Guid(body.Slice(offset + 1, GuidSize)));
                    var type = (SlotType)body[offset + 1 + GuidSize];
                    result = result.With(index, present ? new HotbarSlot(item, type) : HotbarSlot.Empty);
                    offset += HotbarSlotSize;
                }

                value = result;
                return true;
            }

            /// <summary>Writes the body of a <c>QuestLog</c> component.</summary>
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
            public static void WriteAggro(IBufferWriter<byte> writer, in Aggro value)
            {
                ArgumentNullException.ThrowIfNull(writer);

                Span<byte> body = writer.GetSpan(AggroBodySize);
                BinaryPrimitives.WriteInt32LittleEndian(body, value.Threat);
                BinaryPrimitives.WriteInt64LittleEndian(body.Slice(sizeof(int)), value.LastUpdatedTick);
                writer.Advance(AggroBodySize);
            }

            /// <summary>Reads the body of an <c>Aggro</c> component.</summary>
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
