using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.State;

namespace CryBits.Gameplay.Server.Saving;

/// <summary>
/// What one character saves at one tick: who and where it is, the goods it holds, and one section per saved
/// component.
/// </summary>
/// <remarks>
/// Goods stay typed because trades, item history and repairs edit them. Everything else is a section the
/// component wrote itself, so the save route names no other feature.
/// </remarks>
public readonly struct CharacterSave
{
    /// <summary>Creates the save of one character.</summary>
    /// <param name="key">The durable identity of the character.</param>
    /// <param name="handle">The zone-local handle, for diagnostics only; never persisted.</param>
    /// <param name="zone">The zone the character is in.</param>
    /// <param name="tick">The tick it was taken at.</param>
    /// <param name="contentRevision">The content revision the entity was simulated against.</param>
    /// <param name="position">The authoritative placement.</param>
    /// <param name="profile">The name and class.</param>
    /// <param name="level">The level, a copy of what the progression section holds.</param>
    /// <param name="inventory">The inventory slots.</param>
    /// <param name="equipment">The worn equipment.</param>
    /// <param name="sections">The saved sections, in component number order.</param>
    /// <param name="customEquipment">
    /// Every content-defined equipment slot by key, with an empty item when nothing is worn.
    /// </param>
    public CharacterSave(
        EntityKey key,
        EntityHandle handle,
        ZoneId zone,
        Tick tick,
        ContentRevision contentRevision,
        Position position,
        PlayerProfile profile,
        int level,
        InventoryState inventory,
        EquipmentState equipment,
        ImmutableArray<ModuleSaveSection> sections = default,
        ImmutableArray<EquipmentSaveSlot> customEquipment = default
    )
    {
        Key = key;
        Handle = handle;
        Zone = zone;
        Tick = tick;
        ContentRevision = contentRevision;
        Position = position;
        Profile = profile;
        Level = level;
        Inventory = inventory;
        Equipment = equipment;
        Sections = sections.IsDefault ? [] : sections;
        CustomEquipment = customEquipment.IsDefault ? [] : customEquipment;
    }

    /// <summary>Gets the durable identity of the character.</summary>
    public EntityKey Key { get; }

    /// <summary>Gets the zone-local handle. Diagnostic only; never persist it.</summary>
    public EntityHandle Handle { get; }

    /// <summary>Gets the zone the character is in.</summary>
    public ZoneId Zone { get; }

    /// <summary>Gets the tick the save was taken at.</summary>
    public Tick Tick { get; }

    /// <summary>Gets the content revision the entity was simulated against.</summary>
    public ContentRevision ContentRevision { get; }

    /// <summary>Gets the authoritative placement.</summary>
    public Position Position { get; }

    /// <summary>Gets the name and class of the character.</summary>
    public PlayerProfile Profile { get; }

    /// <summary>Gets the level.</summary>
    public int Level { get; }

    /// <summary>Gets the inventory slots.</summary>
    public InventoryState Inventory { get; }

    /// <summary>Gets the worn equipment.</summary>
    public EquipmentState Equipment { get; }

    /// <summary>Gets the saved sections, in component number order.</summary>
    public ImmutableArray<ModuleSaveSection> Sections { get; }

    /// <summary>Gets every content-defined equipment slot; an empty item means nothing is worn.</summary>
    public ImmutableArray<EquipmentSaveSlot> CustomEquipment { get; }

    /// <summary>Whether two saves hold the same character, wherever it stands and whenever it was taken.</summary>
    /// <param name="other">The save to compare with.</param>
    /// <returns><see langword="true"/> when nothing but the position and the tick can differ.</returns>
    public bool SameExceptPosition(in CharacterSave other) =>
        other.ContentRevision.Equals(ContentRevision)
        && other.Profile.Equals(Profile)
        && other.Level == Level
        && other.Inventory.Equals(Inventory)
        && other.Equipment.Equals(Equipment)
        && other.Sections.AsSpan().SequenceEqual(Sections.AsSpan(), EqualityComparer<ModuleSaveSection>.Default)
        && other
            .CustomEquipment.AsSpan()
            .SequenceEqual(CustomEquipment.AsSpan(), EqualityComparer<EquipmentSaveSlot>.Default);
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
public interface ICharacterSaveSink
{
    /// <summary>Attempts to enqueue one immutable character snapshot for durable delivery.</summary>
    /// <param name="snapshot">The snapshot to enqueue. It is copied, never retained by reference.</param>
    /// <returns><see langword="true"/> when the bounded queue accepted the snapshot.</returns>
    bool TryEnqueue(in CharacterSave snapshot);
}

/// <summary>
/// A character snapshot sink that may refuse a snapshot after <see cref="ICharacterSaveSink.TryEnqueue"/>
/// already returned <see langword="true"/>.
/// </summary>
/// <remarks>
/// <para>
/// The server stages a zone's snapshots until its tick commits (ADR-069). The staged enqueue therefore
/// returns <see langword="true"/> before the sink knows whether the commit will be accepted, and the commit
/// can still be refused by queue capacity or a sealed boundary. A sink that implements this interface
/// reports each refused character here, scoped to the zone whose commit refused it, so that zone's
/// <see cref="CharacterSaveSystem"/> can validate the entity is still the same live character, mark
/// the row degraded, count the rejection, report it through the diagnostics port, and retry on the next
/// tick exactly as it does for an immediate refusal.
/// </para>
/// <para>
/// Implementations run on the authoritative tick thread and must not block.
/// </para>
/// </remarks>
public interface ICharacterSaveRefusalSource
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
public interface ICharacterSaveDiagnostics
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
    void SaveRejected(EntityKey key, EntityHandle handle, ZoneId zone);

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
public readonly record struct CharacterSaveOptions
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
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public CharacterSaveOptions(
        int saveCadenceTicks = DefaultSaveCadenceTicks,
        int trackedPlayerCapacity = DefaultTrackedPlayerCapacity
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(saveCadenceTicks);

        if (trackedPlayerCapacity is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(
                nameof(trackedPlayerCapacity),
                trackedPlayerCapacity,
                "The tracked player capacity must be between 1 and 4096 entity slots."
            );
        }

        SaveCadenceTicks = saveCadenceTicks;
        TrackedPlayerCapacity = trackedPlayerCapacity;
    }

    /// <summary>Gets the default options: one-tick cadence, 256 tracked entity slots.</summary>
    public static CharacterSaveOptions Default { get; } = new(DefaultSaveCadenceTicks, DefaultTrackedPlayerCapacity);

    /// <summary>Gets the maximum age in ticks of an unchanged save.</summary>
    public int SaveCadenceTicks { get; }

    /// <summary>Gets the number of entity slots whose last known good snapshot is retained.</summary>
    public int TrackedPlayerCapacity { get; }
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
/// <see cref="VitalPools"/>, <see cref="ProgressionState"/>, <see cref="InventoryState"/>,
/// <see cref="EquipmentState"/>, <see cref="HotbarState"/>, and <see cref="QuestLog"/>. A missing required
/// component is an
/// invariant violation, not a reason to skip a save: the system reports it through
/// <see cref="ICharacterSaveDiagnostics"/> and its own counters, keeps the last known good snapshot of
/// that character, marks the session degraded, and enqueues nothing for it. The next healthy tick clears the
/// degraded mark and enqueues again. <see cref="ZoneTransfer"/> is optional because a player normally has no
/// pending transfer; its absence means "no transfer pending", the same state a default component carries.
/// </para>
/// <para>
/// A healthy character is saved when its state changed since the last successful enqueue, when it was
/// degraded, or when <see cref="CharacterSaveOptions.SaveCadenceTicks"/> elapsed. An unchanged character
/// is not re-enqueued every tick, which is what keeps the durable volume bounded for W7-H.
/// </para>
/// <para>
/// Last known good state is indexed by <see cref="EntityHandle.Index"/>, not by durable identity, so the
/// table is bounded and a slot reuse overwrites its own row. Rows whose entity is no longer alive are
/// evicted at the end of every tick, so a zone cannot leak tracking rows as players leave. A handle index
/// beyond the configured capacity is reported through <see cref="ICharacterSaveDiagnostics"/> and still
/// enqueues the snapshot; it only loses the degraded-retry bookkeeping for that slot.
/// </para>
/// <para>
/// The system is deterministic and allocation-free on the healthy path: it iterates the ascending entity
/// slots of the query, copies component values into one value type, and enqueues through a port. It reads
/// no wall clock, uses no random stream, and keeps no authoritative state in a field. Only the diagnostic
/// message of an invariant violation formats a string, and only when a trace listener is attached.
/// <para>
/// A sink that implements <see cref="ICharacterSaveRefusalSource"/> can report a snapshot refused after
/// a staged enqueue already returned <see langword="true"/>. The system drains only the reports recorded for
/// its own zone at the start of its next run; each refusal is validated against the world so a stale,
/// destroyed, or reused entity slot cannot mark a live character degraded. A valid refused character's row
/// is marked degraded, the rejection is counted and reported through
/// <see cref="ICharacterSaveDiagnostics.SaveRejected"/>, and the same run retries the save.
/// </para>
/// </para>
/// </remarks>
[System(
    Name = "rpg.character_save",
    Phase = SystemPhase.Persistence,
    Reads = [
        typeof(Position),
        typeof(PlayerProfile),
        typeof(Appearance),
        typeof(VitalPools),
        typeof(CustomVitals),
        typeof(ProgressionState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(HotbarState),
        typeof(QuestLog),
        typeof(ActiveStatuses),
    ],
    Writes = [],
    Cadence = 1
)]
public sealed class CharacterSaveSystem : ISystem
{
    private readonly ICharacterSaveSink _sink;
    private readonly ICharacterSaveDiagnostics? _diagnostics;
    private readonly IReadOnlyList<ICharacterSaveState> _characterStates;
    private readonly TrackedCharacter[] _tracked;

    // Scratch for the lists of one character, so a list that did not change costs no allocation.
    private readonly List<ModuleSaveSection> _sections = [];
    private readonly List<EquipmentSaveSlot> _customEquipment = [];

    /// <summary>Initializes the snapshot system.</summary>
    /// <param name="sink">The sink that receives the snapshots.</param>
    /// <param name="options">
    /// The extraction options, or <see langword="null"/> for <see cref="CharacterSaveOptions.Default"/>.
    /// </param>
    /// <param name="diagnostics">
    /// The diagnostics port, or <see langword="null"/> when the host only reads the system counters.
    /// </param>
    /// <param name="variables">
    /// The variable store whose character variables are captured into the <c>rpg.variables</c> save section,
    /// or <see langword="null"/> when variables are unused or supplied through <paramref name="characterStates"/>.
    /// </param>
    /// <param name="characterStates">
    /// Every per-character saved state store whose section is captured alongside the entity's saved components.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="sink"/> is <see langword="null"/>.</exception>
    public CharacterSaveSystem(
        ICharacterSaveSink sink,
        CharacterSaveOptions? options = null,
        ICharacterSaveDiagnostics? diagnostics = null,
        VariableStore? variables = null,
        IReadOnlyList<ICharacterSaveState>? characterStates = null
    )
    {
        ArgumentNullException.ThrowIfNull(sink);

        var resolved = Normalize(options ?? CharacterSaveOptions.Default);

        _sink = sink;
        Options = resolved;
        _diagnostics = diagnostics;
        _characterStates = characterStates ?? (variables is not null ? [variables] : []);
        _tracked = new TrackedCharacter[resolved.TrackedPlayerCapacity];
    }

    /// <summary>Gets the extraction options.</summary>
    public CharacterSaveOptions Options { get; }

    /// <summary>Replaces the zero values of a <c>default</c> options value with the documented defaults.</summary>
    private static CharacterSaveOptions Normalize(CharacterSaveOptions options)
    {
        var cadence =
            options.SaveCadenceTicks > 0 ? options.SaveCadenceTicks : CharacterSaveOptions.DefaultSaveCadenceTicks;
        var capacity = options.TrackedPlayerCapacity is >= 1 and <= 4096
            ? options.TrackedPlayerCapacity
            : CharacterSaveOptions.DefaultTrackedPlayerCapacity;

        return new CharacterSaveOptions(cadence, capacity);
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
    public int InvariantViolationCount { get; private set; }

    /// <summary>Gets the number of snapshots the sink rejected, which are retried on a later tick.</summary>
    public int RejectedSaveCount { get; private set; }

    /// <summary>Gets the number of entity slots beyond the configured tracking capacity.</summary>
    public int TrackingExhaustedCount { get; private set; }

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
    public bool TryGetLastKnownGood(EntityKey key, out CharacterSave snapshot)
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
            if (missing == 0)
            {
                missing = InvalidValues(world, handle);
            }

            if (missing != 0)
            {
                InvariantViolationCount++;
                ReportMissing(world, key, handle, zone, missing);
                MarkDegraded(handle, key, zone);
                continue;
            }

            var snapshot = Build(context, world, handle, key, zone, LastSaved(handle, key));
            Save(snapshot, handle, key, zone, tick);
        }

        EvictOrphans(world);
    }

    private CharacterSave LastSaved(EntityHandle handle, EntityKey key) =>
        handle.Index < (uint)_tracked.Length
        && _tracked[(int)handle.Index] is { HasSnapshot: true } row
        && row.Key.Equals(key)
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
        if (_sink is not ICharacterSaveRefusalSource refusals)
        {
            return;
        }

        while (refusals.TryTakeRefusal(zone, out var key, out var handle))
        {
            RejectedSaveCount++;
            _diagnostics?.SaveRejected(key, handle, zone);

            if (
                handle.Index >= (uint)_tracked.Length
                || !world.Entities.IsAlive(handle)
                || !world.Entities.Key(handle).Equals(key)
            )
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
    private void Save(in CharacterSave snapshot, EntityHandle handle, EntityKey key, ZoneId zone, long tick)
    {
        if (handle.Index >= (uint)_tracked.Length)
        {
            TrackingExhaustedCount++;
            _diagnostics?.TrackingExhausted(key, handle, zone);
            Enqueue(snapshot, handle, key, zone);
            return;
        }

        ref var row = ref _tracked[(int)handle.Index];
        var dirty = !row.HasSnapshot || HasChanged(row.Snapshot, snapshot);
        var due = row.LastSavedTick < 0 || tick - row.LastSavedTick >= Options.SaveCadenceTicks;

        row.Key = key;
        row.Handle = handle;
        row.Tracked = true;

        if (!row.Degraded && !dirty && !due)
        {
            return;
        }

        if (!_sink.TryEnqueue(snapshot))
        {
            RejectedSaveCount++;
            row.Degraded = true;
            _diagnostics?.SaveRejected(key, handle, zone);
            return;
        }

        row.Snapshot = snapshot;
        row.HasSnapshot = true;
        row.Degraded = false;
        row.LastSavedTick = tick;
    }

    /// <summary>Attempts to enqueue a snapshot that has no tracking row.</summary>
    private void Enqueue(in CharacterSave snapshot, EntityHandle handle, EntityKey key, ZoneId zone)
    {
        if (!_sink.TryEnqueue(snapshot))
        {
            RejectedSaveCount++;
            _diagnostics?.SaveRejected(key, handle, zone);
        }
    }

    /// <summary>Marks a character degraded without dropping its last known good snapshot.</summary>
    private void MarkDegraded(EntityHandle handle, EntityKey key, ZoneId zone)
    {
        if (handle.Index >= (uint)_tracked.Length)
        {
            TrackingExhaustedCount++;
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
    private static bool HasChanged(in CharacterSave previous, in CharacterSave current) =>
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

        if (!world.Has<VitalPools>(handle))
        {
            missing |= RequiredComponents.Vitals;
        }

        if (!world.Has<ProgressionState>(handle))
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

    /// <summary>Values a save could not be loaded from again; the last good save is kept instead.</summary>
    private static RequiredComponents InvalidValues(World world, EntityHandle handle)
    {
        var invalid = RequiredComponents.None;
        var vitals = world.Read<VitalPools>(handle);
        if (
            vitals.MaxHp < 0
            || vitals.MaxMp < 0
            || vitals.Hp < 0
            || vitals.Hp > vitals.MaxHp
            || vitals.Mp < 0
            || vitals.Mp > vitals.MaxMp
        )
        {
            invalid |= RequiredComponents.Vitals;
        }

        var progression = world.Read<ProgressionState>(handle);
        if (progression.Level < 1 || progression.Experience < 0 || progression.StatPoints < 0)
        {
            invalid |= RequiredComponents.Progression;
        }

        return invalid;
    }

    /// <summary>Builds the save of one player.</summary>
    private CharacterSave Build(
        in SystemContext context,
        World world,
        EntityHandle handle,
        EntityKey key,
        ZoneId zone,
        in CharacterSave previous
    )
    {
        _sections.Clear();
        var scope = new SaveScope(context.Content, context.Tick.Tick);
        world.Components.CaptureSaved(world, handle, in scope, _sections);
        for (var index = 0; index < _characterStates.Count; index++)
        {
            if (_characterStates[index].CaptureCharacterSection(key) is { } section)
            {
                _sections.Add(section);
            }
        }

        var equipment = world.Read<EquipmentState>(handle);
        return new CharacterSave(
            key,
            handle,
            zone,
            context.Tick.Tick,
            context.Content.Revision,
            world.Read<Position>(handle),
            world.Read<PlayerProfile>(handle),
            world.Read<ProgressionState>(handle).Level,
            world.Read<InventoryState>(handle),
            equipment,
            Keep(previous.Sections, _sections),
            CaptureCustomEquipment(context.Content, equipment, previous.CustomEquipment)
        );
    }

    /// <summary>Captures every content-defined equipment slot, worn or empty, by its stable key.</summary>
    private ImmutableArray<EquipmentSaveSlot> CaptureCustomEquipment(
        ContentSnapshot content,
        in EquipmentState equipment,
        ImmutableArray<EquipmentSaveSlot> previous
    )
    {
        var definitions = content.Definitions;
        var count = EquipmentSlotCatalog.CustomSlotCount(definitions);
        if (count == 0)
        {
            return [];
        }

        _customEquipment.Clear();
        for (var customIndex = 0; customIndex < count; customIndex++)
        {
            var absolute = EquipmentSlotCatalog.BuiltInCapacity + customIndex;
            if (absolute >= EquipmentState.Capacity)
            {
                break;
            }

            if (
                !EquipmentSlotCatalog.TryGet(definitions, customIndex, out var definition, out var copy)
                || definition is null
            )
            {
                continue;
            }

            // An empty slot is listed too: the save must tell "nothing worn" from "slot no longer defined".
            _customEquipment.Add(new EquipmentSaveSlot(definition.Key, copy, equipment.Get(absolute).Item));
        }

        return Keep(previous, _customEquipment);
    }

    /// <summary>Reports every missing required component through the diagnostics port and the trace channel.</summary>
    private void ReportMissing(World world, EntityKey key, EntityHandle handle, ZoneId zone, RequiredComponents missing)
    {
        if ((missing & RequiredComponents.Position) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, ComponentId.Position);
        }

        if ((missing & RequiredComponents.Appearance) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<Appearance>().Id);
        }

        if ((missing & RequiredComponents.Vitals) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<VitalPools>().Id);
        }

        if ((missing & RequiredComponents.Progression) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<ProgressionState>().Id);
        }

        if ((missing & RequiredComponents.Inventory) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<InventoryState>().Id);
        }

        if ((missing & RequiredComponents.Equipment) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<EquipmentState>().Id);
        }

        if ((missing & RequiredComponents.Hotbar) != 0)
        {
            _diagnostics?.MissingRequiredComponent(key, handle, zone, world.Components.Get<HotbarState>().Id);
        }

        if (Trace.Listeners.Count == 0)
        {
            return;
        }

        Trace.TraceError(
            FormattableString.Invariant(
                $"CharacterSaveSystem: player {handle} in zone {zone} is missing required component(s) {missing}; the last known good snapshot is retained and the session is marked degraded."
            )
        );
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
        public CharacterSave Snapshot;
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
    }
}
