using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using System.Diagnostics;

namespace CryBits.Simulation.Snapshots;

/// <summary>
/// The immutable durable state of one character at one tick.
/// </summary>
/// <remarks>
/// <para>
/// The snapshot is the complete extraction of a player entity: identity, placement, profile, appearance,
/// progression, vitals, inventory, equipment, hotbar, an optional pending zone transfer, and the party the
/// character belongs to. It also pins the content revision and schema versions it was produced against, so
/// a persistence worker can reject a row written by an incompatible catalog or code shape.
/// </para>
/// <para>
/// The value is a <see langword="readonly"/> struct with no managed references, arrays, or lazily
/// resolved state. Enqueuing it copies the value into the sink's own storage, which lets a persistence
/// worker write it off-thread without touching the world.
/// </para>
/// <para>
/// The snapshot schema version is separate from <see cref="ContentSchemaVersion"/>: the latter identifies
/// the shape of the content model, the former the shape of this durable row. A change to either must not be
/// confused with a content data revision, which is <see cref="ContentRevision"/>.
/// </para>
/// </remarks>
public readonly struct CharacterSnapshot
{
    /// <summary>The schema version of the durable character row this build produces.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Creates a character snapshot.</summary>
    /// <param name="key">The durable identity of the character.</param>
    /// <param name="handle">The zone-local handle the snapshot was taken from.</param>
    /// <param name="tick">The tick the snapshot was extracted at.</param>
    /// <param name="contentRevision">The content revision the entity was simulated against.</param>
    /// <param name="contentSchemaVersion">The schema version of the content model.</param>
    /// <param name="schemaVersion">The schema version of this durable row.</param>
    /// <param name="position">The authoritative placement.</param>
    /// <param name="profile">The durable identity and class of the character.</param>
    /// <param name="appearance">The renderable avatar description.</param>
    /// <param name="vitals">The current vital pools.</param>
    /// <param name="progression">The experience, level, and allocated attributes.</param>
    /// <param name="inventory">The inventory slots.</param>
    /// <param name="equipment">The worn equipment.</param>
    /// <param name="hotbar">The quick-access bindings.</param>
    /// <param name="party">The party the character belongs to, or <see cref="PartyId.Empty"/>.</param>
    /// <param name="hasPendingTransfer">Whether the character has a pending zone transfer.</param>
    /// <param name="transfer">The pending transfer, or a default value when none is pending.</param>
    public CharacterSnapshot(
        EntityKey key,
        EntityHandle handle,
        Tick tick,
        ContentRevision contentRevision,
        ContentSchemaVersion contentSchemaVersion,
        int schemaVersion,
        Position position,
        PlayerProfile profile,
        Appearance appearance,
        Vitals vitals,
        Progression progression,
        InventoryState inventory,
        EquipmentState equipment,
        HotbarState hotbar,
        PartyId party,
        bool hasPendingTransfer,
        ZoneTransfer transfer)
    {
        Key = key;
        Handle = handle;
        Tick = tick;
        ContentRevision = contentRevision;
        ContentSchemaVersion = contentSchemaVersion;
        SchemaVersion = schemaVersion;
        Position = position;
        Profile = profile;
        Appearance = appearance;
        Vitals = vitals;
        Progression = progression;
        Inventory = inventory;
        Equipment = equipment;
        Hotbar = hotbar;
        Party = party;
        HasPendingTransfer = hasPendingTransfer;
        Transfer = transfer;
    }

    /// <summary>Gets the durable identity of the character.</summary>
    public EntityKey Key { get; }

    /// <summary>Gets the zone-local handle the snapshot was taken from.</summary>
    public EntityHandle Handle { get; }

    /// <summary>Gets the tick the snapshot was extracted at.</summary>
    public Tick Tick { get; }

    /// <summary>Gets the content revision the entity was simulated against.</summary>
    public ContentRevision ContentRevision { get; }

    /// <summary>Gets the schema version of the content model the snapshot was produced from.</summary>
    public ContentSchemaVersion ContentSchemaVersion { get; }

    /// <summary>Gets the schema version of this durable row.</summary>
    public int SchemaVersion { get; }

    /// <summary>Gets the authoritative placement.</summary>
    public Position Position { get; }

    /// <summary>Gets the durable identity and class of the character.</summary>
    public PlayerProfile Profile { get; }

    /// <summary>Gets the renderable avatar description.</summary>
    public Appearance Appearance { get; }

    /// <summary>Gets the current vital pools.</summary>
    public Vitals Vitals { get; }

    /// <summary>Gets the experience, level, and allocated attributes.</summary>
    public Progression Progression { get; }

    /// <summary>Gets the inventory slots.</summary>
    public InventoryState Inventory { get; }

    /// <summary>Gets the worn equipment.</summary>
    public EquipmentState Equipment { get; }

    /// <summary>Gets the quick-access bindings.</summary>
    public HotbarState Hotbar { get; }

    /// <summary>Gets the party the character belongs to, or <see cref="PartyId.Empty"/>.</summary>
    public PartyId Party { get; }

    /// <summary>Gets a value indicating whether the character has a pending zone transfer.</summary>
    public bool HasPendingTransfer { get; }

    /// <summary>Gets the pending zone transfer, or a default value when none is pending.</summary>
    public ZoneTransfer Transfer { get; }
}

/// <summary>
/// The durability port of the character snapshot system.
/// </summary>
/// <remarks>
/// <para>
/// The simulation owns this interface; the server implements it. <see cref="Enqueue"/> must copy the
/// snapshot into a bounded, non-blocking queue and return: it is called on the authoritative tick thread and
/// must not perform database I/O, block, throw, or mutate the world. The persistence worker throttles and
/// writes off-thread.
/// </para>
/// <para>
/// The sink is the only way a snapshot leaves the tick. There is no direct repository dependency in
/// <c>CryBits.Simulation</c>, which is why this package adds no persistence reference.
/// </para>
/// </remarks>
public interface ICharacterSnapshotSink
{
    /// <summary>Enqueues one immutable character snapshot for durable delivery.</summary>
    /// <param name="snapshot">The snapshot to enqueue. It is copied, never retained by reference.</param>
    void Enqueue(in CharacterSnapshot snapshot);
}

/// <summary>
/// The persistence-phase system that extracts one immutable character snapshot per player and enqueues it.
/// </summary>
/// <remarks>
/// <para>
/// The system runs at the end of the tick in <see cref="SystemPhase.Persistence"/>, after replication, so a
/// snapshot observes the settled state of every earlier phase: position, progression, vitals, inventory,
/// equipment, hotbar, party, and any pending zone transfer. It reads and writes no component; the sink is
/// its only output.
/// </para>
/// <para>
/// A player entity must own <see cref="Position"/>, <see cref="PlayerProfile"/>, <see cref="Appearance"/>,
/// <see cref="Vitals"/>, <see cref="Progression"/>, <see cref="InventoryState"/>,
/// <see cref="EquipmentState"/>, and <see cref="HotbarState"/>. A missing required component is an
/// invariant violation, not a reason to skip a save: the system reports it, keeps the last known good
/// snapshot of that character, marks the session degraded, and enqueues nothing for it. The next healthy
/// tick clears the degraded mark and enqueues again. <see cref="ZoneTransfer"/> is optional because a
/// player normally has no pending transfer; its absence means "no transfer pending", the same state a
/// default component carries.
/// </para>
/// <para>
/// The system is deterministic and allocation-free on the healthy path: it iterates the ascending entity
/// slots of the query, copies component values into one value type, and enqueues through a port. It reads
/// no wall clock, uses no random stream, and keeps no authoritative state in a field. Only the diagnostic
/// message of an invariant violation formats a string, and only when a trace listener is attached.
/// </para>
/// </remarks>
[System(
    Phase = SystemPhase.Persistence,
    Reads = [
        typeof(Position),
        typeof(PlayerProfile),
        typeof(Appearance),
        typeof(Vitals),
        typeof(Progression),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(HotbarState),
        typeof(ZoneTransfer),
    ],
    Writes = [],
    Cadence = 1)]
public sealed class CharacterSnapshotSystem : ISystem
{
    /// <summary>The number of character rows the system keeps last-known-good state for.</summary>
    /// <remarks>
    /// The table is per zone, so a zone that hosts more than this many distinct players still extracts and
    /// enqueues every healthy snapshot; it can only lose the degraded-session bookkeeping and the retained
    /// last known good value for the extra rows. A host that expects larger zones raises the bound in a
    /// configuration package rather than growing an unbounded dictionary on the tick thread.
    /// </remarks>
    public const int MaxTrackedPlayers = 128;

    private readonly ICharacterSnapshotSink _sink;
    private readonly IPartyQuery? _partyQuery;
    private readonly TrackedCharacter[] _tracked = new TrackedCharacter[MaxTrackedPlayers];

    /// <summary>Initializes the snapshot system.</summary>
    /// <param name="sink">The sink that receives the snapshots.</param>
    /// <param name="partyQuery">
    /// The party query the snapshot reads the party identity from, or <see langword="null"/> when the host
    /// runs without parties. A character in no party, or a host without the port, snapshots
    /// <see cref="PartyId.Empty"/>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="sink"/> is <see langword="null"/>.</exception>
    public CharacterSnapshotSystem(ICharacterSnapshotSink sink, IPartyQuery? partyQuery = null)
    {
        ArgumentNullException.ThrowIfNull(sink);

        _sink = sink;
        _partyQuery = partyQuery;
    }

    /// <summary>Gets the number of characters currently marked degraded.</summary>
    public int DegradedCount
    {
        get
        {
            var count = 0;

            for (var index = 0; index < MaxTrackedPlayers; index++)
            {
                if (_tracked[index].Degraded)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Determines whether a character is marked degraded by an invariant violation.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <returns><see langword="true"/> when the last extraction of the character failed.</returns>
    public bool IsDegraded(EntityKey key)
    {
        var index = IndexOf(key);
        return index >= 0 && _tracked[index].Degraded;
    }

    /// <summary>Reads the last healthy snapshot retained for a degraded character.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="snapshot">The last healthy snapshot, when one was captured.</param>
    /// <returns><see langword="true"/> when a healthy snapshot is retained for the character.</returns>
    public bool TryGetLastKnownGood(EntityKey key, out CharacterSnapshot snapshot)
    {
        var index = IndexOf(key);

        if (index >= 0 && _tracked[index].HasSnapshot)
        {
            snapshot = _tracked[index].Snapshot;
            return true;
        }

        snapshot = default;
        return false;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;

        foreach (var handle in world.Query<PlayerProfile>())
        {
            var key = world.Entities.Key(handle);
            var missing = MissingComponents(world, handle);

            if (missing != 0)
            {
                MarkDegraded(key, handle, missing);
                continue;
            }

            var snapshot = Build(context, world, handle, key);
            Track(snapshot);
            _sink.Enqueue(snapshot);
        }
    }

    /// <summary>Computes the bit set of required components the entity does not own.</summary>
    private static RequiredComponents MissingComponents(World world, EntityHandle handle)
    {
        var missing = RequiredComponents.None;

        if (!world.Has<Position>(handle))
        {
            missing |= RequiredComponents.Position;
        }

        if (!world.Has<Appearance>(handle))
        {
            missing |= RequiredComponents.Appearance;
        }

        if (!world.Has<Vitals>(handle))
        {
            missing |= RequiredComponents.Vitals;
        }

        if (!world.Has<Progression>(handle))
        {
            missing |= RequiredComponents.Progression;
        }

        if (!world.Has<InventoryState>(handle))
        {
            missing |= RequiredComponents.Inventory;
        }

        if (!world.Has<EquipmentState>(handle))
        {
            missing |= RequiredComponents.Equipment;
        }

        if (!world.Has<HotbarState>(handle))
        {
            missing |= RequiredComponents.Hotbar;
        }

        return missing;
    }

    /// <summary>Builds one snapshot from the required and optional components of a player.</summary>
    private CharacterSnapshot Build(in SystemContext context, World world, EntityHandle handle, EntityKey key)
    {
        var hasTransfer = world.Has<ZoneTransfer>(handle);
        var transfer = hasTransfer ? world.Read<ZoneTransfer>(handle) : default;
        var party = _partyQuery is not null && _partyQuery.TryGetParty(key, out var view)
            ? view.Id
            : PartyId.Empty;

        return new CharacterSnapshot(
            key,
            handle,
            context.Tick.Tick,
            context.Content.Revision,
            context.Content.SchemaVersion,
            CharacterSnapshot.CurrentSchemaVersion,
            world.Read<Position>(handle),
            world.Read<PlayerProfile>(handle),
            world.Read<Appearance>(handle),
            world.Read<Vitals>(handle),
            world.Read<Progression>(handle),
            world.Read<InventoryState>(handle),
            world.Read<EquipmentState>(handle),
            world.Read<HotbarState>(handle),
            party,
            hasTransfer && transfer.HasTarget,
            transfer);
    }

    /// <summary>Retains a healthy snapshot and clears the degraded mark of that character.</summary>
    private void Track(in CharacterSnapshot snapshot)
    {
        var index = IndexOf(snapshot.Key);

        if (index < 0)
        {
            index = ReserveSlot();
        }

        if (index < 0)
        {
            return;
        }

        _tracked[index].Key = snapshot.Key;
        _tracked[index].Snapshot = snapshot;
        _tracked[index].HasSnapshot = true;
        _tracked[index].Degraded = false;
    }

    /// <summary>Marks a character degraded and reports the missing components without dropping the last good value.</summary>
    private void MarkDegraded(EntityKey key, EntityHandle handle, RequiredComponents missing)
    {
        var index = IndexOf(key);

        if (index < 0)
        {
            index = ReserveSlot();
        }

        if (index < 0)
        {
            Report(handle, missing);
            return;
        }

        _tracked[index].Key = key;
        _tracked[index].Degraded = true;
        Report(handle, missing);
    }

    /// <summary>Reports the invariant violation through the trace channel, never as authoritative state.</summary>
    private static void Report(EntityHandle handle, RequiredComponents missing)
    {
        if (Trace.Listeners.Count == 0)
        {
            return;
        }

        Trace.TraceError(
            FormattableString.Invariant(
                $"CharacterSnapshotSystem: player {handle} is missing required component(s) {missing}; the last known good snapshot is retained and the session is marked degraded."));
    }

    /// <summary>Finds the tracking slot of one character, or <c>-1</c>.</summary>
    private int IndexOf(EntityKey key)
    {
        for (var index = 0; index < MaxTrackedPlayers; index++)
        {
            if (_tracked[index].Tracked && _tracked[index].Key.Equals(key))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Reserves a free tracking slot, or <c>-1</c> when the table is full.</summary>
    private int ReserveSlot()
    {
        for (var index = 0; index < MaxTrackedPlayers; index++)
        {
            if (!_tracked[index].Tracked)
            {
                _tracked[index].Tracked = true;
                return index;
            }
        }

        return -1;
    }

    /// <summary>One retained character row: identity, last known good snapshot, and degradation mark.</summary>
    private struct TrackedCharacter
    {
        public EntityKey Key;
        public CharacterSnapshot Snapshot;
        public bool Tracked;
        public bool HasSnapshot;
        public bool Degraded;
    }

    /// <summary>The required components a player entity must own to be snapshotted.</summary>
    [Flags]
    private enum RequiredComponents
    {
        /// <summary>Every required component is present.</summary>
        None = 0,

        /// <summary>The placement component is missing.</summary>
        Position = 1,

        /// <summary>The avatar description is missing.</summary>
        Appearance = 2,

        /// <summary>The vital pools are missing.</summary>
        Vitals = 4,

        /// <summary>The progression state is missing.</summary>
        Progression = 8,

        /// <summary>The inventory is missing.</summary>
        Inventory = 16,

        /// <summary>The equipment is missing.</summary>
        Equipment = 32,

        /// <summary>The hotbar is missing.</summary>
        Hotbar = 64,
    }
}
