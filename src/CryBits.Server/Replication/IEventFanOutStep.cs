using CryBits.Core.Time;
using CryBits.Simulation.Game;

namespace CryBits.Server.Replication;

/// <summary>
/// The ordered event fan-out of the tick.
/// </summary>
/// <remarks>
/// <para>
/// The simulation emits facts into a phase-staged event buffer, so a tick's facts are only complete once the
/// graph returned. This seam runs after a zone committed its tick and after its replication pass (which
/// refreshes the observer alias tables), and before the global domain and the persistence pump: the facts of
/// a tick are delivered in the same tick that produced them, and never after the snapshots that supersede
/// them.
/// </para>
/// <para>
/// It is a separate step from replication on purpose. A snapshot failure is an encoder fault that strands a
/// client's baseline; an event failure is one framing attempt that the next fact does not depend on. Keeping
/// them apart keeps each fault in its own classification.
/// </para>
/// </remarks>
public interface IEventFanOutStep
{
    /// <summary>Delivers a committed zone's tick facts to its observers.</summary>
    /// <param name="plan">The zone plan that carries the tick's event batch.</param>
    /// <param name="tick">The tick the facts belong to.</param>
    /// <returns>What the fan-out did.</returns>
    EventFanOutResult FanOut(ZoneTickPlan plan, Tick tick);
}

/// <summary>
/// The explicit "this host fans no events out" step.
/// </summary>
/// <remarks>
/// A host that composes no replication binds this step. The tick then runs ingress, zones, the global domain,
/// persistence, and the state hash without draining any event batch; a zone plan built without a batch
/// behaves the same way.
/// </remarks>
public sealed class NoEventFanOutStep : IEventFanOutStep
{
    /// <summary>The shared instance.</summary>
    public static NoEventFanOutStep Instance { get; } = new();

    /// <inheritdoc />
    public EventFanOutResult FanOut(ZoneTickPlan plan, Tick tick) => default;
}
