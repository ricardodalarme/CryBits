using CryBits.Core.Time;
using CryBits.Simulation.Game;

namespace CryBits.Server.Ticking;

/// <summary>
/// What one zone's event fan-out did.
/// </summary>
/// <param name="Consumed">The facts the fan-out drained from the zone's whole-tick batch.</param>
/// <param name="Dropped">The facts the batch's per-type capacity refused before the fan-out saw them.</param>
/// <param name="Faulted">Whether at least one observer's emission threw.</param>
/// <remarks>
/// The result is diagnostic data. A fault is reported, not thrown: the zone already committed its tick and
/// the other observers of the zone must still receive their facts, so one broken outbound lane cannot abort
/// the tick or starve its peers.
/// </remarks>
public readonly record struct EventFanOutResult(int Consumed, int Dropped, bool Faulted)
{
    /// <summary>Whether the fan-out had any work at all.</summary>
    public bool HasWork => Consumed != 0;
}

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
