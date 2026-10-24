using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Simulation.Zones;

namespace CryBits.Server.World;

/// <summary>
/// The set of simulated zones the server owns.
/// </summary>
/// <remarks>
/// The world runtime is the only owner of <see cref="ZoneState"/> instances. A session observes a zone
/// but never creates, ticks, or disposes one. The interface keeps the session actor independent of the
/// concrete zone scheduler, which the runtime package delivers.
/// </remarks>
public interface IWorldRuntime
{
    /// <summary>Whether a live content snapshot is loaded.</summary>
    bool IsContentReady { get; }

    /// <summary>The live content revision, or <see cref="ContentRevision.Empty"/> before content loads.</summary>
    ContentRevision ContentRevision { get; }

    /// <summary>Looks up a simulated zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns>The zone, or <see langword="null"/> when it is not simulated.</returns>
    ZoneState? FindZone(ZoneId zone);

    /// <summary>Returns whether a zone is ready to accept characters.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns><see langword="true"/> when content is loaded and the zone exists.</returns>
    bool IsZoneReady(ZoneId zone);

    /// <summary>Stops every zone once the last snapshot is drained.</summary>
    /// <param name="cancellationToken">Cancels the stop.</param>
    /// <returns>A task that completes when the zones are stopped.</returns>
    ValueTask StopAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The live content the server runs.
/// </summary>
/// <remarks>
/// The content agent (W7-G) publishes a new immutable snapshot through this seam. The world runtime
/// pins a snapshot per tick, so a publish never changes a running frame.
/// </remarks>
public interface IContentReadiness
{
    /// <summary>Whether a live content snapshot is loaded and validated.</summary>
    bool IsContentReady { get; }

    /// <summary>The live content revision.</summary>
    ContentRevision ContentRevision { get; }

    /// <summary>The live snapshot, or <see langword="null"/> before content loads.</summary>
    ContentSnapshot? Snapshot { get; }
}

/// <summary>
/// The gate a session must pass before it enters a zone.
/// </summary>
/// <remarks>
/// Entry requires both a ready content snapshot and a snapshot baseline for the zone. A client that
/// arrives before either is refused locally: the server is not ready, the peer did not misbehave.
/// </remarks>
public interface IWorldEntryGate
{
    /// <summary>Whether content is ready.</summary>
    bool IsContentReady { get; }

    /// <summary>Returns whether the session may enter a zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <returns><see langword="true"/> when content and a baseline are ready.</returns>
    bool CanEnter(ZoneId zone);
}
