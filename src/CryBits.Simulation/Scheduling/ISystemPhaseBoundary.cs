namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The scheduler-owned seam a graph calls between phases.
/// </summary>
/// <remarks>
/// <para>
/// A phase boundary runs no simulation work of its own; it exists so a host can perform the work that
/// belongs between phases: applying structural commands, opening and closing the event buffer of the
/// phase that just ran, and flushing the same-tick facts a later phase is allowed to observe. The graph
/// calls <see cref="OnPhaseEntering"/> immediately before the systems of a phase and
/// <see cref="OnPhaseCompleted"/> immediately after them, in the fixed phase order.
/// </para>
/// <para>
/// The boundary is optional. A graph built without one runs the systems back to back, which is only valid
/// when no phase-boundary services are attached to the zone: without a boundary, structural commands are
/// never applied and event buffers are never opened or closed.
/// </para>
/// <para>
/// The boundary is invoked on the tick thread, between phases, never while a system is running. It must
/// not reorder phases or run systems itself, and it must be deterministic: it observes no wall clock and
/// draws no unseeded randomness.
/// </para>
/// </remarks>
public interface ISystemPhaseBoundary
{
    /// <summary>Runs immediately before the systems of a phase.</summary>
    /// <param name="phase">The phase whose systems are about to run.</param>
    void OnPhaseEntering(SystemPhase phase);

    /// <summary>Runs immediately after every system of a phase has run.</summary>
    /// <param name="phase">The phase whose systems just ran.</param>
    /// <param name="context">The tick context shared by every system of the tick.</param>
    void OnPhaseCompleted(SystemPhase phase, in SystemContext context);
}
