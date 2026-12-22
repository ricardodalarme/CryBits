using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Presentation.Views;

/// <summary>
/// One entity in the presentation replica.
/// </summary>
/// <remarks>
/// <para>
/// The entity is view state only: it holds the decoded components a renderer and the UI read, plus a
/// bounded position history for interpolation. It is not an ECS entity, has no component storage, and
/// is never written by the simulation.
/// </para>
/// <para>
/// Identity follows the durable <see cref="Key"/>, not the alias. When a spawn re-identifies the same
/// entity under a new wire alias, the replica keeps this instance and moves it to the new alias, so the
/// UI keeps its selection, its inventory, and its interpolation history instead of seeing a despawn and
/// a spawn. A respawn in a later snapshot is a different instance; the UI must therefore re-resolve by
/// <see cref="Key"/> every frame rather than caching an instance or an alias.
/// </para>
/// <para>
/// Mutations go through the replica: <see cref="ApplySpawn"/>, <see cref="ApplyUpdate"/>, and
/// <see cref="ApplyAlias"/> are internal so a caller cannot change a view without the snapshot's
/// sequence and tick, which would corrupt the interpolation history.
/// </para>
/// </remarks>
public sealed class ReplicaEntity
{
    internal ReplicaEntity(WireEntityId wireId, EntityKey key, EntityKind kind)
    {
        WireId = wireId;
        Key = key;
        Kind = kind;
        Position = PositionView.Zero;
        Vitals = VitalsView.Zero;
        Appearance = AppearanceView.Blank;
        PositionHistory = new SnapshotHistory<PositionView>(SnapshotHistory<PositionView>.DefaultCapacity);
    }

    /// <summary>The current session-scoped alias the snapshot stream addresses.</summary>
    /// <remarks>
    /// The alias changes when the server re-identifies the entity. Never cache it across snapshots;
    /// resolve by <see cref="Key"/> instead.
    /// </remarks>
    public WireEntityId WireId { get; private set; }

    /// <summary>The durable identity of the entity. It never changes.</summary>
    public EntityKey Key { get; }

    /// <summary>What the entity represents.</summary>
    public EntityKind Kind { get; }

    /// <summary>The latest authoritative placement.</summary>
    public PositionView Position { get; private set; }

    /// <summary>The latest authoritative health and mana pools.</summary>
    public VitalsView Vitals { get; private set; }

    /// <summary>The latest authoritative avatar description.</summary>
    public AppearanceView Appearance { get; private set; }

    /// <summary>The latest replicated inventory, or <see langword="null"/> when none is replicated.</summary>
    public InventoryView? Inventory { get; private set; }

    /// <summary>The latest replicated in-flight movement, or <see langword="null"/> when none is replicated.</summary>
    public MovementView? Movement { get; private set; }

    /// <summary>A player's name and class, or <see langword="null"/> for other kinds.</summary>
    public ProfileView? Profile { get; private set; }

    /// <summary>Experience and attributes; only replicated for the owner.</summary>
    public ProgressionView? Progression { get; private set; }

    /// <summary>Worn items by equipment slot; only replicated for the owner.</summary>
    public InventoryView? Equipment { get; private set; }

    /// <summary>The definition of a non-player character.</summary>
    public ContentId<NpcDefinition>? Npc { get; private set; }

    /// <summary>The stack of a ground item.</summary>
    public GroundItemView? GroundItem { get; private set; }

    /// <summary>The authoritative position samples used for interpolation.</summary>
    public SnapshotHistory<PositionView> PositionHistory { get; }

    /// <summary>Re-identifies the entity under a new wire alias.</summary>
    /// <param name="wireId">The new session-scoped alias.</param>
    /// <exception cref="ArgumentException"><paramref name="wireId"/> is <see cref="WireEntityId.None"/>.</exception>
    internal void ApplyAlias(WireEntityId wireId)
    {
        if (wireId.IsNone)
        {
            throw new ArgumentException("An entity alias cannot be the none value.", nameof(wireId));
        }

        WireId = wireId;
    }

    /// <summary>Applies the component set a spawn carried.</summary>
    /// <param name="components">The spawned components.</param>
    /// <param name="serverTick">The tick of the spawning snapshot.</param>
    /// <param name="sequence">The sequence of the spawning snapshot.</param>
    /// <param name="resetHistory">
    /// Whether to drop the existing samples first. A keyframe is authoritative and must not interpolate
    /// across the discontinuity it repairs.
    /// </param>
    internal void ApplySpawn(
        in ReplicaComponentSet components,
        ulong serverTick,
        uint sequence,
        bool resetHistory = false)
    {
        if (resetHistory)
        {
            PositionHistory.Clear();
        }

        Apply(components, serverTick, sequence);
    }

    /// <summary>Applies the components an update carried.</summary>
    /// <param name="components">The changed components.</param>
    /// <param name="serverTick">The tick of the updating snapshot.</param>
    /// <param name="sequence">The sequence of the updating snapshot.</param>
    internal void ApplyUpdate(in ReplicaComponentSet components, ulong serverTick, uint sequence)
    {
        Apply(components, serverTick, sequence);
    }

    /// <inheritdoc />
    public override string ToString() => $"{Kind}:{WireId}";

    private void Apply(in ReplicaComponentSet components, ulong serverTick, uint sequence)
    {
        if (components.Position is { } position)
        {
            Position = position;
            PositionHistory.Add(serverTick, sequence, position);
        }

        if (components.Vitals is { } vitals)
        {
            Vitals = vitals;
        }

        if (components.Appearance is { } appearance)
        {
            Appearance = appearance;
        }

        if (components.Inventory is { } inventory)
        {
            Inventory = inventory;
        }

        if (components.Movement is { } movement)
        {
            Movement = movement;
        }

        Profile = components.Profile ?? Profile;
        Progression = components.Progression ?? Progression;
        Equipment = components.Equipment ?? Equipment;
        Npc = components.Npc ?? Npc;
        GroundItem = components.GroundItem ?? GroundItem;
    }
}
