namespace CryBits.Simulation.Buffers;

/// <summary>
/// A typed, phase-staged queue of simulation events.
/// </summary>
/// <remarks>
/// <para>
/// Events are facts. They are emitted while a phase runs and become readable only in the next phase, so a
/// system never observes an event another system of the same phase happened to emit first. The buffer
/// holds exactly two generations: the current one is readable, the next one is the write target.
/// </para>
/// <para>
/// <see cref="BeginPhase"/> opens a phase and prepares a clean write generation; <see cref="EndPhase"/>
/// swaps the generations so the events of the phase that just ran become readable. Nothing is reordered
/// per type: emission order inside a type is preserved by the typed lists, and the swap moves whole
/// generations, so no event is lost. The generation that was readable before the swap is cleared when the
/// following phase begins.
/// </para>
/// <para>
/// The buffer is owned by the scheduler boundary. A system emits through <see cref="Emit{T}"/> and reads
/// through <see cref="Read{T}"/>; it never opens or closes a phase itself. Same-phase visibility is not
/// implicit and is not provided here.
/// </para>
/// <para>
/// The phase boundary is success-path only: when a system throws, <see cref="EndPhase"/> is skipped. The
/// host must then call <see cref="Reset"/> before the next tick, so an unswapped generation cannot leak
/// its events into a later phase.
/// </para>
/// </remarks>
public sealed class EventBuffer
{
    private const int NoPhase = -1;

    private TypedStoreSet _current = new();
    private TypedStoreSet _next = new();

    /// <summary>
    /// The phase currently open: the phase whose generation is being written. It is <c>-1</c> before the
    /// first <see cref="BeginPhase"/> and after <see cref="Clear"/> or <see cref="Reset"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Read{T}"/> never returns the generation of this phase: it returns the generation that
    /// was closed by the previous <see cref="EndPhase"/>, which belongs to the previous phase. The value
    /// increases by one for every <see cref="BeginPhase"/> call across the lifetime of the buffer; it is a
    /// phase counter, not a tick number, so a successful tick runs the same fixed phases again and the
    /// counter keeps increasing.
    /// </remarks>
    public int Phase { get; private set; } = NoPhase;

    /// <summary>
    /// The number of events staged for the phase that is open, meaningful only between
    /// <see cref="BeginPhase"/> and <see cref="EndPhase"/>.
    /// </summary>
    /// <remarks>
    /// The value is the count of the write generation. Outside an open phase it describes a generation
    /// that has not been swapped yet, so a host uses it to assert the abort contract rather than to drive
    /// behavior.
    /// </remarks>
    public int PendingCount => _next.Count;

    /// <summary>Stages an event for the next phase.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <param name="evt">The event to stage. It is copied, never captured.</param>
    public void Emit<T>(in T evt)
        where T : struct => _next.Add(in evt);

    /// <summary>Reads the events of the previous phase, in emission order.</summary>
    /// <typeparam name="T">The event struct type.</typeparam>
    /// <returns>
    /// A span over the readable events of that type, which are the events the last completed phase emitted,
    /// or an empty span when that generation holds none. The span is valid until <see cref="BeginPhase"/> or
    /// <see cref="EndPhase"/> swaps the generations.
    /// </returns>
    public ReadOnlySpan<T> Read<T>()
        where T : struct => _current.Span<T>();

    /// <summary>Opens a phase and prepares an empty write generation.</summary>
    /// <remarks>
    /// The generation left behind by the previous <see cref="EndPhase"/> is cleared here, once the new
    /// phase has begun, so the events a phase already made readable are never dropped by the swap itself.
    /// The write generation must be empty in the valid path; a non-empty one means the previous phase was
    /// abandoned and the host should have called <see cref="Reset"/>.
    /// </remarks>
    public void BeginPhase()
    {
        Phase++;
        _next.ClearValues();
    }

    /// <summary>Closes the phase and makes the events it emitted readable.</summary>
    /// <remarks>
    /// The swap is a reference exchange: the generation that was written becomes the readable one, and the
    /// generation that was readable becomes the write target and is cleared by the next
    /// <see cref="BeginPhase"/>.
    /// </remarks>
    public void EndPhase() => (_current, _next) = (_next, _current);

    /// <summary>Removes every event from both generations and returns to the initial phase state.</summary>
    public void Clear()
    {
        _current.ClearValues();
        _next.ClearValues();
        Phase = NoPhase;
    }

    /// <summary>Discards both generations after an aborted phase and returns to the initial phase state.</summary>
    /// <remarks>
    /// <para>
    /// The scheduler boundary is success-path only: when a system throws, the phase is never completed, so
    /// the events it emitted stay in the write generation and the previous phase's events stay readable.
    /// This method drops both, and rewinds the phase counter, so the next tick begins from a clean state
    /// instead of inheriting facts from a tick that was aborted.
    /// </para>
    /// <para>
    /// Reset is not a substitute for <see cref="EndPhase"/>: calling it after a completed phase loses that
    /// phase's events, which is exactly the intent on the abort path.
    /// </para>
    /// </remarks>
    public void Reset() => Clear();
}
