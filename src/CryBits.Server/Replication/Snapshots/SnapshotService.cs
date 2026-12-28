using System.Collections.Concurrent;
using CryBits.Core.Ids;

namespace CryBits.Server.Replication.Snapshots;

/// <summary>
/// Tracks the zones that committed a replication baseline and drains pending replication work.
/// </summary>
/// <remarks>
/// The W7-F replication service replaces the drain body with a real pending-work counter. Until then the
/// service tracks baselines exactly and reports a completed drain, which keeps the lifecycle and the
/// entry gate testable without inventing snapshot bytes. A baseline is marked by the tick pipeline on the
/// success path only, so it means "a tick committed a journal frame for this zone".
/// </remarks>
public sealed class SnapshotService : ISnapshotService
{
    private readonly ConcurrentDictionary<ZoneId, byte> _baselines = new();

    /// <inheritdoc />
    public bool HasBaseline(ZoneId zone) => !zone.IsEmpty && _baselines.ContainsKey(zone);

    /// <inheritdoc />
    public void MarkBaseline(ZoneId zone)
    {
        if (!zone.IsEmpty)
        {
            _baselines[zone] = 0;
        }
    }

    /// <inheritdoc />
    public ValueTask DrainAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public void Release(ZoneId zone) => _baselines.TryRemove(zone, out _);
}
