namespace CryBits.Server.Ticking;

/// <summary>
/// A persistence boundary that can stage a zone's durable effects until its tick commits (ADR-069).
/// </summary>
/// <remarks>
/// <para>
/// The persistence phase runs inside a zone's system graph, and a trade journal record is written in the
/// zone's global-domain phase. Either can happen before a later system throws, so the boundary must not
/// hand anything to the worker, the save queue, or its projection table until the zone tick commits. The
/// pipeline opens one scope per zone, commits it after <c>EndTick</c>, and discards it when the zone aborts.
/// </para>
/// <para>
/// A boundary that implements no staging seam is unchanged: its effects are applied immediately, which is
/// what the standalone persistence tests rely on.
/// </para>
/// </remarks>
public interface IPersistenceZoneStaging
{
    /// <summary>Opens the staging scope for the zone tick that is about to run.</summary>
    void BeginZoneEffects();

    /// <summary>Applies every effect staged for the zone tick that just committed.</summary>
    /// <remarks>
    /// When a staged trade cannot be committed the zone tick must not be accepted: the implementation
    /// throws, and the pipeline aborts the still-open zone tick and discards the zone before its baseline is
    /// marked or anything is replicated or fanned out. A refused snapshot is not thrown: the implementation
    /// records it so the snapshot system marks the character degraded and retries on a later tick.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A staged trade was refused at commit time.</exception>
    void CommitZoneEffects();

    /// <summary>Drops every effect staged for the zone tick that faulted.</summary>
    void DiscardZoneEffects();
}
