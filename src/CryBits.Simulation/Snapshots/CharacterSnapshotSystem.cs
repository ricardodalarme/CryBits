using CryBits.Content.Catalogs;
using EquipmentSlotCatalog = CryBits.Content.Definitions.EquipmentSlotCatalog;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Variables;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CryBits.Simulation.Snapshots;

/// <summary>
/// The immutable durable state of one character at one tick.
/// </summary>
/// <remarks>
/// <para>
/// The snapshot is the complete extraction of a player entity: identity, zone, placement, profile,
/// appearance, progression, vitals, inventory, equipment, hotbar, quest log, an optional pending zone
/// transfer, and the party the character belongs to. It also pins the content revision and schema versions it was produced
/// against, so a persistence worker can reject a row written by an incompatible catalog or code shape.
/// </para>
/// <para>
/// The value carries its fixed engine components as plain values and the module save sections as an
/// immutable array of immutable records. Enqueuing it copies the values into the sink's own storage,
/// which lets a persistence worker write it off-thread without touching the world.
/// </para>
/// <para>
/// The snapshot schema version is separate from <see cref="ContentSchemaVersion"/>: the latter identifies
/// the shape of the content model, the former the shape of this durable row. A change to either must not be
/// confused with a content data revision, which is <see cref="ContentRevision"/>.
/// </para>
/// </remarks>
public readonly struct CharacterSnapshot
{
    /// <summary>Whether two snapshots save the same character, wherever it stands and whenever it was taken.</summary>
    /// <param name="other">The snapshot to compare with.</param>
    /// <returns><see langword="true"/> when nothing but the position and the tick can differ.</returns>
    public bool SameExceptPosition(in CharacterSnapshot other) =>
        !(!other.ContentRevision.Equals(ContentRevision)
        || !other.Profile.Equals(Profile)
        || !other.Appearance.Equals(Appearance)
        || !other.Vitals.Equals(Vitals)
        || !other.Progression.Equals(Progression)
        || !other.Inventory.Equals(Inventory)
        || !other.Equipment.Equals(Equipment)
        || !other.Hotbar.Equals(Hotbar)
        || !other.Quests.Equals(Quests)
        || !other.Party.Equals(Party)
        || other.HasPendingTransfer != HasPendingTransfer
        || !other.Transfer.Equals(Transfer)
        || !SameSections(other.Sections, Sections)
        || !SameStats(other.Stats, Stats)
        || !SameVitals(other.CustomVitals, CustomVitals)
        || !SameEquipment(other.CustomEquipment, CustomEquipment)
        || !SameStatuses(other.ActiveStatuses, ActiveStatuses)
        || !other.Spells.SequenceEqual(Spells));

    private static bool SameStatuses(ImmutableArray<StatusSaveValue> left, ImmutableArray<StatusSaveValue> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares the saved content-defined vital values in order.</summary>
    private static bool SameVitals(ImmutableArray<VitalSaveValue> left, ImmutableArray<VitalSaveValue> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares the saved custom equipment slots in order.</summary>
    private static bool SameEquipment(ImmutableArray<EquipmentSaveSlot> left, ImmutableArray<EquipmentSaveSlot> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares the saved content-defined stat values in order.</summary>
    private static bool SameStats(ImmutableArray<StatSaveValue> left, ImmutableArray<StatSaveValue> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares the saved module sections in order.</summary>
    private static bool SameSections(ImmutableArray<ModuleSaveSection> left, ImmutableArray<ModuleSaveSection> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!left[index].Equals(right[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The schema version of the durable character row this build produces.</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>Creates a character snapshot.</summary>
    /// <param name="key">The durable identity of the character.</param>
    /// <param name="handle">
    /// The zone-local handle the snapshot was taken from. Diagnostic only: it is never persisted as an
    /// identity and is meaningless outside the zone and process that produced it.
    /// </param>
    /// <param name="zone">The zone the snapshot was taken in.</param>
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
    /// <param name="quests">The accepted and finished quest entries.</param>
    /// <param name="party">The party the character belongs to, or <see cref="PartyId.Empty"/>.</param>
    /// <param name="hasPendingTransfer">Whether the character has a pending zone transfer.</param>
    /// <param name="transfer">The pending transfer, or a default value when none is pending.</param>
    /// <param name="sections">
    /// The saved module sections of the character, or a default array when the character has no saved
    /// module components.
    /// </param>
    /// <param name="stats">
    /// The allocated values of the game's content-defined stats, or a default array when the game defines
    /// none.
    /// </param>
    /// <param name="customEquipment">
    /// Every content-defined equipment slot, with an empty item when nothing is worn, or a default array when
    /// the game defines none.
    /// </param>
    /// <param name="customVitals">
    /// The current values of the game's content-defined vital pools, or a default array when the game
    /// defines none.
    /// </param>
    /// <param name="spells">The known spells.</param>
    /// <param name="activeStatuses">
    /// Active status effects persisted for this character, or a default array when none are active.
    /// </param>
    public CharacterSnapshot(
        EntityKey key,
        EntityHandle handle,
        ZoneId zone,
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
        QuestLog quests,
        PartyId party,
        bool hasPendingTransfer,
        ZoneTransfer transfer,
        ImmutableArray<ModuleSaveSection> sections = default,
        ImmutableArray<StatSaveValue> stats = default,
        ImmutableArray<EquipmentSaveSlot> customEquipment = default,
        ImmutableArray<VitalSaveValue> customVitals = default,
        ImmutableArray<StatusSaveValue> activeStatuses = default,
        ImmutableArray<SpellSaveValue> spells = default)
    {
        Key = key;
        Handle = handle;
        Zone = zone;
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
        Quests = quests;
        Party = party;
        HasPendingTransfer = hasPendingTransfer;
        Transfer = transfer;
        Sections = sections.IsDefault ? ImmutableArray<ModuleSaveSection>.Empty : sections;
        Stats = stats.IsDefault ? ImmutableArray<StatSaveValue>.Empty : stats;
        CustomEquipment = customEquipment.IsDefault ? ImmutableArray<EquipmentSaveSlot>.Empty : customEquipment;
        CustomVitals = customVitals.IsDefault ? ImmutableArray<VitalSaveValue>.Empty : customVitals;
        ActiveStatuses = activeStatuses.IsDefault ? ImmutableArray<StatusSaveValue>.Empty : activeStatuses;
        Spells = spells.IsDefault ? ImmutableArray<SpellSaveValue>.Empty : spells;
    }

    /// <summary>Gets the durable identity of the character.</summary>
    public EntityKey Key { get; }

    /// <summary>Gets the zone-local handle the snapshot was taken from. Diagnostic only; never persist it.</summary>
    public EntityHandle Handle { get; }

    /// <summary>Gets the zone the snapshot was taken in.</summary>
    public ZoneId Zone { get; }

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

    /// <summary>Gets the accepted and finished quest entries.</summary>
    public QuestLog Quests { get; }

    /// <summary>Gets the party the character belongs to, or <see cref="PartyId.Empty"/>.</summary>
    public PartyId Party { get; }

    /// <summary>Gets a value indicating whether the character has a pending zone transfer.</summary>
    public bool HasPendingTransfer { get; }

    /// <summary>Gets the pending zone transfer, or a default value when none is pending.</summary>
    public ZoneTransfer Transfer { get; }

    /// <summary>Gets the saved module sections captured for the character, in component id order.</summary>
    public ImmutableArray<ModuleSaveSection> Sections { get; }

    /// <summary>Gets the allocated values of the game's content-defined stats, in catalog order.</summary>
    public ImmutableArray<StatSaveValue> Stats { get; }

    /// <summary>Gets every content-defined equipment slot; an empty item means nothing is worn.</summary>
    public ImmutableArray<EquipmentSaveSlot> CustomEquipment { get; }

    /// <summary>Gets the current values of the game's content-defined vital pools.</summary>
    public ImmutableArray<VitalSaveValue> CustomVitals { get; }

    /// <summary>Gets the active status effects persisted for this character.</summary>
    public ImmutableArray<StatusSaveValue> ActiveStatuses { get; }

    /// <summary>Gets the known spells persisted for this character.</summary>
    public ImmutableArray<SpellSaveValue> Spells { get; }
}

/// <summary>
/// The durability port of the character snapshot system.
/// </summary>
/// <remarks>
/// <para>
/// The simulation owns this interface; the server implements it. <see cref="TryEnqueue"/> must copy the
/// snapshot into a bounded, non-blocking queue and return: it is called on the authoritative tick thread and
/// must not perform database I/O, block, or mutate the world. It reports whether the queue accepted the
/// snapshot, so the system can count a rejection, mark the character degraded, and retry on a later tick
/// instead of losing the save silently.
/// </para>
/// <para>
/// The sink is the only way a snapshot leaves the tick. There is no direct repository dependency in
/// <c>CryBits.Simulation</c>, which is why this package adds no persistence reference.
/// </para>
/// </remarks>
public interface ICharacterSnapshotSink
{
    /// <summary>Attempts to enqueue one immutable character snapshot for durable delivery.</summary>
    /// <param name="snapshot">The snapshot to enqueue. It is copied, never retained by reference.</param>
    /// <returns><see langword="true"/> when the bounded queue accepted the snapshot.</returns>
    bool TryEnqueue(in CharacterSnapshot snapshot);
}

/// <summary>
/// A character snapshot sink that may refuse a snapshot after <see cref="ICharacterSnapshotSink.TryEnqueue"/>
/// already returned <see langword="true"/>.
/// </summary>
/// <remarks>
/// <para>
/// The server stages a zone's snapshots until its tick commits (ADR-069). The staged enqueue therefore
/// returns <see langword="true"/> before the sink knows whether the commit will be accepted, and the commit
/// can still be refused by queue capacity or a sealed boundary. A sink that implements this interface
/// reports each refused character here, scoped to the zone whose commit refused it, so that zone's
/// <see cref="CharacterSnapshotSystem"/> can validate the entity is still the same live character, mark
/// the row degraded, count the rejection, report it through the diagnostics port, and retry on the next
/// tick exactly as it does for an immediate refusal.
/// </para>
/// <para>
/// Implementations run on the authoritative tick thread and must not block.
/// </para>
/// </remarks>
public interface ICharacterSnapshotRefusalSource
{
    /// <summary>Removes one deferred snapshot refusal recorded for a zone, if any is queued.</summary>
    /// <param name="zone">The zone whose snapshot system is asking.</param>
    /// <param name="key">The durable identity of the refused character.</param>
    /// <param name="handle">The zone-local handle the snapshot was taken from, for diagnostics only.</param>
    /// <returns><see langword="true"/> when a refusal was removed; otherwise <see langword="false"/>.</returns>
    bool TryTakeRefusal(ZoneId zone, out EntityKey key, out EntityHandle handle);
}

/// <summary>
/// The diagnostics port of the character snapshot system.
/// </summary>
/// <remarks>
/// <para>
/// The system reports an invariant violation, a rejected enqueue, and an exhausted tracking table through
/// this port instead of only formatting a trace message. A host wires the port to its structured log, its
/// metrics, and its session-degradation path, so an operator can count the failures even when no trace
/// listener is attached.
/// </para>
/// <para>
/// Implementations must be non-blocking: they run on the authoritative tick thread. A no-op implementation
/// is a valid logging policy; the system's own counters stay available either way.
/// </para>
/// </remarks>
public interface ICharacterSnapshotDiagnostics
{
    /// <summary>Reports that a required component was missing and the tick was not saved for the character.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="handle">The zone-local handle, for diagnostics only.</param>
    /// <param name="zone">The zone.</param>
    /// <param name="componentId">The missing component identity.</param>
    void MissingRequiredComponent(EntityKey key, EntityHandle handle, ZoneId zone, ushort componentId);

    /// <summary>Reports that the sink rejected an otherwise valid snapshot.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="handle">The zone-local handle, for diagnostics only.</param>
    /// <param name="zone">The zone.</param>
    void SnapshotRejected(EntityKey key, EntityHandle handle, ZoneId zone);

    /// <summary>Reports that the tracking table no longer has a row for a character's entity slot.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="handle">The zone-local handle, for diagnostics only.</param>
    /// <param name="zone">The zone.</param>
    void TrackingExhausted(EntityKey key, EntityHandle handle, ZoneId zone);
}

/// <summary>
/// The extraction options of the character snapshot system.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SaveCadenceTicks"/> is the maximum age of a save for a character whose state did not change.
/// A changed snapshot is still saved immediately, so the cadence only suppresses unchanged rows.
/// </para>
/// <para>
/// The default cadence is one tick because that is the deterministic development and test setting. W7-H
/// must configure production volume deliberately: a 30 Hz world with N players produces N snapshots per
/// second at cadence 1, which is too much for the durable outbox. The intended production setting is
/// <c>SaveCadenceTicks = 30</c> (at most one unchanged save per character per second) together with the
/// dirty check, plus the persistence worker's own batching and rate limit.
/// </para>
/// </remarks>
public readonly record struct CharacterSnapshotOptions
{
    /// <summary>The default save cadence: every tick.</summary>
    public const int DefaultSaveCadenceTicks = 1;

    /// <summary>The default number of character rows whose last known good state is retained.</summary>
    public const int DefaultTrackedPlayerCapacity = 256;

    /// <summary>Creates snapshot extraction options.</summary>
    /// <param name="saveCadenceTicks">The maximum age in ticks of an unchanged save. Must be positive.</param>
    /// <param name="trackedPlayerCapacity">
    /// The number of entity slots whose last known good snapshot is retained. Must be between 1 and 4096.
    /// </param>
    /// <param name="requirePartyQuery">
    /// Whether the construction must fail when no <see cref="IPartyQuery"/> is supplied. A host that runs
    /// parties must set this so it cannot silently persist <see cref="PartyId.Empty"/> for every character.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public CharacterSnapshotOptions(
        int saveCadenceTicks = DefaultSaveCadenceTicks,
        int trackedPlayerCapacity = DefaultTrackedPlayerCapacity,
        bool requirePartyQuery = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(saveCadenceTicks);

        if (trackedPlayerCapacity is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(
                nameof(trackedPlayerCapacity),
                trackedPlayerCapacity,
                "The tracked player capacity must be between 1 and 4096 entity slots.");
        }

        SaveCadenceTicks = saveCadenceTicks;
        TrackedPlayerCapacity = trackedPlayerCapacity;
        RequirePartyQuery = requirePartyQuery;
    }

    /// <summary>Gets the default options: one-tick cadence, 256 tracked entity slots, party query optional.</summary>
    public static CharacterSnapshotOptions Default { get; } = new(
        DefaultSaveCadenceTicks,
        DefaultTrackedPlayerCapacity,
        requirePartyQuery: false);

    /// <summary>Gets the maximum age in ticks of an unchanged save.</summary>
    public int SaveCadenceTicks { get; }

    /// <summary>Gets the number of entity slots whose last known good snapshot is retained.</summary>
    public int TrackedPlayerCapacity { get; }

    /// <summary>Gets a value indicating whether a missing <see cref="IPartyQuery"/> is a construction error.</summary>
    public bool RequirePartyQuery { get; }
}

/// <summary>
/// The persistence-phase system that extracts one immutable character snapshot per dirty player and enqueues
/// it within the configured save cadence.
/// </summary>
/// <remarks>
/// <para>
/// The system runs at the end of the tick in <see cref="SystemPhase.Persistence"/>, after replication, so a
/// snapshot observes the settled state of every earlier phase: position, progression, vitals, inventory,
/// equipment, hotbar, quest log, party, and any pending zone transfer. It reads and writes no component;
/// the sink is its only output.
/// </para>
/// <para>
/// A player entity must own <see cref="Position"/>, <see cref="PlayerProfile"/>, <see cref="Appearance"/>,
/// <see cref="Vitals"/>, <see cref="Progression"/>, <see cref="InventoryState"/>,
/// <see cref="EquipmentState"/>, <see cref="HotbarState"/>, and <see cref="QuestLog"/>. A missing required
/// component is an
/// invariant violation, not a reason to skip a save: the system reports it through
/// <see cref="ICharacterSnapshotDiagnostics"/> and its own counters, keeps the last known good snapshot of
/// that character, marks the session degraded, and enqueues nothing for it. The next healthy tick clears the
/// degraded mark and enqueues again. <see cref="ZoneTransfer"/> is optional because a player normally has no
/// pending transfer; its absence means "no transfer pending", the same state a default component carries.
/// </para>
/// <para>
/// A healthy character is saved when its state changed since the last successful enqueue, when it was
/// degraded, or when <see cref="CharacterSnapshotOptions.SaveCadenceTicks"/> elapsed. An unchanged character
/// is not re-enqueued every tick, which is what keeps the durable volume bounded for W7-H.
/// </para>
/// <para>
/// Last known good state is indexed by <see cref="EntityHandle.Index"/>, not by durable identity, so the
/// table is bounded and a slot reuse overwrites its own row. Rows whose entity is no longer alive are
/// evicted at the end of every tick, so a zone cannot leak tracking rows as players leave. A handle index
/// beyond the configured capacity is reported through <see cref="ICharacterSnapshotDiagnostics"/> and still
/// enqueues the snapshot; it only loses the degraded-retry bookkeeping for that slot.
/// </para>
/// <para>
/// The system is deterministic and allocation-free on the healthy path: it iterates the ascending entity
/// slots of the query, copies component values into one value type, and enqueues through a port. It reads
/// no wall clock, uses no random stream, and keeps no authoritative state in a field. Only the diagnostic
/// message of an invariant violation formats a string, and only when a trace listener is attached.
/// <para>
/// A sink that implements <see cref="ICharacterSnapshotRefusalSource"/> can report a snapshot refused after
/// a staged enqueue already returned <see langword="true"/>. The system drains only the reports recorded for
/// its own zone at the start of its next run; each refusal is validated against the world so a stale,
/// destroyed, or reused entity slot cannot mark a live character degraded. A valid refused character's row
/// is marked degraded, the rejection is counted and reported through
/// <see cref="ICharacterSnapshotDiagnostics.SnapshotRejected"/>, and the same run retries the save.
/// </para>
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
        typeof(QuestLog),
        typeof(ZoneTransfer),
        typeof(ActiveStatuses),
        typeof(Spellbook),
    ],
    Writes = [],
    Cadence = 1)]
public sealed class CharacterSnapshotSystem : ISystem
{
    private readonly ICharacterSnapshotSink _sink;
    private readonly IPartyQuery? _partyQuery;
    private readonly ICharacterSnapshotDiagnostics? _diagnostics;
    private readonly VariableStore? _variables;
    private readonly CharacterSnapshotOptions _options;
    private readonly TrackedCharacter[] _tracked;

    // Scratch for the lists of one character, so a list that did not change costs no allocation.
    private readonly List<SpellSaveValue> _spells = [];
    private readonly List<StatusSaveValue> _statuses = [];
    private readonly List<EquipmentSaveSlot> _customEquipment = [];
    private readonly List<VitalSaveValue> _customVitals = [];
    private readonly List<StatSaveValue> _stats = [];

    private int _invariantViolationCount;
    private int _rejectedSnapshotCount;
    private int _trackingExhaustedCount;

    /// <summary>Initializes the snapshot system.</summary>
    /// <param name="sink">The sink that receives the snapshots.</param>
    /// <param name="partyQuery">
    /// The party query the snapshot reads the party identity from, or <see langword="null"/> when the host
    /// runs without parties. A character in no party snapshots <see cref="PartyId.Empty"/>.
    /// </param>
    /// <param name="options">
    /// The extraction options, or <see langword="null"/> for <see cref="CharacterSnapshotOptions.Default"/>.
    /// </param>
    /// <param name="diagnostics">
    /// The diagnostics port, or <see langword="null"/> when the host only reads the system counters.
    /// </param>
    /// <param name="variables">
    /// The variable store whose character variables are captured into the <c>rpg.variables</c> save section,
    /// or <see langword="null"/> when variables are unused.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="sink"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentNullException">
    /// The options require a party query and <paramref name="partyQuery"/> is <see langword="null"/>.
    /// </exception>
    public CharacterSnapshotSystem(
        ICharacterSnapshotSink sink,
        IPartyQuery? partyQuery = null,
        CharacterSnapshotOptions? options = null,
        ICharacterSnapshotDiagnostics? diagnostics = null,
        VariableStore? variables = null)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var resolved = Normalize(options ?? CharacterSnapshotOptions.Default);

        if (resolved.RequirePartyQuery && partyQuery is null)
        {
            throw new ArgumentNullException(
                nameof(partyQuery),
                "The snapshot options require a party query so a character's party is never saved as empty by omission.");
        }

        _sink = sink;
        _partyQuery = partyQuery;
        _options = resolved;
        _diagnostics = diagnostics;
        _variables = variables;
        _tracked = new TrackedCharacter[resolved.TrackedPlayerCapacity];
    }

    /// <summary>Gets the extraction options.</summary>
    public CharacterSnapshotOptions Options => _options;

    /// <summary>Replaces the zero values of a <c>default</c> options value with the documented defaults.</summary>
    private static CharacterSnapshotOptions Normalize(CharacterSnapshotOptions options)
    {
        var cadence = options.SaveCadenceTicks > 0
            ? options.SaveCadenceTicks
            : CharacterSnapshotOptions.DefaultSaveCadenceTicks;
        var capacity = options.TrackedPlayerCapacity is >= 1 and <= 4096
            ? options.TrackedPlayerCapacity
            : CharacterSnapshotOptions.DefaultTrackedPlayerCapacity;

        return new CharacterSnapshotOptions(cadence, capacity, options.RequirePartyQuery);
    }

    /// <summary>Gets the number of characters currently marked degraded for any reason.</summary>
    public int DegradedCount
    {
        get
        {
            var count = 0;

            for (var index = 0; index < _tracked.Length; index++)
            {
                if (_tracked[index].Tracked && _tracked[index].Degraded)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Gets the number of tracking rows the system currently holds, including degraded rows.</summary>
    public int TrackedCount
    {
        get
        {
            var count = 0;

            for (var index = 0; index < _tracked.Length; index++)
            {
                if (_tracked[index].Tracked)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Gets the number of invariant violations observed over the system's lifetime.</summary>
    public int InvariantViolationCount => _invariantViolationCount;

    /// <summary>Gets the number of snapshots the sink rejected, which are retried on a later tick.</summary>
    public int RejectedSnapshotCount => _rejectedSnapshotCount;

    /// <summary>Gets the number of entity slots beyond the configured tracking capacity.</summary>
    public int TrackingExhaustedCount => _trackingExhaustedCount;

    /// <summary>Determines whether a character is marked degraded.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <returns><see langword="true"/> when the last extraction of the character failed or was rejected.</returns>
    public bool IsDegraded(EntityKey key)
    {
        var index = IndexOf(key);
        return index >= 0 && _tracked[index].Degraded;
    }

    /// <summary>Reads the last healthy snapshot retained for a degraded character.</summary>
    /// <param name="key">The durable character identity.</param>
    /// <param name="snapshot">The last healthy snapshot, when one was captured and accepted.</param>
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
        var zone = context.Random.Zone;
        var tick = context.Tick.Tick.Value;

        ReportDeferredRefusals(world, zone);
        foreach (var handle in world.Query<PlayerProfile>())
        {
            var key = world.Entities.Key(handle);
            var missing = MissingComponents(world, handle);

            if (missing != 0)
            {
                _invariantViolationCount++;
                ReportMissing(key, handle, zone, missing);
                MarkDegraded(handle, key, zone);
                continue;
            }

            var snapshot = Build(context, world, handle, key, zone, LastSaved(handle, key));
            Save(snapshot, handle, key, zone, tick);
        }

        EvictOrphans(world);
    }

    private CharacterSnapshot LastSaved(EntityHandle handle, EntityKey key) =>
        handle.Index < (uint)_tracked.Length && _tracked[(int)handle.Index] is { HasSnapshot: true } row && row.Key.Equals(key)
            ? row.Snapshot
            : default;

    /// <summary>The previous list when it already says the same, so only a change allocates.</summary>
    private static ImmutableArray<T> Keep<T>(ImmutableArray<T> previous, List<T> current)
    {
        ReadOnlySpan<T> items = CollectionsMarshal.AsSpan(current);
        return !previous.IsDefault && previous.AsSpan().SequenceEqual(items, EqualityComparer<T>.Default)
            ? previous
            : ImmutableArray.Create(items);
    }

    /// <summary>Reports every deferred refusal recorded for this zone by the sink since the last run.</summary>
    /// <param name="world">The zone world the refusals belong to.</param>
    /// <param name="zone">The zone whose snapshot system is running.</param>
    /// <remarks>
    /// <para>
    /// The refusal means the snapshot the system marked clean was actually not accepted at commit time. The
    /// row is degraded, the rejection is counted and reported, and the normal save path in this same run
    /// retries it because a degraded row is always due.
    /// </para>
    /// <para>
    /// A refusal is applied only when its handle still names a live entity with the same durable key and the
    /// tracking row belongs to that same key. A destroyed or reused slot and a foreign row are counted but
    /// never touched, so a late refusal cannot degrade or overwrite a live character's tracking row.
    /// </para>
    /// </remarks>
    private void ReportDeferredRefusals(World world, ZoneId zone)
    {
        if (_sink is not ICharacterSnapshotRefusalSource refusals)
        {
            return;
        }

        while (refusals.TryTakeRefusal(zone, out EntityKey key, out EntityHandle handle))
        {
            _rejectedSnapshotCount++;
            _diagnostics?.SnapshotRejected(key, handle, zone);

            if (handle.Index >= (uint)_tracked.Length
                || !world.Entities.IsAlive(handle)
                || !world.Entities.Key(handle).Equals(key))
            {
                continue;
            }

            ref var row = ref _tracked[(int)handle.Index];

            if (row.Tracked && !row.Key.Equals(key))
            {
                continue;
            }

            if (!row.Tracked)
            {
                row = default;
                row.Key = key;
                row.Handle = handle;
                row.Tracked = true;
            }

            row.Degraded = true;
        }
    }

    /// <summary>Retains and enqueues one healthy snapshot when it is dirty, degraded, or due.</summary>
    private void Save(
        in CharacterSnapshot snapshot,
        EntityHandle handle,
        EntityKey key,
        ZoneId zone,
        long tick)
    {
        if (handle.Index >= (uint)_tracked.Length)
        {
            _trackingExhaustedCount++;
            _diagnostics?.TrackingExhausted(key, handle, zone);
            Enqueue(snapshot, handle, key, zone);
            return;
        }

        ref var row = ref _tracked[(int)handle.Index];
        var dirty = !row.HasSnapshot || HasChanged(row.Snapshot, snapshot);
        var due = row.LastSavedTick < 0
            || tick - row.LastSavedTick >= _options.SaveCadenceTicks;

        row.Key = key;
        row.Handle = handle;
        row.Tracked = true;

        if (!row.Degraded && !dirty && !due)
        {
            return;
        }

        if (!_sink.TryEnqueue(snapshot))
        {
            _rejectedSnapshotCount++;
            row.Degraded = true;
            _diagnostics?.SnapshotRejected(key, handle, zone);
            return;
        }

        row.Snapshot = snapshot;
        row.HasSnapshot = true;
        row.Degraded = false;
        row.LastSavedTick = tick;
    }

    /// <summary>Attempts to enqueue a snapshot that has no tracking row.</summary>
    private void Enqueue(in CharacterSnapshot snapshot, EntityHandle handle, EntityKey key, ZoneId zone)
    {
        if (!_sink.TryEnqueue(snapshot))
        {
            _rejectedSnapshotCount++;
            _diagnostics?.SnapshotRejected(key, handle, zone);
        }
    }

    /// <summary>Marks a character degraded without dropping its last known good snapshot.</summary>
    private void MarkDegraded(EntityHandle handle, EntityKey key, ZoneId zone)
    {
        if (handle.Index >= (uint)_tracked.Length)
        {
            _trackingExhaustedCount++;
            _diagnostics?.TrackingExhausted(key, handle, zone);
            return;
        }

        ref var row = ref _tracked[(int)handle.Index];
        row.Key = key;
        row.Handle = handle;
        row.Tracked = true;
        row.Degraded = true;
    }

    /// <summary>Evicts the tracking rows whose entity slot no longer holds the tracked entity.</summary>
    private void EvictOrphans(World world)
    {
        for (var index = 0; index < _tracked.Length; index++)
        {
            ref var row = ref _tracked[index];

            if (!row.Tracked)
            {
                continue;
            }

            if (!world.Entities.IsAlive(row.Handle))
            {
                row = default;
            }
        }
    }

    /// <summary>Compares the saved and current snapshot state, excluding the extraction tick.</summary>
    private static bool HasChanged(in CharacterSnapshot previous, in CharacterSnapshot current) =>
        !previous.Position.Equals(current.Position) || !current.SameExceptPosition(in previous);

    /// <summary>Compares the saved active statuses in order.</summary>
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

        if (!world.Has<QuestLog>(handle))
        {
            missing |= RequiredComponents.QuestLog;
        }

        return missing;
    }

    /// <summary>Builds one snapshot from the required and optional components of a player.</summary>
    private CharacterSnapshot Build(
        in SystemContext context,
        World world,
        EntityHandle handle,
        EntityKey key,
        ZoneId zone,
        in CharacterSnapshot previous)
    {
        var hasTransfer = world.Has<ZoneTransfer>(handle);
        var transfer = hasTransfer ? world.Read<ZoneTransfer>(handle) : default;
        var party = _partyQuery is not null && _partyQuery.TryGetParty(key, out var view)
            ? view.Id
            : PartyId.Empty;
        var sections = world.Components.CaptureSaved(world, handle);
        if (_variables?.CaptureCharacterSection(key) is { } variableSection)
        {
            sections = !sections.IsDefaultOrEmpty
                ? sections.Add(variableSection)
                : previous.Sections is { IsDefault: false, Length: 1 } kept && kept[0].Equals(variableSection)
                    ? kept
                    : [variableSection];
        }
        var progression = world.Read<Progression>(handle);
        var statValues = CaptureStats(context.Content, progression, previous.Stats);
        var equipment = world.Read<EquipmentState>(handle);
        var customEquipment = CaptureCustomEquipment(context.Content, equipment, previous.CustomEquipment);
        var customPools = world.Components.TryGet<CustomVitals>(out _) && world.Has<CustomVitals>(handle)
            ? world.Read<CustomVitals>(handle)
            : default;
        var customVitals = CaptureCustomVitals(context.Content, customPools, previous.CustomVitals);
        var activeStatuses = CaptureActiveStatuses(
            context.Content,
            world.Components.TryGet<ActiveStatuses>(out _) && world.Has<ActiveStatuses>(handle)
                ? world.Read<ActiveStatuses>(handle)
                : default,
            context.Tick.Tick.Value,
            previous.ActiveStatuses);

        return new CharacterSnapshot(
            key,
            handle,
            zone,
            context.Tick.Tick,
            context.Content.Revision,
            context.Content.SchemaVersion,
            CharacterSnapshot.CurrentSchemaVersion,
            world.Read<Position>(handle),
            world.Read<PlayerProfile>(handle),
            world.Read<Appearance>(handle),
            world.Read<Vitals>(handle),
            progression,
            world.Read<InventoryState>(handle),
            equipment,
            world.Read<HotbarState>(handle),
            world.Read<QuestLog>(handle),
            party,
            hasTransfer && transfer.HasTarget,
            transfer,
            sections,
            statValues,
            customEquipment,
            customVitals,
            activeStatuses,
            CaptureSpells(
                world.Components.TryGet<Spellbook>(out _) && world.Has<Spellbook>(handle)
                    ? world.Read<Spellbook>(handle)
                    : default,
                context.Tick.Tick.Value,
                previous.Spells));
    }

    /// <summary>Captures known spells with what is left of their cooldowns.</summary>
    private ImmutableArray<SpellSaveValue> CaptureSpells(
        in Spellbook book,
        long currentTick,
        ImmutableArray<SpellSaveValue> previous)
    {
        _spells.Clear();
        foreach (var slot in book.Slots)
        {
            if (!slot.IsEmpty)
            {
                _spells.Add(new SpellSaveValue(slot.Spell.Value, Math.Max(0, slot.ReadyAtTick - currentTick)));
            }
        }

        return Keep(previous, _spells);
    }

    /// <summary>Captures active statuses that survive logout, keyed by status key with remaining ticks.</summary>
    private ImmutableArray<StatusSaveValue> CaptureActiveStatuses(
        ContentSnapshot content,
        in ActiveStatuses statuses,
        long currentTick,
        ImmutableArray<StatusSaveValue> previous)
    {
        if (statuses.IsEmpty)
        {
            return ImmutableArray<StatusSaveValue>.Empty;
        }

        _statuses.Clear();
        var slots = statuses.Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot.IsEmpty || !content.Definitions.Statuses.TryGet(slot.StatusId, out var def))
            {
                continue;
            }

            if ((def.EndTriggers & CryBits.Content.Definitions.StatusEndTrigger.Logout) != 0)
            {
                continue;
            }

            var remaining = slot.ExpiresAtTick > 0 ? Math.Max(1L, slot.ExpiresAtTick - currentTick) : 0L;
            _statuses.Add(new StatusSaveValue(
                def.Key,
                slot.Caster,
                remaining,
                slot.ShieldRemaining,
                slot.Stacks,
                def.CountsOffline));
        }

        return Keep(previous, _statuses);
    }

    /// <summary>Captures every content-defined equipment slot, worn or empty, by its stable key.</summary>
    private ImmutableArray<EquipmentSaveSlot> CaptureCustomEquipment(
        ContentSnapshot content,
        in EquipmentState equipment,
        ImmutableArray<EquipmentSaveSlot> previous)
    {
        var definitions = content.Definitions;
        var count = EquipmentSlotCatalog.CustomSlotCount(definitions);
        if (count == 0)
        {
            return ImmutableArray<EquipmentSaveSlot>.Empty;
        }

        _customEquipment.Clear();
        for (var customIndex = 0; customIndex < count; customIndex++)
        {
            var absolute = EquipmentSlotCatalog.BuiltInCapacity + customIndex;
            if (absolute >= EquipmentState.Capacity)
            {
                break;
            }

            if (!EquipmentSlotCatalog.TryGet(definitions, customIndex, out var definition, out var copy)
                || definition is null)
            {
                continue;
            }

            // An empty slot is listed too: the save must tell "nothing worn" from "slot no longer defined".
            _customEquipment.Add(new EquipmentSaveSlot(definition.Key, copy, equipment.Get(absolute).Item));
        }

        return Keep(previous, _customEquipment);
    }

    /// <summary>Captures every content-defined vital pool by its stable key.</summary>
    private ImmutableArray<VitalSaveValue> CaptureCustomVitals(
        ContentSnapshot content,
        in CustomVitals pools,
        ImmutableArray<VitalSaveValue> previous)
    {
        var definitions = content.Definitions.Vitals;
        if (definitions.Count == 0)
        {
            return ImmutableArray<VitalSaveValue>.Empty;
        }

        var all = definitions.All;
        var count = Math.Min(all.Length, CustomVitals.Capacity);
        _customVitals.Clear();
        for (var index = 0; index < count; index++)
        {
            _customVitals.Add(new VitalSaveValue(all[index].Key, pools.Current(index)));
        }

        return Keep(previous, _customVitals);
    }

    /// <summary>Captures every content-defined stat allocation by its stable key.</summary>
    private ImmutableArray<StatSaveValue> CaptureStats(
        ContentSnapshot content,
        in Progression progression,
        ImmutableArray<StatSaveValue> previous)
    {
        var stats = content.Definitions.Stats;
        if (stats.Count == 0)
        {
            return ImmutableArray<StatSaveValue>.Empty;
        }

        var all = stats.All;
        var count = Math.Min(all.Length, StatValues.Capacity);
        _stats.Clear();
        for (var index = 0; index < count; index++)
        {
            _stats.Add(new StatSaveValue(all[index].Key, progression.CustomStats.Get(index)));
        }

        return Keep(previous, _stats);
    }

    /// <summary>Reports every missing required component through the diagnostics port and the trace channel.</summary>
    private void ReportMissing(EntityKey key, EntityHandle handle, ZoneId zone, RequiredComponents missing)
    {
        if ((missing & RequiredComponents.Position) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Position);
        }

        if ((missing & RequiredComponents.Appearance) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Appearance);
        }

        if ((missing & RequiredComponents.Vitals) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Vitals);
        }

        if ((missing & RequiredComponents.Progression) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Progression);
        }

        if ((missing & RequiredComponents.Inventory) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Inventory);
        }

        if ((missing & RequiredComponents.Equipment) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Equipment);
        }

        if ((missing & RequiredComponents.Hotbar) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Hotbar);
        }

        if ((missing & RequiredComponents.QuestLog) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.QuestLog);
        }

        if (Trace.Listeners.Count == 0)
        {
            return;
        }

        Trace.TraceError(
            FormattableString.Invariant(
                $"CharacterSnapshotSystem: player {handle} in zone {zone} is missing required component(s) {missing}; the last known good snapshot is retained and the session is marked degraded."));
    }

    /// <summary>Finds the tracking row of one durable character identity, or <c>-1</c>.</summary>
    private int IndexOf(EntityKey key)
    {
        for (var index = 0; index < _tracked.Length; index++)
        {
            if (_tracked[index].Tracked && _tracked[index].Key.Equals(key))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>One retained character row: identity, last known good snapshot, and degradation mark.</summary>
    private struct TrackedCharacter
    {
        public EntityKey Key;
        public EntityHandle Handle;
        public CharacterSnapshot Snapshot;
        public long LastSavedTick;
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

        /// <summary>The quest log is missing.</summary>
        QuestLog = 128,
    }
}
