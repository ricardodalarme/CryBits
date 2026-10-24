using CryBits.Core.Hashing;
using CryBits.Simulation.Ecs;

namespace CryBits.Server.Ticking;

/// <summary>
/// What one persistence pump did.
/// </summary>
/// <param name="Enqueued">The snapshots handed to the persistence worker.</param>
/// <param name="Deferred">The snapshots still waiting for their debounce deadline or a free save slot.</param>
/// <param name="Rejected">The snapshots the boundary refused and will retry.</param>
/// <param name="Degraded">Whether the boundary is unhealthy: a save was rejected or a flush failed.</param>
public readonly record struct PersistencePumpResult(
    int Enqueued,
    int Deferred,
    int Rejected,
    bool Degraded);

/// <summary>
/// The tick's durable boundary: extract, debounce, and enqueue character snapshots.
/// </summary>
/// <remarks>
/// The step never writes to a database. It moves immutable records into the worker's queue and reports
/// backpressure, so a slow store slows the queue instead of the tick. The worker owns the actual write,
/// the optimistic conflict handling, and the flush.
/// </remarks>
public interface IPersistenceTickStep
{
    /// <summary>Returns whether the boundary is currently degraded.</summary>
    bool IsDegraded { get; }

    /// <summary>Enqueues every snapshot that is due and reports backpressure.</summary>
    /// <param name="tick">The tick that just ran.</param>
    /// <returns>What the pump did.</returns>
    PersistencePumpResult Pump(CryBits.Core.Time.Tick tick);
}

/// <summary>
/// The deterministic fingerprint of the authoritative state after one tick.
/// </summary>
/// <remarks>
/// <para>
/// The hash covers, per zone in ascending zone order: the zone identity, the zone tick, the world
/// revision, and every live entity in ascending slot order with its generation, stable key, component
/// signature, and per-component revision. It deliberately does not cover the wall clock, the scheduler,
/// or any diagnostic counter, so two runs that execute the same commands against the same content must
/// produce the same sequence of hashes.
/// </para>
/// <para>
/// The hash is a desync and replay fingerprint, not a durable identity and not a security digest.
/// </para>
/// </remarks>
public static class ZoneStateHash
{
    /// <summary>Computes the combined hash of every supplied zone.</summary>
    /// <param name="zones">The zones, in deterministic execution order.</param>
    /// <returns>The combined fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zones"/> is <see langword="null"/>.</exception>
    public static ulong Compute(IReadOnlyList<ZoneTickPlan> zones)
    {
        ArgumentNullException.ThrowIfNull(zones);

        var combined = new StateHasher();

        for (var i = 0; i < zones.Count; i++)
        {
            combined.Append(Compute(zones[i].Zone));
        }

        return combined.Value;
    }

    /// <summary>Computes the fingerprint of one zone.</summary>
    /// <param name="zone">The zone to fingerprint.</param>
    /// <returns>The zone fingerprint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// The component columns are copied into a local array once per call so the per-entity walk is a plain
    /// array loop. A zone's registry is fixed in practice, so the copy is one small array per zone per
    /// tick; it is diagnostics, not the system hot path.
    /// </remarks>
    public static ulong Compute(Simulation.Zones.ZoneState zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var hasher = new StateHasher();
        var world = zone.World;
        IComponentColumn[] columns = [.. world.Components.All];

        AppendGuid(ref hasher, zone.Id.Value);
        hasher.Append(zone.Tick.Value);
        hasher.Append(world.Revision);
        hasher.Append(world.Entities.AliveCount);

        foreach (var handle in world.Entities.Alive())
        {
            hasher.Append(handle.Index);
            hasher.Append(handle.Generation);
            AppendGuid(ref hasher, world.Entities.Key(handle).Value);
            hasher.Append(world.Entities.Signature(handle).Count);

            for (var index = 0; index < columns.Length; index++)
            {
                var column = columns[index];

                if (column.Has(handle))
                {
                    hasher.Append(column.Id);
                    hasher.Append(column.Revision(handle));
                }
            }
        }

        return hasher.Value;
    }

    /// <summary>Appends a GUID as its fixed sixteen-byte little-endian form.</summary>
    private static void AppendGuid(ref StateHasher hasher, Guid value)
    {
        Span<byte> buffer = stackalloc byte[16];
        value.TryWriteBytes(buffer);
        hasher.Append(buffer);
    }
}
