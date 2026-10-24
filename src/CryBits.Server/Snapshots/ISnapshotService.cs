using CryBits.Core.Ids;

namespace CryBits.Server.Snapshots;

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
    /// <summary>Returns whether a zone has an applied baseline.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns><see langword="true"/> when at least one snapshot was built for the zone.</returns>
    bool HasBaseline(ZoneId zone);

    /// <summary>Marks a zone as having produced a baseline.</summary>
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
