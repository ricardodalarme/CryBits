using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Server.Ingress;
using CryBits.Server.Snapshots;
using CryBits.Server.World;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Ticking;

/// <summary>
/// The ordered authoritative tick of the server.
/// </summary>
/// <remarks>
/// <para>
/// One tick runs the documented sequence, in this order and no other:
/// </para>
/// <list type="number">
/// <item><description>
/// Drain the session command queue, validate it, and append the typed commands to the command buffer of
/// the zone each character lives in (<see cref="ServerIngress"/>).
/// </description></item>
/// <item><description>
/// Run every zone sequentially, in ascending zone order: open the zone's effect scope, begin the tick,
/// execute the zone graph through its <see cref="CryBits.Simulation.Buffers.BuffersPhaseBoundary"/>, preflight
/// the staged persistence effects while the tick is still open, and end the tick. The replication
/// baseline is marked only after the tick committed its journal frame and its staged effects were applied,
/// outside the abort path.
/// </description></item>
/// <item><description>
/// Build and queue the snapshots of each zone that committed its tick
/// (<see cref="IReplicationTickStep"/>), as that zone finishes, before the global domain and the
/// persistence pump.
/// </description></item>
/// <item><description>
/// Fan the committed zone's whole-tick facts out to its observers (<see cref="IEventFanOutStep"/>), after
/// the replication pass refreshed the alias tables and before the global domain and the persistence pump.
/// </description></item>
/// <item><description>Run the cross-zone global domain once.</description></item>
/// <item><description>
/// Pump the character persistence boundary: the snapshots the persistence phase already extracted are
/// debounced and handed to the worker. No database call happens here.
/// </description></item>
/// <item><description>
/// Fingerprint the authoritative state of the zones that committed for desync and replay diagnostics; a
/// zone that faulted is left out because its half-applied world is discarded by the host.
/// </description></item>
/// </list>
/// <para>
/// A zone that throws is aborted, not repaired: its journal is invalidated, its buffers are reset, and
/// the remaining zones still run. The host then discards the zone and rebuilds it (ADR-069), because
/// writes already made to its world cannot be undone.
/// </para>
/// <para>
/// <b>Durable staging.</b> A zone's persistence and trade effects are staged before the tick and
/// preflighted after the graph while the tick is still open, so a staged trade that cannot be reserved
/// aborts the tick with zero durable effects. The staged effects are applied only after <c>EndTick</c>
/// appends the journal frame; a commit-time refusal discards the zone without marking a baseline,
/// replicating, or fanning facts out.
/// </para>
/// <para>
/// Snapshot encoding and per-observer sending belong to W7-F, and so does the real replicable baseline.
/// Until then the pipeline marks a zone as having a baseline only because the tick really did append a
/// journal frame for it: <c>HasBaseline</c> therefore means "this zone has completed at least one
/// authoritative tick and its journal holds a frame", which is the strongest honest guarantee a
/// pre-replication host can give the entry gate. A completed tick marks it even if it ran without
/// sessions; a faulted or aborted tick never does. W7-F replaces the mark with a built snapshot baseline.
/// </para>
/// <para>
/// The zone body (<c>BeginZoneEffects</c> through <c>EndTick</c>) is the only region whose failure aborts a
/// tick. A commit-time refusal after <c>EndTick</c> returns the zone as faulted without replicating. A
/// baseline seam that throws afterwards is a host fault: the tick already committed its frame, so it is
/// reported through <see cref="TickResult.BaselineFaulted"/> instead of being reset and re-reported as a
/// simulation fault.
/// </para>
/// <para>
/// The method is synchronous on purpose: the authoritative tick runs to completion on one thread, and the
/// only asynchronous work (sessions, persistence, content) hands over immutable values at the boundary.
/// </para>
/// </remarks>
public sealed class ServerTickPipeline : ITickStep
{
    private readonly ICommandIngressStep _ingress;
    private readonly IZoneTickSource _zones;
    private readonly IGlobalDomainStep _global;
    private readonly ISnapshotService _snapshots;
    private readonly IContentReadiness _content;
    private readonly IPersistenceTickStep _persistence;
    private readonly IPersistenceZoneStaging? _staging;
    private readonly IReplicationTickStep _replication;
    private readonly IEventFanOutStep _fanOut;
    private readonly ICharacterSpawnTickStep? _spawnStep;
    private readonly TickRate _rate;
    private readonly ILogger<ServerTickPipeline> _logger;
    private readonly List<ZoneId> _faultedZones = [];

    /// <summary>The zones the last <see cref="Execute"/> aborted; the host restarts them.</summary>
    /// <remarks>The returned list is a copy; mutating it cannot change the pipeline's state.</remarks>
    public IReadOnlyList<ZoneId> FaultedZones => [.. _faultedZones];

    /// <summary>Creates the pipeline.</summary>
    /// <param name="ingress">The command ingress of the same host.</param>
    /// <param name="zones">The simulated zones, in deterministic order.</param>
    /// <param name="global">The cross-zone domain step.</param>
    /// <param name="snapshots">The snapshot baseline seam.</param>
    /// <param name="content">The live content source; a tick pins the snapshot it returns.</param>
    /// <param name="persistence">The character persistence boundary.</param>
    /// <param name="rate">The fixed tick rate.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="replication">
    /// The per-zone replication seam, or <see langword="null"/> for
    /// <see cref="NoReplicationTickStep"/>. It runs after a zone committed its tick and before the global
    /// domain, so a replication failure can never abort a zone that already produced its journal frame.
    /// </param>
    /// <param name="fanOut">
    /// The per-zone event fan-out seam, or <see langword="null"/> for <see cref="NoEventFanOutStep"/>. It
    /// runs after the zone committed its tick and after its replication pass refreshed the observer alias
    /// tables, and before the global domain and the persistence pump.
    /// </param>
    /// <param name="spawnStep">
    /// The tick-start character spawn seam, or <see langword="null"/> when no session can request a spawn.
    /// It drains pending spawn requests after the persistence boundary advanced to the tick and before
    /// ingress or any zone system runs.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rate"/> is not initialized.</exception>
    public ServerTickPipeline(
        ICommandIngressStep ingress,
        IZoneTickSource zones,
        IGlobalDomainStep global,
        ISnapshotService snapshots,
        IContentReadiness content,
        IPersistenceTickStep persistence,
        TickRate rate,
        ILogger<ServerTickPipeline>? logger = null,
        IReplicationTickStep? replication = null,
        IEventFanOutStep? fanOut = null,
        ICharacterSpawnTickStep? spawnStep = null)
    {
        _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        _zones = zones ?? throw new ArgumentNullException(nameof(zones));
        _global = global ?? throw new ArgumentNullException(nameof(global));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _staging = persistence as IPersistenceZoneStaging;
        _replication = replication ?? NoReplicationTickStep.Instance;
        _fanOut = fanOut ?? NoEventFanOutStep.Instance;
        _spawnStep = spawnStep;

        if (rate.Hertz < TickRate.MinHertz)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rate),
                rate,
                "The tick rate is not initialized; construct it with a positive hertz value.");
        }

        _rate = rate;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ServerTickPipeline>.Instance;
    }

    /// <summary>World ticks that had passed when the server started.</summary>
    public ulong ClockOffset { get; init; }

    /// <inheritdoc />
    public TickResult Execute(Tick tick)
    {
        // The persistence boundary debounces in authoritative ticks, so it must know the tick before the
        // persistence phase can extract a snapshot for it.
        _persistence.BeginTick(tick);

        // Character spawns are materialized on the tick thread before any zone system can observe the
        // world, and released characters are removed at the same boundary.
        _spawnStep?.ExecuteSpawnRequests(tick);

        var ingress = _ingress.Drain(tick);

        // The content interface is the single source of truth: readiness, the revision every tick context
        // declares, and the snapshot a zone pins. A torn read (a snapshot whose revision is not the live
        // revision) must not simulate, because the zone would pin a revision the tick does not declare.
        var content = _content.Snapshot;
        var revision = _content.ContentRevision;
        var contentReady = _content.IsContentReady && content is not null && content.Revision == revision;

        if (_content.IsContentReady && !contentReady)
        {
            _logger.LogError(
                "Content reports itself ready but the pinned snapshot is missing or declares revision {SnapshotRevision} instead of {LiveRevision}; zones stay stopped for this tick.",
                content?.Revision.Value ?? Guid.Empty,
                revision.Value);
        }

        var zonesTicked = 0;
        var zonesFaulted = 0;
        _faultedZones.Clear();
        var baselineFaulted = false;
        var replicationFaulted = false;
        var fanOutFaulted = false;
        var eventsConsumed = 0;
        var eventsDropped = 0;

        for (var index = 0; index < _zones.Zones.Count; index++)
        {
            var plan = _zones.Zones[index];

            if (!contentReady)
            {
                // Content is not published yet: the zone cannot pin a revision. Drop the commands staged
                // for it so a later tick cannot apply an input the player sent before the world existed.
                plan.Boundary.Commands.Clear();
                continue;
            }

            if (ExecuteZone(
                    plan,
                    tick,
                    content!,
                    ref baselineFaulted,
                    ref replicationFaulted,
                    ref fanOutFaulted,
                    ref eventsConsumed,
                    ref eventsDropped))
            {
                zonesTicked++;
            }
            else
            {
                zonesFaulted++;
                _faultedZones.Add(plan.Zone.Id);
            }
        }

        var globalFaulted = ExecuteGlobalDomain(tick, revision, zonesTicked);
        var pump = _persistence.Pump(tick);

        // A faulted zone's half-applied world is discarded by the host after this tick returns, so it
        // must not contribute to the fingerprint of the tick that committed.
        var stateHash = ZoneStateHash.Compute(_zones.Zones, _faultedZones);

        return new TickResult(
            tick,
            ingress.Accepted,
            ingress.Rejected,
            zonesTicked,
            zonesFaulted,
            globalFaulted,
            pump.Enqueued,
            pump.Rejected,
            stateHash)
        {
            BaselineFaulted = baselineFaulted,
            ReplicationFaulted = replicationFaulted,
            FanOutFaulted = fanOutFaulted,
            KeyframeRequests = ingress.KeyframeRequests,
            PersistenceDegraded = pump.Degraded,
            EventsConsumed = eventsConsumed,
            EventsDropped = eventsDropped,
        };
    }

    /// <summary>Runs one zone's graph between its tick boundaries.</summary>
    private bool ExecuteZone(
        ZoneTickPlan plan,
        Tick tick,
        ContentSnapshot content,
        ref bool baselineFaulted,
        ref bool replicationFaulted,
        ref bool fanOutFaulted,
        ref int eventsConsumed,
        ref int eventsDropped)
    {
        var zone = plan.Zone;
        var boundary = plan.Boundary;

        try
        {
            // Persistence and trade effects are staged for this zone and prepared before EndTick so a
            // refusal aborts the still-open tick instead of leaving a save or trade record behind (ADR-069).
            _staging?.BeginZoneEffects(zone.Id);

            zone.BeginTick(tick, content);
            boundary.BeginTick();

            var tickContext = TickContext.Create(tick, _rate, content.Revision, zone.WorldSeed) with
            {
                ClockOffset = ClockOffset,
            };

            var context = new SystemContext(
                zone.World,
                zone.Content,
                tickContext,
                zone.Spatial,
                zone.Journal,
                zone.Random,
                boundary.Commands,
                boundary.Events,
                boundary.Structural);

            plan.Graph.Execute(in context);
            boundary.Commands.Clear();

            // Preflight staged durable effects while the tick is still abortable: a trade refusal here
            // leaves the worker, the save queue, and the projection table untouched and aborts normally.
            _staging?.PrepareZoneEffects();

            try
            {
                zone.EndTick();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                exception.Data[SystemGraph.FaultedSystemKey] ??= nameof(ZoneState.EndTick);
                throw;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Abort, never repair: a half-run tick must not be replicated, joined from, or used as a
            // baseline. Reset drops the phase buffers (including the unapplied structural commands and
            // the unconsumed commands) and AbortTick invalidates the journal through this tick.
            _staging?.DiscardZoneEffects();
            boundary.Reset();

            if (zone.IsTickOpen)
            {
                zone.AbortTick();
            }

            _logger.LogError(
                exception,
                "Zone {ZoneId} faulted at tick {Tick} in system {System}; the tick was aborted and the zone is discarded.",
                zone.Id,
                tick.Value,
                exception.Data[SystemGraph.FaultedSystemKey] ?? "unknown");

            return false;
        }

        // EndTick succeeded and the journal frame is the irrevocable commit point. The staged effects are
        // applied now, after the commit. A refusal here cannot abort a framed tick: the zone is discarded
        // without marking a baseline, replicating, or fanning the tick out.
        try
        {
            _staging?.CommitZoneEffects();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _staging?.DiscardZoneEffects();
            _logger.LogCritical(
                exception,
                "Committing the staged effects of zone {ZoneId} failed at tick {Tick} in system {System} after its tick committed; the zone is discarded and the tick is not replicated.",
                zone.Id,
                tick.Value,
                exception.Data[SystemGraph.FaultedSystemKey] ?? "PersistenceCommit");

            return false;
        }

        // The tick committed its journal frame and its staged effects, so the baseline seam runs outside
        // the abort path. A seam failure is a host fault, not a simulation fault: the tick is not reset and
        // is not reported as faulted, but the failure is surfaced so an operator can see the entry gate
        // stays closed.
        try
        {
            _snapshots.MarkBaseline(zone.Id);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            baselineFaulted = true;
            _logger.LogError(
                exception,
                "Marking the baseline of zone {ZoneId} failed at tick {Tick}; the completed tick is kept and the zone stays unavailable for entry.",
                zone.Id,
                tick.Value);
        }

        // Replication is the next phase of a committed zone. It runs outside the abort path because the
        // journal frame already exists: a broken encoder must not roll back a tick the world applied.
        try
        {
            _replication.Replicate(plan, tick);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            replicationFaulted = true;
            _logger.LogError(
                exception,
                "Replicating zone {ZoneId} failed at tick {Tick}; the zone keeps running and the tick is reported as faulted.",
                zone.Id,
                tick.Value);
        }

        // The fan-out runs after replication because that pass refreshes the observer alias tables: a fact
        // about an entity that just entered the area of interest must be resolved against the alias the
        // snapshot of this tick already assigned. The facts still reach the client before the persistence
        // pump, so a tick's facts are never delivered after the state that supersedes them.
        try
        {
            var fanOut = _fanOut.FanOut(plan, tick);
            eventsConsumed += fanOut.Consumed;
            eventsDropped += fanOut.Dropped;
            fanOutFaulted |= fanOut.Faulted;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            fanOutFaulted = true;
            _logger.LogError(
                exception,
                "Fanning the events of zone {ZoneId} out at tick {Tick} failed; the zone keeps running and the tick is reported as faulted.",
                zone.Id,
                tick.Value);
        }

        return true;
    }

    /// <summary>Runs the global domain and reports a fault without aborting the persistence step.</summary>
    private bool ExecuteGlobalDomain(Tick tick, CryBits.Core.Ids.ContentRevision revision, int zonesTicked)
    {
        try
        {
            _global.Execute(new GlobalDomainContext(tick, revision, zonesTicked));
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogError(
                exception,
                "The global domain faulted at tick {Tick}; zones keep running but the tick is reported unhealthy.",
                tick.Value);

            return true;
        }
    }
}
