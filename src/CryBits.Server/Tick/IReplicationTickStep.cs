using CryBits.Core.Time;
using CryBits.Simulation.Game;

namespace CryBits.Server.Ticking;

/// <summary>
/// The replication phase of the ordered tick: one zone, after its graph committed.
/// </summary>
/// <remarks>
/// <para>
/// Replication follows the documented tick sequence: it runs after a zone completed its graph and
/// committed its change frame, and before the global domain and the persistence pump. It therefore sees
/// a closed tick and can read the change table, the interest state, and the world without racing a system.
/// </para>
/// <para>
/// A zone that aborted its tick is never replicated: its half-applied changes must not be encoded. The
/// pipeline only calls this seam on the success path of one zone.
/// </para>
/// <para>
/// The step is synchronous on the tick thread. Sending a payload only queues it (the transport keeps one
/// pending snapshot per session), so the tick never blocks on a client.
/// </para>
/// </remarks>
public interface IReplicationTickStep
{
    /// <summary>Builds and queues the snapshots of one zone.</summary>
    /// <param name="plan">The zone that just committed its tick.</param>
    /// <param name="tick">The tick the zone simulated.</param>
    void Replicate(ZoneTickPlan plan, Tick tick);
}

/// <summary>
/// The explicit "this host replicates nothing" step.
/// </summary>
/// <remarks>
/// A host without replication binds this step so the ordered tick stays complete and a test can still
/// assert the sequence. It does nothing and records nothing; a real host binds the replication host.
/// </remarks>
public sealed class NoReplicationTickStep : IReplicationTickStep
{
    /// <summary>The shared instance.</summary>
    public static NoReplicationTickStep Instance { get; } = new();

    /// <inheritdoc />
    public void Replicate(ZoneTickPlan plan, Tick tick)
    {
    }
}
