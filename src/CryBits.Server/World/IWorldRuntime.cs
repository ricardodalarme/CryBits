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

    /// <summary>Forgets a zone, so it can be rebuilt or stay closed.</summary>
    /// <param name="zone">The zone identity.</param>
    void DiscardZone(ZoneId zone);

    /// <summary>Creates a zone from the live content snapshot, or returns the existing one.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="worldSeed">The zone's stable world seed; zero is the neutral test value.</param>
    /// <returns>The zone this runtime owns.</returns>
    /// <exception cref="InvalidOperationException">Content is not ready.</exception>
    /// <exception cref="ArgumentException">The zone identity is empty.</exception>
    /// <remarks>
    /// The tick host creates every zone through this seam, so the entry gate, the zone registry, and the
    /// interest manager all see the same instance. A host that created a <see cref="ZoneState"/> itself would
    /// produce a zone no session can enter.
    /// </remarks>
    ZoneState CreateZone(ZoneId zone, ulong worldSeed = 0);

    /// <summary>Adopts a zone the composition built, so the entry gate and the tick see one instance.</summary>
    /// <param name="zone">The fully built zone, including its component registry and content.</param>
    /// <returns>The zone this runtime owns; the same instance on a repeated call.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="zone"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Another zone with the same identity is already adopted.</exception>
    /// <remarks>
    /// A gameplay layout builds its zones itself because a zone's world must register the components its
    /// systems and the replication projection read. Adopting keeps ownership inside this runtime without
    /// forcing the layout to depend on it.
    /// </remarks>
    ZoneState AdoptZone(ZoneState zone);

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
