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
/// The identity pair is fixed for the entity's lifetime. <see cref="WireId"/> is the session-scoped
/// alias the snapshot stream addresses; <see cref="Key"/> is the durable identity that survives an
/// alias change, a reconnect, and a zone transfer.
/// </para>
/// <para>
/// Mutations go through the replica: <see cref="ApplySpawn"/> and <see cref="ApplyUpdate"/> are
/// internal so a caller cannot change a view without the snapshot's sequence and tick, which would
/// corrupt the interpolation history.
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

    /// <summary>The session-scoped alias the snapshot stream addresses.</summary>
    public WireEntityId WireId { get; }

    /// <summary>The durable identity of the entity.</summary>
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

    /// <summary>The authoritative position samples used for interpolation.</summary>
    public SnapshotHistory<PositionView> PositionHistory { get; }

    /// <summary>Applies the component set a spawn carried.</summary>
    /// <param name="components">The spawned components.</param>
    /// <param name="serverTick">The tick of the spawning snapshot.</param>
    /// <param name="sequence">The sequence of the spawning snapshot.</param>
    internal void ApplySpawn(in ReplicaComponentSet components, ulong serverTick, uint sequence)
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
    }

    /// <summary>Applies the components an update carried.</summary>
    /// <param name="components">The changed components.</param>
    /// <param name="serverTick">The tick of the updating snapshot.</param>
    /// <param name="sequence">The sequence of the updating snapshot.</param>
    internal void ApplyUpdate(in ReplicaComponentSet components, ulong serverTick, uint sequence)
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
    }

    /// <inheritdoc />
    public override string ToString() => $"{Kind}:{WireId}";
}
