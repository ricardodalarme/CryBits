using CryBits.Core.Ids;

namespace CryBits.Simulation.Game;

/// <summary>
/// The durable side of one zone tick, supplied by the host: effects are staged while the tick runs and
/// applied only when it commits (ADR-069).
/// </summary>
/// <remarks>
/// A save or a trade record is made by a system, so it can happen before a later system throws. Nothing
/// may reach a worker, a save queue or a projection until the zone tick commits.
/// </remarks>
public interface IZoneEffects
{
    /// <summary>Opens the staging scope for the zone tick that is about to run.</summary>
    /// <param name="zone">The zone whose tick is about to begin.</param>
    void BeginZoneEffects(ZoneId zone);

    /// <summary>
    /// Checks every staged effect that must not fail after the tick commits. It runs after the systems, while
    /// the tick can still be aborted, and must not change durable state.
    /// </summary>
    /// <exception cref="InvalidOperationException">A staged effect cannot be applied.</exception>
    void PrepareZoneEffects();

    /// <summary>Applies the staged effects of the tick that just committed.</summary>
    /// <exception cref="InvalidOperationException">
    /// A staged effect was refused after all; the zone is discarded.
    /// </exception>
    void CommitZoneEffects();

    /// <summary>Drops every effect staged for a tick that failed.</summary>
    void DiscardZoneEffects();
}
