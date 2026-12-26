using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Death;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Trade;
using CryBits.Contracts.Events;

namespace CryBits.Simulation.Buffers;

/// <summary>
/// The whole-tick accumulator of the event facts a zone emitted in every phase of one tick.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="EventBuffer"/> is phase-staged: a fact becomes readable for one phase only and is dropped when
/// the following phase begins. A host that needs the tick's complete fact set — the server fan-out, a
/// diagnostic dump, a replay recorder — cannot read it from the event buffer after
/// <c>SystemGraph.Execute</c> returns, because only the last completed phase's generation is still there.
/// This type is the seam that fixes that: attach it as the phase sink of
/// <see cref="BuffersPhaseBoundary"/> and it appends each closed generation into a per-tick, typed batch.
/// </para>
/// <para>
/// <b>Order.</b> Insertion order is preserved per type across phases: facts of one type appear exactly in
/// the order the systems emitted them, whichever phase emitted them. Types are never interleaved into one
/// stream, because a consumer dispatches per type anyway and a merged stream would need a boxing
/// allocation per fact.
/// </para>
/// <para>
/// <b>Bounds.</b> Each type has a fixed capacity, so a runaway producer degrades into a counted drop instead
/// of unbounded memory. <see cref="DroppedCount"/> is the diagnostic: a non-zero value means the batch could
/// not carry every fact of the tick and the operator has to widen the capacity or find the loop that emits.
/// </para>
/// <para>
/// <b>Lifetime.</b> The accumulator belongs to one zone and one tick. <see cref="BuffersPhaseBoundary"/>
/// calls <see cref="Reset"/> when the tick begins and again on the abort path, so a consumer that reads the
/// batch after the graph returned observes exactly the facts of the tick that just completed. The type holds
/// no static state, performs no reflection, uses no LINQ, and allocates nothing per fact once its lists are
/// warm.
/// </para>
/// <para>
/// <b>Only facts with a consumer.</b> The batch carries the events the replication layer can frame:
/// chat, command rejections, damage, death, respawn, experience, level-up, item use/equip/unequip/drop/pickup, shop
/// open/close/purchase/sale, dialogue shown/closed, trade committed and trade updated. It deliberately carries neither the
/// snapshot-sourced facts (movement, warp, spawn, despawn)
/// nor party changes and rosters:
/// </para>
/// <list type="bullet">
/// <item><description>
/// A client derives the snapshot-sourced facts from the replica stream (ADR-044), so accumulating them here
/// would let the client publish the same transition twice — once from the snapshot and once from an event.
/// </description></item>
/// <item><description>
/// A party change is a keyed registry fact, not an in-zone event: the coordinator drains
/// <c>PartyRegistry.PendingChanges</c> after the global phase and emits the per-member <c>PartyChanged</c>
/// and <c>PartyRoster</c> facts there, outside this whole-tick batch.
/// </description></item>
/// </list>
/// </remarks>
public sealed class TickEventAccumulator : IPhaseEventSink
{
    /// <summary>The default per-type capacity of one tick's batch.</summary>
    /// <remarks>
    /// A zone rarely emits more than a handful of facts of one type per tick: one damage or death fact per
    /// resolved attack, one chat line per accepted message. The bound exists to make a pathological producer
    /// visible instead of letting it grow the tick's memory without limit.
    /// </remarks>
    public const int DefaultCapacity = 1024;

    private readonly TypedStoreSet _facts = new();
    private readonly List<Action<EventBuffer>> _extraCaptures = [];
    private readonly int _capacity;
    private int _dropped;
    private int _lastCapturedPhase = -1;

    /// <summary>Creates an empty accumulator.</summary>
    /// <param name="capacityPerType">
    /// The maximum number of facts of one type the batch retains per tick, or
    /// <see cref="DefaultCapacity"/> when omitted.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacityPerType"/> is not positive.</exception>
    public TickEventAccumulator(int capacityPerType = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacityPerType);

        _capacity = capacityPerType;
    }

    /// <summary>The number of facts the batch currently retains, across every type.</summary>
    public int Count => _facts.Count;

    /// <summary>The number of facts the per-type capacity refused since the last reset.</summary>
    /// <remarks>
    /// A dropped fact is a lost client-visible event, not a simulation error: the authoritative state still
    /// changed and the next snapshot carries it. The count exists so the condition is observable instead of
    /// silent.
    /// </remarks>
    public int DroppedCount => _dropped;

    /// <summary>The per-type capacity of the batch.</summary>
    public int CapacityPerType => _capacity;

    /// <summary>The event buffer phase the batch captured last, or <c>-1</c> when it captured nothing.</summary>
    /// <remarks>
    /// The boundary captures a generation exactly once. A repeated capture of the same phase is ignored
    /// instead of duplicating every fact, which keeps a host that calls a boundary twice from doubling the
    /// batch of one tick.
    /// </remarks>
    public int LastCapturedPhase => _lastCapturedPhase;

    /// <summary>Appends the generation the boundary just closed.</summary>
    /// <param name="events">The event buffer of the phase that completed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="events"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Called by <see cref="BuffersPhaseBoundary"/> right after <see cref="EventBuffer.EndPhase"/>, while the
    /// phase's generation is still the readable one. The method reads each known event type once and appends
    /// it; reading the buffer never clears it, so the boundary's own phase protocol is untouched.
    /// A buffer that has not begun a phase reports <see cref="EventBuffer.Phase"/> <c>-1</c>; there is no
    /// closed generation to capture then, so the call appends nothing and does not move
    /// <see cref="LastCapturedPhase"/> off <c>-1</c>.
    /// </remarks>
    public void Capture(EventBuffer events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var phase = events.Phase;
        if (phase < 0 || phase == _lastCapturedPhase)
        {
            return;
        }

        _lastCapturedPhase = phase;

        Append(events.Read<ChatMessageEvent>());
        Append(events.Read<CommandRejectedEvent>());
        Append(events.Read<DamageDealtEvent>());
        Append(events.Read<EntityDiedEvent>());
        Append(events.Read<EntityRespawnedEvent>());
        Append(events.Read<ExperienceAwardedEvent>());
        Append(events.Read<LevelUpEvent>());
        Append(events.Read<ItemUsedEvent>());
        Append(events.Read<ItemEquippedEvent>());
        Append(events.Read<ItemUnequippedEvent>());
        Append(events.Read<ItemDroppedEvent>());
        Append(events.Read<ItemPickedUpEvent>());
        Append(events.Read<ShopOpenedEvent>());
        Append(events.Read<ShopClosedEvent>());
        Append(events.Read<ShopPurchaseEvent>());
        Append(events.Read<ShopSaleEvent>());
        Append(events.Read<DialogueShownEvent>());
        Append(events.Read<DialogueClosedEvent>());
        Append(events.Read<EventCueEvent>());
        Append(events.Read<VisualCueEvent>());
        Append(events.Read<TradeCommittedEvent>());
        Append(events.Read<TradeUpdatedEvent>());

        for (var index = 0; index < _extraCaptures.Count; index++)
        {
            _extraCaptures[index](events);
        }
    }

    /// <summary>
    /// Adds one event type to capture in addition to the engine's own facts. The server registers the
    /// module events of the game's <c>GameModel</c> here so they survive the phase generation swap.
    /// </summary>
    /// <typeparam name="T">The event struct type, including <c>ToPlayer&lt;T&gt;</c> and <c>ToZone&lt;T&gt;</c>.</typeparam>
    public void Register<T>()
        where T : struct => _extraCaptures.Add(events => Append(events.Read<T>()));

    /// <summary>Reads the retained facts of one type, in emission order.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <returns>
    /// A span over the retained facts of that type, empty when the tick emitted none. The span is valid until
    /// the next capture or <see cref="Reset"/>.
    /// </returns>
    public ReadOnlySpan<T> Read<T>()
        where T : struct => _facts.Span<T>();

    /// <summary>Discards every retained fact and the drop count.</summary>
    /// <remarks>
    /// The boundary calls this when a tick begins and on the abort path, so a completed tick is read exactly
    /// once and an aborted tick leaves nothing behind.
    /// </remarks>
    public void Reset()
    {
        _facts.ClearValues();
        _dropped = 0;
        _lastCapturedPhase = -1;
    }

    /// <summary>Appends one type's closed generation up to the per-type capacity.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <param name="events">The facts the phase emitted.</param>
    private void Append<T>(ReadOnlySpan<T> events)
        where T : struct
    {
        if (events.IsEmpty)
        {
            return;
        }

        var room = _capacity - _facts.CountOf<T>();
        var accepted = room <= 0 ? 0 : room < events.Length ? room : events.Length;

        for (var index = 0; index < accepted; index++)
        {
            _facts.Add(events[index]);
        }

        _dropped += events.Length - accepted;
    }
}
