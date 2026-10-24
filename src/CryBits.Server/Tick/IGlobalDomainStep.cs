using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Server.Ticking;

/// <summary>
/// The immutable facts one global-domain step needs.
/// </summary>
/// <param name="Tick">The tick being simulated.</param>
/// <param name="ContentRevision">The content revision the tick runs against.</param>
/// <param name="ZoneCount">The number of zones that completed their graph for this tick.</param>
public readonly record struct GlobalDomainContext(
    Tick Tick,
    ContentRevision ContentRevision,
    int ZoneCount);

/// <summary>
/// The cross-zone domain phase the tick driver runs between zone simulation and persistence.
/// </summary>
/// <remarks>
/// <para>
/// ADR-033 keeps the per-zone graph zone-bound and puts the real cross-zone aggregates in a coordinator
/// that runs once per tick, after every zone finished and before replication and persistence. This seam
/// is that step: party and trade membership, presence, and cross-zone handoff work belong to it, and it
/// never runs inside a zone graph.
/// </para>
/// <para>
/// The type is delivered here so the ordered tick sequence is complete and testable. A host binds the
/// real aggregate when the coordinator lands; <see cref="NoGlobalDomainStep"/> is the explicit no-op for a
/// server that has not registered one.
/// </para>
/// <para>
/// The step runs on the tick thread and must be deterministic: integer-only, no wall clock, no unseeded
/// randomness, no block on I/O.
/// </para>
/// </remarks>
public interface IGlobalDomainStep
{
    /// <summary>Runs the global-domain phase of one tick.</summary>
    /// <param name="context">The immutable tick facts.</param>
    void Execute(in GlobalDomainContext context);
}

/// <summary>
/// The explicit "no cross-zone domain yet" step.
/// </summary>
/// <remarks>
/// It does nothing and is not a silent default: a host that wants party and trade work binds a real step,
/// and a test records that this one was invoked so the tick ordering is still asserted.
/// </remarks>
public sealed class NoGlobalDomainStep : IGlobalDomainStep
{
    /// <summary>The shared instance.</summary>
    public static NoGlobalDomainStep Instance { get; } = new();

    /// <inheritdoc />
    public void Execute(in GlobalDomainContext context)
    {
    }
}
