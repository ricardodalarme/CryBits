using CryBits.Gameplay.Server.Maps;
using CryBits.Simulation.State;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Variables;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
using CryBits.Server.Composition;
using CryBits.Server.Ingress;
using CryBits.Server.Interest;
using CryBits.Server.Observability;
using CryBits.Server.Options;
using CryBits.Server.Persistence;
using CryBits.Server.Recording;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Server.Snapshots;
using CryBits.Server.World;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CryBits.Simulation.Modules;

namespace CryBits.Server.Ticking;

/// <summary>
/// The composed authoritative tick: ingress, zones, replication, persistence, and health.
/// </summary>
/// <remarks>
/// <para>
/// The host is the only component that starts and stops the tick loop, and it owns the tick-thread state
/// that must be built once per server: the per-zone <see cref="SnapshotBuilder"/>s, the
/// <see cref="InterestManager"/> observers, the per-observer senders and emitters, and the character
/// bindings of the persistence boundary.
/// </para>
/// <para>
/// <b>Lifecycle.</b> <see cref="StartAsync"/> starts only the driver loop. Zones cannot be created before
/// a live content snapshot exists, so <see cref="Execute"/> builds them on the first tick that has one,
/// registers each in the interest manager, and creates its builder. <see cref="StopAsync"/> stops the loop;
/// <see cref="ReleaseSessionsAsync"/> then retires every observer, builder ledger, and character binding
/// after the sessions drained. <see cref="FlushPersistenceAsync"/> is the only step that awaits storage.
/// </para>
/// <para>
/// <b>Session lifecycle.</b> A session is observed from the first tick it is <see cref="SessionState.Active"/>
/// with a character in a simulated zone: the observer is registered, the character is bound to the
/// persistence record it loaded, and the local player handle is resolved from the zone each tick. A session
/// that closed, is draining, or vanished from the session manager is released on the next tick: the
/// observer is unregistered (retiring its aliases), the builder ledger is released on <b>every</b> zone,
/// and the character is unbound. No snapshot can be built for a released session.
/// </para>
/// <para>
/// <b>Flow control.</b> Every built snapshot's <see cref="SnapshotFlowHint"/> is applied to the interest
/// manager: a slow client is marked slow and gets the reduced radius the policy suggests, and a client whose
/// measured backlog stays below the threshold for the policy's recovery window gets its registered radius
/// back. The tick never waits for a client, never queues a backlog, and never defers a despawn — a deferred
/// spawn is retried from the interest layer's pending set on a later tick.
/// </para>
/// <para>
/// <b>Health.</b> Tick faults are not read as "not running" (ADR-055): the host reports them through
/// <see cref="FaultedTickCount"/> and the host health policy degrades on them. The loop keeps ticking, so
/// other zones and the durable path continue.
/// </para>
/// <para>
/// <b>Event fan-out.</b> Each zone plan owns a <see cref="TickEventAccumulator"/> attached to the zone's
/// phase boundary, so every fact the zone emitted in any phase of the tick survives the generation swap.
/// After the zone committed its tick and its replication pass refreshed the observer alias tables, the host
/// drains that batch and offers each fact to each observer of the zone in ascending session order, through
/// the same <see cref="GameplayEventEmitter"/> (and therefore the same per-channel sequence authority) the
/// command rejections use. A fact whose subject the observer cannot resolve is skipped instead of encoded
/// with a foreign alias, and one observer's failure never aborts the tick or starves the others.
/// </para>
/// <para>
/// <b>Chat audiences.</b> The fan-out is per zone, so a <c>Global</c> line reaches only the observers of the
/// zone that emitted it; cross-zone global chat is a W7-I gap. Private, party, and trade lines are addressed:
/// the emitter delivers a private line to its addressee and the sender's echo, and a party or trade line to
/// the sender's echo only, because their audience is not carried in the fact yet (W7-I/W7-K own supplying
/// the party membership and trade participants). A cancelled send is a closing session, not a fan-out fault.
/// </para>
/// </remarks>
public sealed class TickLoop : IServerTickHost, ITickHealth, ITickStep, ITickControl, IAsyncDisposable
{
    private readonly ISessionManager _sessions;
    private readonly ContentHost _content;
    private readonly IZoneLayout _layout;
    private readonly InterestManager _interest;
    private readonly TickCharacterPersistence _persistence;
    private readonly ServerMetrics _metrics;
    private readonly ServerOptions _options;
    private readonly ILogger _logger;
    private readonly TickRecorder? _recorder;
    private readonly SavedStates _states;
    private readonly UtcGameDay? _gameDay;
    private readonly ServerTickPipeline _pipeline;
    private readonly ServerTickDriver _driver;
    private readonly TickSessions _tickSessions;
    private readonly PartyReplication _partyReplication;
    private readonly MapGuide _mapGuide;

    private int _started;

    private int _running;

    private int _stopped;

    private CancellationTokenSource? _lifetime;

    private Task? _loop;

    /// <summary>Creates the composed tick host.</summary>
    /// <param name="sessions">The live session registry.</param>
    /// <param name="world">The zone runtime; zones are created through it so the entry gate sees them.</param>
    /// <param name="content">The content the server runs; a queued change goes live at a tick boundary.</param>
    /// <param name="layout">The zones to create and the systems each one schedules.</param>
    /// <param name="interest">The tick-thread interest manager.</param>
    /// <param name="commands">The ordered command queue the session actors write to.</param>
    /// <param name="decoder">The bound gameplay command decoder.</param>
    /// <param name="persistence">The character persistence boundary.</param>
    /// <param name="snapshots">The replication baseline seam.</param>
    /// <param name="clock">The monotonic clock the driver reads.</param>
    /// <param name="metrics">The server metrics recorder.</param>
    /// <param name="options">The server options: rate, interest radius, and shutdown budget.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="ingressOptions">The ingress bounds, or <see langword="null"/> for the defaults.</param>
    /// <param name="flowPolicy">The client-flow policy, or <see langword="null"/> for the default.</param>
    /// <param name="tickMetrics">
    /// The tick recorder, or <see langword="null"/> when the host records no tick meter. Lag, catch-up, and
    /// faulted-tick instruments live on it; the runtime disposes it with the graph.
    /// </param>
    /// <param name="aliasCapacity">
    /// The lifetime alias budget of one observer, or <see langword="null"/> for
    /// <see cref="InterestManager.DefaultAliasCapacity"/>. Aliases are never reused (ADR-057), so this is a
    /// per-session budget rather than a per-tick one.
    /// </param>
    /// <param name="eventBatchCapacity">
    /// The per-type capacity of each zone's whole-tick event batch, or <see langword="null"/> for
    /// <see cref="TickEventAccumulator.DefaultCapacity"/>. A fact the capacity refuses is counted and
    /// surfaced through <see cref="TickResult.EventsDropped"/> instead of growing the tick's memory.
    /// </param>
    /// <param name="presence">
    /// The presence seam a released character is reported to, or <see langword="null"/> for none. The
    /// composition root binds it to the party registry so a disconnected member cannot stay online in the
    /// world-scoped party aggregate.
    /// </param>
    /// <param name="spawnRequests">
    /// The bounded spawn-request queue the session actors enqueue to, or <see langword="null"/> for an
    /// unshared queue that no session can reach.
    /// </param>
    /// <param name="spawner">
    /// The spawn producer the tick thread runs, or <see langword="null"/> for a party-less producer.
    /// </param>
    /// <param name="moduleEvents">
    /// The dispatcher of the game's module events, or <see langword="null"/> when the game adds none.
    /// </param>
    /// <param name="parties">
    /// The world-scoped party registry the host drains for social events and party interest, or
    /// <see langword="null"/> when the host runs no parties.
    /// </param>
    /// <param name="adminTeleports">
    /// The tick-boundary administrative teleport queue, or <see langword="null"/> for an unshared queue.
    /// </param>
    /// <param name="gameDay">The day daily quests see, or <see langword="null"/> to have none.</param>
    /// <param name="recorder">
    /// Records the simulation's inputs on a development server, or <see langword="null"/> to record nothing.
    /// </param>
    /// <param name="variables">The character variables, read for the places players died.</param>
    /// <param name="states">The state that belongs to no entity, captured after every tick.</param>
    /// <param name="claims">
    /// The characters held by sessions, so a lingering one stays while a login loads it, or
    /// <see langword="null"/> when no session claims characters.
    /// </param>
    /// <param name="game">
    /// The game whose components clients are sent, or <see langword="null"/> for the built-in gameplay.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    /// <exception cref="ArgumentException">The declared zone layout is not usable.</exception>
    public TickLoop(
        ISessionManager sessions,
        IWorldRuntime world,
        ContentHost content,
        IZoneLayout layout,
        InterestManager interest,
        ISessionCommandSource commands,
        ICommandMessageDecoder decoder,
        TickCharacterPersistence persistence,
        ISnapshotService snapshots,
        IMonotonicClock clock,
        ServerMetrics metrics,
        IOptions<ServerOptions> options,
        ILoggerFactory loggerFactory,
        ServerIngressOptions? ingressOptions = null,
        SnapshotClientFlowPolicy? flowPolicy = null,
        TickMetrics? tickMetrics = null,
        int? aliasCapacity = null,
        int? eventBatchCapacity = null,
        ISessionPresenceSink? presence = null,
        CharacterSpawnQueue? spawnRequests = null,
        ICharacterSpawner? spawner = null,
        ModuleEventDispatcher? moduleEvents = null,
        PartyRegistry? parties = null,
        AdminTeleportQueue? adminTeleports = null,
        TickRecorder? recorder = null,
        UtcGameDay? gameDay = null,
        CharacterClaims? claims = null,
        VariableStore? variables = null,
        SavedStates? states = null,
        ServerModel? game = null)
    {
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(interest);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ILogger logger = loggerFactory.CreateLogger<TickLoop>();

        var rate = _options.CreateTickRate();
        _ = _options.CreateSnapshotRate();
        var aliases = aliasCapacity ?? InterestManager.DefaultAliasCapacity;
        var eventBatch = eventBatchCapacity ?? TickEventAccumulator.DefaultCapacity;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(aliases, nameof(aliasCapacity));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventBatch, nameof(eventBatchCapacity));

        _sessions = sessions;
        _content = content;
        _interest = interest;
        _recorder = recorder;
        _states = states ?? new SavedStates([]);
        _gameDay = gameDay;
        Func<Tick> lastTick = () => LastTick;

        var sends = new OutboundSends(metrics, logger, lastTick);
        _tickSessions = new TickSessions(sessions);
        Observers = new ObserverDirectory();
        moduleEvents ??= new ModuleEventDispatcher(RpgServer.CreateDefaultGame());
        var router = new EventRouter(sessions, content, _tickSessions, Observers, sends, metrics, moduleEvents);
        _partyReplication = new PartyReplication(world, Observers, parties, router, logger);
        _mapGuide = new MapGuide(world, content, variables, parties, Observers, sends);
        Replicator = new Replicator(
            _tickSessions, Observers, interest, persistence, parties, _partyReplication, _mapGuide,
            flowPolicy ?? SnapshotClientFlowPolicy.Default, game, _options, aliases, metrics, sends, logger);
        Directory = new ZoneDirectory(
            world, content, layout, interest, persistence, snapshots, Replicator, moduleEvents, _options,
            eventBatch, logger);
        var locations = new CharacterLocations();
        Copies = new MapCopySet(
            sessions, world, content, layout, Directory, locations, parties, _options, sends, logger);
        var travel = new ZoneTravelRules(rate);
        var transit = new ZoneTransit(travel, Copies.OpenCopies, world.FindZone);
        var transfers = new ZoneTransfers(
            sessions, world, content, locations, Copies, Replicator, router, travel, transit, logger);
        var teleporter = new AdminTeleporter(
            sessions, world, content, adminTeleports ?? new AdminTeleportQueue(), locations, logger);
        Placement = new PlayerPlacement(
            sessions, world, content, spawnRequests ?? new CharacterSpawnQueue(), spawner ?? new CharacterSpawner(),
            claims, persistence, presence, recorder, Directory, Copies, locations, transfers, teleporter, Observers,
            Replicator, router, _options, lastTick, logger);
        _logger = logger;
        _layout = layout;

        var ingress = new ServerIngress(
            recorder?.Record(commands) ?? commands,
            sessions,
            Directory,
            decoder,
            router,
            rate,
            ingressOptions,
            logger: loggerFactory.CreateLogger<ServerIngress>(),
            keyframes: Replicator,
            protocolErrors: router);

        _pipeline = new ServerTickPipeline(
            ingress,
            Directory,
            snapshots,
            content,
            persistence,
            rate,
            loggerFactory.CreateLogger<ServerTickPipeline>(),
            Replicator,
            router,
            spawnStep: Placement)
        {
            ClockOffset = _options.ClockOffset,
        };

        _driver = new ServerTickDriver(
            this,
            rate,
            clock,
            tickMetrics,
            loggerFactory.CreateLogger<ServerTickDriver>());
    }

    /// <inheritdoc />
    public bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <inheritdoc />
    public Tick LastTick => _driver.LastTick;

    /// <inheritdoc />
    public long FaultedTickCount => _driver.FaultedTickCount;

    /// <inheritdoc />
    public bool IsPaused => _driver.IsPaused;

    /// <inheritdoc />
    public Task PauseAsync(CancellationToken cancellationToken = default) =>
        _driver.PauseAsync(cancellationToken);

    /// <inheritdoc />
    public void Resume() => _driver.Resume();

    /// <inheritdoc />
    public Task<Tick> StepAsync(int ticks, CancellationToken cancellationToken = default) =>
        _driver.StepAsync(ticks, cancellationToken);

    /// <inheritdoc />
    public bool HasFaulted => _driver.HasFaulted;

    /// <inheritdoc />
    public int ObserverCount => Observers.Count;

    /// <summary>The interest manager the tick and the command decoder share.</summary>
    public InterestManager Interest => _interest;

    /// <summary>The hash a recording holds for the current zones and saved states.</summary>
    /// <returns>The hash.</returns>
    public ulong RecordedStateHash() => ZoneStateHash.Compute(Directory.Zones, _states);

    /// <summary>Reads the saved states a recording started with. Call before the server starts.</summary>
    /// <param name="events">The events of the recording.</param>
    /// <exception cref="InvalidOperationException">A recorded state cannot be read.</exception>
    public void RestoreRecordedStates(IEnumerable<RecordingEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        foreach (RecordedState state in events.OfType<RecordedState>())
        {
            if (!_states.TryRead(state.Key, state.Data))
            {
                throw new InvalidOperationException($"The recorded state {state.Key} cannot be read.");
            }
        }
    }

    /// <summary>The zones the server runs.</summary>
    public ZoneDirectory Directory { get; }

    /// <summary>The private map copies that are open.</summary>
    public MapCopySet Copies { get; }

    /// <summary>The characters in the world.</summary>
    public PlayerPlacement Placement { get; }

    /// <summary>What each player sees.</summary>
    public Replicator Replicator { get; }

    /// <summary>The replication state of every observed session.</summary>
    public ObserverDirectory Observers { get; }

    /// <summary>Starts the authoritative tick loop.</summary>
    /// <param name="cancellationToken">Cancels startup.</param>
    /// <returns>A task that completes when the loop is running.</returns>
    /// <exception cref="InvalidOperationException">The host was already stopped; a host is single-use.</exception>
    /// <remarks>
    /// <para>
    /// Starting the host never binds a socket and never creates a zone: a host that composes the graph and
    /// resolves it must not touch the network or the world. The first tick builds the zones once content is
    /// live.
    /// </para>
    /// <para>
    /// <b>Single use.</b> Zones, builders, and interest state are created once and belong to the zones the
    /// world runtime owns. A stop does not rebuild them, and a restarted host would tick a zone map the world
    /// runtime already cleared. A second start after a stop is therefore refused instead of silently
    /// simulating nothing; restarting the server means composing and starting a fresh host.
    /// </para>
    /// </remarks>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new InvalidOperationException(
                "The tick host is single-use: it was stopped, and its zones and builders belong to the world runtime it already released. Compose a fresh host to restart the server.");
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return Task.CompletedTask;
        }

        _lifetime = new CancellationTokenSource();
        Volatile.Write(ref _running, 1);
        _loop = _driver.RunAsync(_lifetime.Token);

        _logger.LogInformation(
            "The authoritative tick started at {Rate} Hz over {ZoneCount} configured zone(s).",
            _options.TickRate,
            _layout.Zones.Count);

        return Task.CompletedTask;
    }

    /// <summary>Stops the authoritative tick loop.</summary>
    /// <param name="cancellationToken">Cancels the wait for the loop.</param>
    /// <returns>A task that completes when the loop has stopped.</returns>
    /// <remarks>
    /// <para>
    /// Stopping the loop does not release the observers: the sessions still have to drain first. The runtime
    /// calls <see cref="ReleaseSessionsAsync"/> after the session drain and before the persistence flush.
    /// </para>
    /// <para>
    /// A stopped host is terminal. The zones it built are owned by the world runtime, which releases them
    /// during the same shutdown, so a later start would tick an empty map; <see cref="StartAsync"/> refuses
    /// it and the runtime refuses to restart too.
    /// </para>
    /// </remarks>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
        {
            return;
        }

        Volatile.Write(ref _stopped, 1);
        Volatile.Write(ref _running, 0);
        _lifetime?.Cancel();

        var loop = _loop;
        _loop = null;
        if (loop is not null)
        {
            // Cancellation is the requested stop; a faulted loop was already recorded by the driver.
            await loop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        _lifetime?.Dispose();
        _lifetime = null;
    }

    /// <summary>Releases every observer, builder ledger, and character binding.</summary>
    /// <param name="cancellationToken">Cancels the release.</param>
    /// <returns>A task that completes when every session is released.</returns>
    /// <remarks>
    /// Called after the session drain so a released session can never be snapshotted, and idempotent so a
    /// second shutdown step does not throw. The per-zone builders keep their own state for the next session;
    /// only the per-session ledgers are released.
    /// </remarks>
    public ValueTask ReleaseSessionsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Placement.ReleaseAll();
        return ValueTask.CompletedTask;
    }

    /// <summary>Flushes the character persistence boundary.</summary>
    /// <param name="timeout">The flush deadline.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when every pending snapshot was written.</returns>
    /// <remarks>This is the only step that awaits storage, and it runs on the host thread, never on the tick.</remarks>
    public Task<bool> FlushPersistenceAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // The zone worlds are cleared after the flush, so return every unpicked ground stack to its owner
        // before the boundary seals; a stop then loses and duplicates nothing.
        _persistence.Ledger.ReturnAllGround();
        return _persistence.Scheduler.FlushAsync(timeout, cancellationToken);
    }

    /// <inheritdoc />
    public TickResult Execute(Tick tick)
    {
        _recorder?.BeginTick(tick, _states);
        // The one place the clock is read for the simulation, so the recording has every day it saw.
        if (_gameDay?.Sample() == true)
        {
            _recorder?.Day(_gameDay.Today);
        }

        if (_content.ApplyChange())
        {
            ReconnectSessions();
        }

        Directory.EnsureZones();
        Placement.PruneClosedSessions();
        _tickSessions.Capture();

        var result = _pipeline.Execute(tick);
        _partyReplication.EmitChanges();
        _partyReplication.UpdateRosters(tick);
        _mapGuide.Update(tick);

        var faulted = _pipeline.FaultedZones;
        for (var index = 0; index < faulted.Count; index++)
        {
            var zone = faulted[index];
            Placement.EvictZone(zone, tick);
            if (Copies.IsCopy(zone))
            {
                // A copy is not rebuilt: the next warp into the map opens a fresh one.
                Copies.CloseCopy(zone);
            }
            else
            {
                Directory.Restart(zone, tick);
            }
        }

        _metrics.CommandsAccepted(result.CommandsAccepted);
        _metrics.CommandsRejected(result.CommandsRejected);
        // Captured here, on the tick thread, for the save loop and the recording.
        _states.Capture();
        _recorder?.EndTick(Directory.Zones, _states);

        return result;
    }

    // Clients learn content when they join, so after a change every session ends and its player joins again.
    private void ReconnectSessions()
    {
        foreach (var actor in _sessions.Sessions)
        {
            actor.RequestAbort(SessionCloseReason.ContentChanged);
        }

        _logger.LogInformation(
            "Content changed to revision {Revision}; every session was disconnected.",
            _content.ContentRevision.Value);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        await ReleaseSessionsAsync(CancellationToken.None).ConfigureAwait(false);
        Replicator.Clear();
    }
}
