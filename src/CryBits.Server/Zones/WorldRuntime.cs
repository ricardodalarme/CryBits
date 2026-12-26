using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Server.Replication;
using CryBits.Simulation.Zones;
using System.Collections.Concurrent;

namespace CryBits.Server.Zones;

/// <summary>
/// The server's set of simulated zones and its entry gate.
/// </summary>
/// <remarks>
/// A zone is created once and owned by this runtime. The runtime never ticks a zone; the runtime package
/// drives ticks and passes the pinned content snapshot. Entry requires both live content and a snapshot
/// baseline, so a client cannot be admitted to a zone no one can replicate.
/// </remarks>
public sealed class WorldRuntime : IWorldRuntime, IWorldEntryGate
{
    private readonly ConcurrentDictionary<ZoneId, ZoneState> _zones = new();
    private readonly IContentReadiness _content;
    private readonly ISnapshotService _snapshots;

    /// <summary>Creates the runtime.</summary>
    /// <param name="content">The live content readiness source.</param>
    /// <param name="snapshots">The snapshot baseline service.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public WorldRuntime(IContentReadiness content, ISnapshotService snapshots)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
    }

    /// <inheritdoc />
    public bool IsContentReady => _content.IsContentReady;

    /// <inheritdoc />
    public ContentRevision ContentRevision => _content.ContentRevision;

    /// <inheritdoc />
    public bool IsZoneReady(ZoneId zone) => IsContentReady && FindZone(zone) is not null;

    /// <inheritdoc />
    public bool CanEnter(ZoneId zone) =>
        IsContentReady && FindZone(zone) is not null && _snapshots.HasBaseline(zone);

    /// <summary>Creates a zone from the live content snapshot.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="worldSeed">The zone's stable world seed.</param>
    /// <returns>The created zone.</returns>
    /// <exception cref="InvalidOperationException">Content is not ready.</exception>
    /// <exception cref="ArgumentException">The zone identity is empty.</exception>
    public ZoneState CreateZone(ZoneId zone, ulong worldSeed = 0)
    {
        if (zone.IsEmpty)
        {
            throw new ArgumentException("A zone identity must not be empty.", nameof(zone));
        }

        var content = _content.Snapshot
            ?? throw new InvalidOperationException("Cannot create a zone before content is ready.");

        return _zones.GetOrAdd(zone, id => new ZoneState(id, content, worldSeed));
    }

    /// <summary>Adopts a zone the composition already built.</summary>
    /// <param name="zone">The built zone.</param>
    /// <returns>The zone this runtime owns.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Another zone with the same identity is already adopted.</exception>
    /// <remarks>
    /// A layout builds its own zone so its world registers the components the systems and the replication
    /// projection read; this runtime still owns the instance, so the entry gate and the tick agree.
    /// </remarks>
    public ZoneState AdoptZone(ZoneState zone)
    {
        ArgumentNullException.ThrowIfNull(zone);

        var existing = _zones.GetOrAdd(zone.Id, zone);

        if (!ReferenceEquals(existing, zone))
        {
            throw new ArgumentException(
                $"The zone {zone.Id} is already adopted by another instance.",
                nameof(zone));
        }

        return existing;
    }

    /// <inheritdoc />
    public ZoneState? FindZone(ZoneId zone) =>
        !zone.IsEmpty && _zones.TryGetValue(zone, out var state) ? state : null;

    /// <inheritdoc />
    public void DiscardZone(ZoneId zone) => _zones.TryRemove(zone, out _);

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        _zones.Clear();
        return ValueTask.CompletedTask;
    }
}
