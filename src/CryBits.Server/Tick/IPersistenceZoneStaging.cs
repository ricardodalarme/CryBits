using CryBits.Core.Ids;

namespace CryBits.Server.Ticking;

/// <summary>
/// A persistence boundary that can stage a zone's durable effects until its tick commits (ADR-069).
/// </summary>
/// <remarks>
/// <para>
/// The persistence phase runs inside a zone's system graph, and a trade journal record is written in the
/// zone's global-domain phase. Either can happen before a later system throws, so the boundary must not
/// hand anything to the worker, the save queue, or its projection table until the zone tick commits. The
/// pipeline opens one scope per zone, prepares it after the systems and before <c>EndTick</c>, commits it
/// only after <c>EndTick</c> succeeds, and discards it when anything before or during commit fails.
/// </para>
/// <para>
/// A boundary that implements no staging seam is unchanged: its effects are applied immediately, which is
/// what the standalone persistence tests rely on.
/// </para>
/// </remarks>
public interface IPersistenceZoneStaging
{
    /// <summary>Opens the staging scope for the zone tick that is about to run.</summary>
    /// <param name="zone">The zone whose tick is about to begin.</param>
    /// <remarks>
    /// Every staged effect is attributed to this zone until the scope is committed or discarded.
    /// </remarks>
    void BeginZoneEffects(ZoneId zone);

    /// <summary>Preflights every staged effect that must not fail after the zone tick commits.</summary>
    /// <remarks>
    /// Runs after the zone systems and before <c>EndTick</c>, and must not mutate durable state. A staged
    /// trade that cannot be committed is refused here, while the zone tick is still open, so the pipeline
    /// aborts and discards the tick with zero durable effects instead of applying trades one by one.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A staged trade cannot be committed.</exception>
    void PrepareZoneEffects();

    /// <summary>Applies every effect staged for the zone tick that just committed.</summary>
    /// <remarks>
    /// Runs only after <c>EndTick</c> succeeded. Trades were preflighted by <see cref="PrepareZoneEffects"/>
    /// and are still checked at commit time because the worker can refuse a handover after the preflight.
    /// A refused snapshot is not thrown: the implementation records it against its own zone so that zone's
    /// snapshot system marks the character degraded and retries on a later tick. A refused trade throws so
    /// the pipeline discards the zone instead of replicating a tick whose durable effect was not applied.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A staged trade was refused at commit time.</exception>
    void CommitZoneEffects();

    /// <summary>Drops every effect staged for the zone tick that failed or was aborted.</summary>
    void DiscardZoneEffects();
}
