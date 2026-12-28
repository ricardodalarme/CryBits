using CryBits.Core.Ids;
using CryBits.Server.Zones;

namespace CryBits.Server.Replication.Snapshots;

/// <summary>
/// The server's snapshot production and drain boundary.
/// </summary>
/// <remarks>
/// The replication package (W7-F) owns encoding and per-session bandwidth. This seam owns only the
/// facts the lifecycle needs: whether a zone has a baseline and how to drain pending snapshots before
/// zones stop.
/// </remarks>
public interface ISnapshotService : IZoneBaselines
{
    /// <summary>Marks a zone whose tick committed a journal frame.</summary>
    /// <param name="zone">The zone identity.</param>
    void MarkBaseline(ZoneId zone);

    /// <summary>Releases per-zone snapshot state.</summary>
    /// <param name="zone">The zone identity.</param>
    void Release(ZoneId zone);
}
