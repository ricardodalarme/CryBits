using CryBits.Contracts.Ai;
using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Quests;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Statuses;
using CryBits.Contracts.Vitals;
using CryBits.Simulation.Common;
using EquipmentSlot = CryBits.Content.Definitions.EquipmentSlot;
using CryBits.Contracts.Events;
using StatBlock = CryBits.Content.Definitions.StatBlock;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication;

/// <summary>
/// What the projection produced for one entity.
/// </summary>
public enum ProjectionStatus : byte
{
    /// <summary>Nothing replicated changed; the entity needs no record in this snapshot.</summary>
    Empty = 0,

    /// <summary>The component set was encoded.</summary>
    Encoded = 1,

    /// <summary>The entity cannot be encoded without breaking the wire contract.</summary>
    Invariant = 2,
}

/// <summary>
/// The result of projecting one entity into a snapshot component set.
/// </summary>
/// <param name="Status">What the projection produced.</param>
/// <param name="Kind">The wire kind the entity was classified as.</param>
/// <param name="Mask">The changed-component mask of the encoded entries.</param>
/// <param name="Components">The encoded component set, exactly as it travels.</param>
/// <param name="Error">The invariant failure when <see cref="Status"/> is <see cref="ProjectionStatus.Invariant"/>.</param>
public readonly record struct ProjectionResult(
    ProjectionStatus Status,
    EntityKind Kind,
    ulong Mask,
    ReadOnlyMemory<byte> Components,
    SnapshotError Error);

/// <summary>
/// Projects simulation entities onto the wire component sets of one zone.
/// </summary>
/// <remarks>
/// <para>
/// The projection is the single place that reads components and applies the replication rule. It never
/// mutates the world, the observer, the alias table, or the content catalog: encoding a snapshot must
/// not change what the next snapshot is allowed to contain.
/// </para>
/// <para>
/// An NPC and a ground item have no simulation <c>Appearance</c> (ADR-050). Their renderable avatar is a
/// projection obligation: this type synthesizes it from <c>NpcDefinition.Sprite</c> or
/// <c>ItemDefinition.Icon</c>. When the content does not resolve, the component is omitted, which is the
/// ADR-050 fallback; the spawn policy does not require it for those kinds.
/// </para>
/// <para>
/// A spawn is all-or-nothing: when the projected set misses a component the spawn policy requires, the
/// result is an invariant failure instead of a partial entity. The caller rejects the whole snapshot for
/// that observer, because a client that received the partial spawn would desynchronize permanently.
/// </para>
/// <para>
/// <b>Thread affinity.</b> The projection owns a reusable component-set buffer, so one instance belongs to
/// exactly one tick thread and normally to one zone's <see cref="SnapshotBuilder"/>. It must not be shared
/// between zones that tick on different threads, and it must not be called concurrently. Encoding one
/// entity never mutates another entity's result because every result is an independent exact-size copy.
/// </para>
/// </remarks>
public sealed class SnapshotProjection
{
    /// <summary>The highest component id an update's 64-bit mask can name.</summary>
    private const ushort MaskedIds = 64;

    private readonly SnapshotComponentSetWriter _writer = new();

    /// <summary>Creates a projection.</summary>
    /// <param name="spawnPolicy">Required-component policy; <see cref="SnapshotSpawnPolicy.Default"/> when omitted.</param>
    /// <param name="filter">Replication rule; <see cref="ReplicationComponentFilter.Default"/> when omitted.</param>
    public SnapshotProjection(
        SnapshotSpawnPolicy? spawnPolicy = null,
        ReplicationComponentFilter? filter = null)
    {
        SpawnPolicy = spawnPolicy ?? SnapshotSpawnPolicy.Default;
        Filter = filter ?? ReplicationComponentFilter.Default;
    }

    /// <summary>The required-component policy applied to spawns.</summary>
    public SnapshotSpawnPolicy SpawnPolicy { get; }

    /// <summary>The replication rule applied to every component.</summary>
    public ReplicationComponentFilter Filter { get; }

    /// <summary>Classifies an entity by the marker component it owns.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind when the entity is classified.</param>
    /// <returns><see langword="true"/> when the entity has a replication kind.</returns>
    public bool TryClassify(ZoneState zone, EntityHandle handle, out EntityKind kind)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (Has<PlayerProfile>(zone, handle))
        {
            kind = EntityKind.Player;
            return true;
        }

        if (Has<NpcState>(zone, handle))
        {
            kind = EntityKind.Npc;
            return true;
        }

        if (Has<GroundItem>(zone, handle))
        {
            kind = EntityKind.GroundItem;
            return true;
        }

        if (Has<Appearance>(zone, handle))
        {
            kind = EntityKind.Effect;
            return true;
        }

        kind = default;
        return false;
    }

    /// <summary>Projects the full component set of a spawn.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <returns>The projected spawn set, or an invariant failure.</returns>
    public ProjectionResult ProjectSpawn(ZoneState zone, EntityHandle handle, bool isOwner)
    {
        ArgumentNullException.ThrowIfNull(zone);

        if (!TryClassify(zone, handle, out EntityKind kind))
        {
            return new ProjectionResult(
                ProjectionStatus.Invariant,
                default,
                0,
                ReadOnlyMemory<byte>.Empty,
                new SnapshotError(
                    SnapshotErrorCode.UnknownKind,
                    "Entity " + handle + " has no replication marker component."));
        }

        _writer.Reset();
        WriteFixedComponents(zone, handle, kind, isOwner);

        if ((_writer.Mask & SpawnPolicy.RequiredMask(kind)) != SpawnPolicy.RequiredMask(kind))
        {
            ulong missing = SpawnPolicy.RequiredMask(kind) & ~_writer.Mask;
            return new ProjectionResult(
                ProjectionStatus.Invariant,
                kind,
                0,
                ReadOnlyMemory<byte>.Empty,
                new SnapshotError(
                    SnapshotErrorCode.SpawnMissingRequiredComponent,
                    "A " + kind + " spawn is missing required component mask 0x"
                        + missing.ToString("x", System.Globalization.CultureInfo.InvariantCulture) + "."));
        }

        return new ProjectionResult(
            ProjectionStatus.Encoded,
            kind,
            _writer.Mask,
            _writer.ToMemory(),
            default);
    }

    /// <summary>Projects the changed components of an update.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind of the entity.</param>
    /// <param name="changed">The components that changed since the observer's baseline.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <param name="baselineInventory">
    /// The last inventory state the observer acknowledged for this entity, or <see langword="null"/> to send a full inventory.
    /// </param>
    /// <param name="forceInventorySlotMask">
    /// Bitmask of inventory slots touched by unacknowledged snapshots that must be re-emitted even if equal to <paramref name="baselineInventory"/>.
    /// </param>
    /// <returns>
    /// <see cref="ProjectionStatus.Empty"/> when no replicated component changed,
    /// <see cref="ProjectionStatus.Encoded"/> when a body was written, or an invariant failure.
    /// </returns>
    public ProjectionResult ProjectUpdate(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        BitSet256 changed,
        bool isOwner,
        InventoryState? baselineInventory = null,
        uint forceInventorySlotMask = 0)
    {
        ArgumentNullException.ThrowIfNull(zone);

        _writer.Reset();

        // The stats a player sees include what is equipped, so new equipment is a new progression.
        if (changed.Has(SnapshotComponentId.Equipment))
        {
            changed.Set(SnapshotComponentId.Progression);
        }

        foreach (int id in changed)
        {
            if (id is < SnapshotComponentId.Position or > MaskedIds)
            {
                // A component id this build does not declare cannot be projected; a newer component
                // reached the simulation without a wire layout, which is not a snapshot failure.
                continue;
            }

            Project(zone, handle, kind, (ushort)id, isOwner, baselineInventory, forceInventorySlotMask);
        }

        return _writer.Mask == 0
            ? new ProjectionResult(ProjectionStatus.Empty, kind, 0, ReadOnlyMemory<byte>.Empty, default)
            : new ProjectionResult(ProjectionStatus.Encoded, kind, _writer.Mask, _writer.ToMemory(), default);
    }

    /// <summary>Writes every replicated component of a spawn in ascending id order.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind of the entity.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    private void WriteFixedComponents(ZoneState zone, EntityHandle handle, EntityKind kind, bool isOwner)
    {
        for (ushort componentId = SnapshotComponentId.Position; componentId <= MaskedIds; componentId++)
        {
            Project(zone, handle, kind, componentId, isOwner);
        }
    }

    /// <summary>
    /// Writes one component when this observer may see it. A component that declares who sees it travels as
    /// itself; the others follow the filter and their own layouts.
    /// </summary>
    private void Project(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        ushort componentId,
        bool isOwner,
        InventoryState? baselineInventory = null,
        uint forceInventorySlotMask = 0)
    {
        if (zone.World.Components.TryGet(componentId, out var column) && column.SeenBy != Audience.Nobody)
        {
            if ((column.SeenBy == Audience.Everyone || (isOwner && kind == EntityKind.Player)) && column.Has(handle))
            {
                _writer.Write(column, handle);
            }

            return;
        }

        if (Filter.IsReplicated(kind, componentId, isOwner))
        {
            WriteOne(zone, handle, kind, componentId, isOwner, baselineInventory, forceInventorySlotMask);
        }
    }

    /// <summary>Writes one component entry, or the synthesized appearance it stands in for.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind of the entity.</param>
    /// <param name="componentId">The wire component id.</param>
    /// <param name="isOwner">Whether the observer owns the entity.</param>
    /// <param name="baselineInventory">The last inventory state acknowledged by the observer, if any.</param>
    /// <param name="forceInventorySlotMask">Bitmask of inventory slots touched by unacknowledged snapshots.</param>
    private void WriteOne(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        ushort componentId,
        bool isOwner,
        InventoryState? baselineInventory = null,
        uint forceInventorySlotMask = 0)
    {
        switch (componentId)
        {
            case SnapshotComponentId.Position:
                if (Has<Position>(zone, handle))
                {
                    _writer.WritePosition(zone.World.Read<Position>(handle));
                }

                break;

            case SnapshotComponentId.Movement:
                if (Has<MovementState>(zone, handle))
                {
                    _writer.WriteMovement(zone.World.Read<MovementState>(handle));
                }

                break;

            case SnapshotComponentId.Vitals:
                if (Has<VitalPools>(zone, handle))
                {
                    _writer.WriteVitals(zone.World.Read<VitalPools>(handle));
                }

                break;

            case SnapshotComponentId.Appearance:
                if (Has<Appearance>(zone, handle))
                {
                    _writer.WriteAppearance(zone.World.Read<Appearance>(handle));
                }
                else if (TrySynthesizeAppearance(zone, handle, kind, out Appearance appearance))
                {
                    _writer.WriteAppearance(appearance);
                }

                break;

            case SnapshotComponentId.PlayerProfile:
                if (Has<PlayerProfile>(zone, handle))
                {
                    _writer.WritePlayerProfile(zone.World.Read<PlayerProfile>(handle));
                }

                break;

            case SnapshotComponentId.NpcState:
                if (Has<NpcState>(zone, handle))
                {
                    _writer.WriteNpcState(zone.World.Read<NpcState>(handle));
                }

                break;

            case SnapshotComponentId.GroundItem:
                if (Has<GroundItem>(zone, handle))
                {
                    _writer.WriteGroundItem(zone.World.Read<GroundItem>(handle));
                }

                break;

            case SnapshotComponentId.Inventory:
                if (Has<InventoryState>(zone, handle))
                {
                    InventoryState current = zone.World.Read<InventoryState>(handle);
                    if (baselineInventory is { } previous
                        && SnapshotComponentBodyCodec.InventoryDeltaBodySize(previous, current, forceInventorySlotMask) < SnapshotComponentBodyCodec.InventoryBodySize)
                    {
                        _writer.WriteInventoryDelta(previous, current, forceInventorySlotMask);
                    }
                    else
                    {
                        _writer.WriteInventory(current);
                    }
                }

                break;

            case SnapshotComponentId.Equipment:
                if (Has<EquipmentState>(zone, handle))
                {
                    EquipmentState worn = zone.World.Read<EquipmentState>(handle);
                    _writer.WriteEquipment(isOwner ? worn : VisibleEquipment(zone, worn));
                }

                break;

            case SnapshotComponentId.Hotbar:
                if (Has<HotbarState>(zone, handle))
                {
                    _writer.WriteHotbar(zone.World.Read<HotbarState>(handle));
                }

                break;

            case SnapshotComponentId.Progression:
                if (Has<ProgressionState>(zone, handle))
                {
                    _writer.WriteProgression(EffectiveProgression(zone, handle));
                }

                break;

            case SnapshotComponentId.CustomVitals:
                if (Has<CustomVitals>(zone, handle))
                {
                    _writer.WriteCustomVitals(zone.World.Read<CustomVitals>(handle));
                }

                break;

            case SnapshotComponentId.ActiveStatuses:
                if (Has<ActiveStatuses>(zone, handle))
                {
                    _writer.WriteActiveStatuses(zone.World.Read<ActiveStatuses>(handle));
                }

                break;

            case SnapshotComponentId.Emote:
                if (Has<Emote>(zone, handle))
                {
                    _writer.WriteEmote(zone.World.Read<Emote>(handle));
                }

                break;

            case SnapshotComponentId.NameStyle:
                if (Has<NameStyle>(zone, handle))
                {
                    _writer.WriteNameStyle(zone.World.Read<NameStyle>(handle));
                }

                break;

            case SnapshotComponentId.TextValues:
                if (Has<TextValues>(zone, handle))
                {
                    _writer.WriteTextValues(zone.World.Read<TextValues>(handle));
                }

                break;

            case SnapshotComponentId.EventViews:
                if (Has<EventViews>(zone, handle))
                {
                    _writer.WriteEventViews(zone.World.Read<EventViews>(handle));
                }

                break;

            case SnapshotComponentId.QuestLog:
                if (Has<QuestLog>(zone, handle))
                {
                    _writer.WriteQuestLog(zone.World.Read<QuestLog>(handle));
                }

                break;

            case SnapshotComponentId.Combat:
                if (Has<AttackState>(zone, handle))
                {
                    _writer.WriteCombat(zone.World.Read<AttackState>(handle));
                }

                break;

            case SnapshotComponentId.Aggro:
                if (Has<Aggro>(zone, handle))
                {
                    _writer.WriteAggro(zone.World.Read<Aggro>(handle));
                }

                break;

            case SnapshotComponentId.PathFollow:
                if (Has<PathFollow>(zone, handle))
                {
                    _writer.WritePathFollow(zone.World.Read<PathFollow>(handle));
                }

                break;

            case SnapshotComponentId.Spawn:
                if (Has<Spawn>(zone, handle))
                {
                    _writer.WriteSpawn(zone.World.Read<Spawn>(handle));
                }

                break;

            case SnapshotComponentId.ZoneTransfer:
                if (Has<ZoneTransfer>(zone, handle))
                {
                    _writer.WriteZoneTransfer(zone.World.Read<ZoneTransfer>(handle));
                }

                break;

            default:
                break;
        }
    }

    /// <summary>
    /// What other players may know about someone's equipment: only the items that change the look.
    /// Every other slot is sent empty.
    /// </summary>
    private static EquipmentState VisibleEquipment(ZoneState zone, EquipmentState worn)
    {
        EquipmentState visible = worn;
        for (var index = 0; index < EquipmentState.Capacity; index++)
        {
            ItemStack stack = worn.Get(index);
            if (!zone.Content.Definitions.Items.TryGet(stack.Item, out var item) || item.Appearance is null)
            {
                visible = visible.With(index, default);
            }
        }

        return visible;
    }

    /// <summary>
    /// The progression a player sees: each attribute is the class base plus spent points plus equipment,
    /// which is what combat and the vital pools use.
    /// </summary>
    private static ProgressionState EffectiveProgression(ZoneState zone, EntityHandle handle)
    {
        ProgressionState progression = zone.World.Read<ProgressionState>(handle);
        if (!Has<PlayerProfile>(zone, handle))
        {
            return progression;
        }

        EquipmentState equipment = Has<EquipmentState>(zone, handle)
            ? zone.World.Read<EquipmentState>(handle)
            : default;

        return DerivedVitals.TryResolveAttributes(
            zone.Content,
            zone.World.Read<PlayerProfile>(handle),
            progression,
            equipment,
            out StatBlock attributes)
            ? progression with
            {
                Strength = attributes.Strength,
                Endurance = attributes.Endurance,
                Intelligence = attributes.Intelligence,
                Agility = attributes.Agility,
                Will = attributes.Will,
                CustomStats = DerivedVitals.ResolveCustomStats(
                    zone.Content,
                    progression,
                    equipment,
                    zone.World.Read<PlayerProfile>(handle)),
            }
            : progression;
    }

    /// <summary>Synthesizes the renderable avatar of an NPC or a ground item from content.</summary>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <param name="kind">The wire kind of the entity.</param>
    /// <param name="appearance">The synthesized appearance.</param>
    /// <returns><see langword="true"/> when the content resolved a non-empty asset.</returns>
    private static bool TrySynthesizeAppearance(
        ZoneState zone,
        EntityHandle handle,
        EntityKind kind,
        out Appearance appearance)
    {
        appearance = default;

        if (kind == EntityKind.Npc && Has<NpcState>(zone, handle))
        {
            NpcState state = zone.World.Read<NpcState>(handle);
            if (zone.Content.Definitions.Npcs.TryGet(state.Definition, out var definition)
                && !definition.Sprite.IsEmpty)
            {
                appearance = new Appearance(definition.Sprite, 0, 0, 0, 0);
                return true;
            }

            return false;
        }

        if (kind == EntityKind.GroundItem && Has<GroundItem>(zone, handle))
        {
            GroundItem ground = zone.World.Read<GroundItem>(handle);
            if (zone.Content.Definitions.Items.TryGet(ground.Item, out var definition)
                && !definition.Icon.IsEmpty)
            {
                appearance = new Appearance(definition.Icon, 0, 0, 0, 0);
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns whether a live entity owns a registered component.</summary>
    /// <typeparam name="T">The unmanaged component type.</typeparam>
    /// <param name="zone">The zone that owns the entity.</param>
    /// <param name="handle">The entity handle.</param>
    /// <returns><see langword="true"/> when the component is registered and present.</returns>
    private static bool Has<T>(ZoneState zone, EntityHandle handle)
        where T : unmanaged =>
        zone.World.Components.TryGet<T>(out var column) && column.Has(handle);
}
