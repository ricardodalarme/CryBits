namespace CryBits.Simulation.Buffers;

/// <summary>
/// The seam a phase boundary notifies after it closes an event generation.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="EventBuffer"/> keeps exactly two generations, so after a phase completes only that phase's
/// events are readable, and the next <see cref="EventBuffer.BeginPhase"/> clears them. A host that needs
/// every fact of a whole tick (server fan-out, diagnostics, replay) therefore has to capture each closed
/// generation before the following phase begins. This interface is that capture point.
/// </para>
/// <para>
/// The boundary calls <see cref="Capture"/> exactly once per completed phase, on the tick thread,
/// immediately after <see cref="EventBuffer.EndPhase"/>. It calls <see cref="Reset"/> on the abort path, so
/// a tick that never completed cannot leave facts behind for a later tick.
/// </para>
/// <para>
/// The sink must not allocate per event, must not reorder events, and must not read the wall clock or draw
/// randomness. It observes only what the event buffer already holds.
/// </para>
/// </remarks>
public interface IPhaseEventSink
{
    /// <summary>Captures the generation the boundary just closed.</summary>
    /// <param name="events">The event buffer of the phase that completed.</param>
    void Capture(EventBuffer events);

    /// <summary>Discards everything captured for the current tick.</summary>
    /// <remarks>
    /// Called when a tick begins and, separately, on the abort path. Both are idempotent: clearing an empty
    /// sink costs nothing.
    /// </remarks>
    void Reset();
}
