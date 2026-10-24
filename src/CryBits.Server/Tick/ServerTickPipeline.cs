using CryBits.Content.Catalogs;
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
/// Run every zone sequentially, in ascending zone order: begin the tick, execute the zone graph through its
/// <see cref="CryBits.Simulation.Buffers.BuffersPhaseBoundary"/>, end the tick, and mark the replication
/// baseline.
/// </description></item>
/// <item><description>Run the cross-zone global domain once.</description></item>
/// <item><description>
/// Pump the character persistence boundary: the snapshots the persistence phase already extracted are
/// debounced and handed to the worker. No database call happens here.
/// </description></item>
/// <item><description>Fingerprint the authoritative state for desync and replay diagnostics.</description></item>
/// </list>
/// <para>
/// A zone that throws is aborted, not repaired: its half-run changes are dropped, its journal is
/// invalidated through the aborted tick, its buffers are reset, and the remaining zones still run. One
/// zone's fault therefore never poisons another zone's frame, and the fault is surfaced in the result
/// instead of being swallowed.
/// </para>
/// <para>
/// Snapshot encoding and per-observer sending belong to W7-F. This pipeline marks a zone's baseline once a
/// frame exists for it and leaves the transport work to the replication package.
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
    private readonly TickRate _rate;
    private readonly ILogger<ServerTickPipeline> _logger;

    /// <summary>Creates the pipeline.</summary>
    /// <param name="ingress">The command ingress of the same host.</param>
    /// <param name="zones">The simulated zones, in deterministic order.</param>
    /// <param name="global">The cross-zone domain step.</param>
    /// <param name="snapshots">The snapshot baseline seam.</param>
    /// <param name="content">The live content source; a tick pins the snapshot it returns.</param>
    /// <param name="persistence">The character persistence boundary.</param>
    /// <param name="rate">The fixed tick rate.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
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
        ILogger<ServerTickPipeline>? logger = null)
    {
        _ingress = ingress ?? throw new ArgumentNullException(nameof(ingress));
        _zones = zones ?? throw new ArgumentNullException(nameof(zones));
        _global = global ?? throw new ArgumentNullException(nameof(global));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));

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

    /// <inheritdoc />
    public TickResult Execute(Tick tick)
    {
        var ingress = _ingress.Drain(tick);

        var content = _content.Snapshot;
        var contentReady = content is not null && !content.Revision.IsEmpty;
        var zonesTicked = 0;
        var zonesFaulted = 0;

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

            if (ExecuteZone(plan, tick, content!))
            {
                zonesTicked++;
            }
            else
            {
                zonesFaulted++;
            }
        }

        var globalFaulted = ExecuteGlobalDomain(tick, content, zonesTicked);
        var pump = _persistence.Pump(tick);
        var stateHash = ZoneStateHash.Compute(_zones.Zones);

        return new TickResult(
            tick,
            ingress.Accepted,
            ingress.Rejected,
            zonesTicked,
            zonesFaulted,
            globalFaulted,
            pump.Enqueued,
            pump.Rejected,
            stateHash);
    }

    /// <summary>Runs one zone's graph between its tick boundaries.</summary>
    private bool ExecuteZone(ZoneTickPlan plan, Tick tick, ContentSnapshot content)
    {
        var zone = plan.Zone;
        var boundary = plan.Boundary;

        try
        {
            zone.BeginTick(tick, content);
            boundary.BeginTick();

            var tickContext = TickContext.Create(tick, _rate, content.Revision, zone.WorldSeed);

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
            zone.EndTick();

            // The commands of the tick were consumed by the graph; the next tick must not see them again.
            boundary.Commands.Clear();

            _snapshots.MarkBaseline(zone.Id);
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Abort, never repair: a half-run tick must not be replicated, joined from, or used as a
            // baseline. Reset drops the phase buffers (including the unapplied structural commands and
            // the unconsumed commands) and AbortTick invalidates the journal through this tick.
            boundary.Reset();

            if (zone.IsTickOpen)
            {
                zone.AbortTick();
            }

            _logger.LogError(
                exception,
                "Zone {ZoneId} faulted at tick {Tick}; the tick was aborted and the zone will resume on the next tick.",
                zone.Id,
                tick.Value);

            return false;
        }
    }

    /// <summary>Runs the global domain and reports a fault without aborting the persistence step.</summary>
    private bool ExecuteGlobalDomain(Tick tick, ContentSnapshot? content, int zonesTicked)
    {
        try
        {
            _global.Execute(
                new GlobalDomainContext(tick, content?.Revision ?? CryBits.Core.Ids.ContentRevision.Empty, zonesTicked));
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
