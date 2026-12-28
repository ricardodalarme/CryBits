using CryBits.Core.Ids;

namespace CryBits.Server.Replication.Snapshots;

/// <summary>
/// The server's snapshot production and drain boundary.
/// </summary>
/// <remarks>
/// The replication package (W7-F) owns encoding and per-session bandwidth. This seam owns only the
/// facts the lifecycle needs: whether a zone has a baseline and how to drain pending snapshots before
/// zones stop.
/// </remarks>
public interface ISnapshotService
{
    /// <summary>Returns whether a zone has a committed replication baseline.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns>
    /// <see langword="true"/> when the zone completed at least one authoritative tick and its journal holds
    /// a committed frame for it.
    /// </returns>
    /// <remarks>
    /// A baseline means "a tick committed a frame for this zone", not "a snapshot was built": the tick
    /// pipeline marks it after <c>ZoneState.EndTick</c>, on the success path only, so a faulted or aborted
    /// tick never marks one. The entry gate reads it to refuse a client no one could replicate from.
    /// </remarks>
    bool HasBaseline(ZoneId zone);

    /// <summary>Marks a zone whose tick committed a journal frame.</summary>
    /// <param name="zone">The zone identity.</param>
    void MarkBaseline(ZoneId zone);

    /// <summary>Waits for pending snapshot work to reach the transport.</summary>
    /// <param name="cancellationToken">Cancels the drain.</param>
    /// <returns>A task that completes when no snapshot work remains.</returns>
    ValueTask DrainAsync(CancellationToken cancellationToken = default);

    /// <summary>Releases per-zone snapshot state.</summary>
    /// <param name="zone">The zone identity.</param>
    void Release(ZoneId zone);
}
