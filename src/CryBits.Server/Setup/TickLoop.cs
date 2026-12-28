using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Admin;
using CryBits.Server.Metrics;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Setup;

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
/// <b>Chat audiences.</b> Lines about a place reach only the observers of the zone that emitted them; the
/// others are also offered to every other zone (see <see cref="EventRouter"/>).
/// </para>
/// </remarks>
public sealed class TickLoop : IServerTickHost, ITickHealth, ITickStep, ITickControl, IAsyncDisposable
{
    private readonly ISessionManager _sessions;
    private readonly ContentHost _content;
    private readonly IZoneLayout _layout;
    private readonly TickCharacterPersistence _persistence;
    private readonly ServerMetrics _metrics;
    private readonly ServerOptions _options;
    private readonly ILogger _logger;
    private readonly TickRecorder? _recorder;
    private readonly SavedStates _states;
    private readonly DeletedCharacters? _deletedCharacters;
    private readonly PartyRegistry? _parties;
    private readonly OnlinePlayers? _online;
    private readonly IWorldRuntime _world;
    private readonly UtcGameDay? _gameDay;
    private readonly ServerTickPipeline _pipeline;
    private readonly ServerTickDriver _driver;
    private readonly TickSessions _tickSessions;
    private readonly PartyReplication _partyReplication;
    private readonly MapGuide _mapGuide;
    private readonly ModerationCache? _moderation;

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
    /// <param name="tickMetrics">Lag, catch-up and faulted-tick instruments; the runtime disposes it with the graph.</param>
    /// <param name="presence">Where a released character is reported, or <see langword="null"/> for nowhere.</param>
    /// <param name="spawnRequests">The bounded queue the session actors ask for spawns through.</param>
    /// <param name="spawner">The spawn producer the tick thread runs.</param>
    /// <param name="moduleEvents">The dispatcher of the game's module events.</param>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/> when the host runs no parties.</param>
    /// <param name="adminTeleports">The tick-boundary administrative teleport queue.</param>
    /// <param name="recorder">Records the simulation's inputs, or <see langword="null"/> to record nothing.</param>
    /// <param name="gameDay">The day daily quests see, or <see langword="null"/> to have none.</param>
    /// <param name="claims">The characters held by sessions, or <see langword="null"/> when no session claims them.</param>
    /// <param name="variables">The character variables, read for the places players died, or <see langword="null"/>.</param>
    /// <param name="states">The state that belongs to no entity, captured after every tick.</param>
    /// <param name="game">The game whose components clients are sent.</param>
    /// <param name="tuning">Bounds and policies, or <see langword="null"/> for the defaults.</param>
    /// <param name="deletedCharacters">The characters deleted since the last tick, or <see langword="null"/>.</param>
    /// <param name="online">Where zones look up players of other zones, or <see langword="null"/>.</param>
    /// <param name="staffProfiles">The tick-boundary queue that refreshes online staff profiles, or <see langword="null"/>.</param>
    /// <param name="moderation">The tick-local mute view that advances with each tick, or <see langword="null"/>.</param>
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
        TickMetrics tickMetrics,
        ISessionPresenceSink? presence,
        CharacterSpawnQueue spawnRequests,
        ICharacterSpawner spawner,
        ModuleEventDispatcher moduleEvents,
        PartyRegistry? parties,
        AdminTeleportQueue adminTeleports,
        TickRecorder? recorder,
        UtcGameDay? gameDay,
        CharacterClaims? claims,
        VariableStore? variables,
        SavedStates states,
        ServerModel game,
        TickTuning? tuning = null,
        DeletedCharacters? deletedCharacters = null,
        OnlinePlayers? online = null,
        StaffProfileRefreshQueue? staffProfiles = null,
        ModerationCache? moderation = null
    )
    {
        _moderation = moderation;
        _online = online;
        _world = world;
        _deletedCharacters = deletedCharacters;
        _parties = parties;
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
        ArgumentNullException.ThrowIfNull(tickMetrics);
        ArgumentNullException.ThrowIfNull(spawnRequests);
        ArgumentNullException.ThrowIfNull(spawner);
        ArgumentNullException.ThrowIfNull(moduleEvents);
        ArgumentNullException.ThrowIfNull(adminTeleports);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(game);
        tuning ??= new TickTuning();
        ILogger logger = loggerFactory.CreateLogger<TickLoop>();

        var rate = _options.CreateTickRate();
        _ = _options.CreateSnapshotRate();
        var aliases = tuning.AliasCapacity;
        var eventBatch = tuning.EventBatchCapacity;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(aliases, nameof(tuning));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventBatch, nameof(tuning));

        _sessions = sessions;
        _content = content;
        Interest = interest;
        _recorder = recorder;
        _states = states;
        _gameDay = gameDay;
        Tick GetLastTick() => LastTick;

        var sends = new OutboundSends(metrics, logger, GetLastTick);
        _tickSessions = new TickSessions(sessions);
        Observers = new ObserverDirectory();
        var router = new EventRouter(sessions, content, _tickSessions, Observers, sends, metrics, moduleEvents);
        _partyReplication = new PartyReplication(world, Observers, parties, router, logger);
        _mapGuide = new MapGuide(world, content, variables, parties, Observers, sends);
        Replicator = new Replicator(
            _tickSessions,
            Observers,
            interest,
            persistence,
            parties,
            _partyReplication,
            _mapGuide,
            tuning.FlowPolicy ?? SnapshotClientFlowPolicy.Default,
            game,
            _options,
            aliases,
            metrics,
            sends,
            logger
        );
        var zonePlayers = new ZonePlayers(sessions);
        var zoneReplication = new ZoneReplication(Replicator, Observers, interest, snapshots, router, sessions, sends);
        Directory = new ZoneDirectory(
            world,
            content,
            layout,
            persistence,
            zoneReplication,
            moduleEvents.RegisterCaptures,
            _options,
            eventBatch,
            logger
        );
        var locations = new CharacterLocations();
        Copies = new MapCopySet(
            world,
            content,
            layout,
            Directory,
            locations,
            parties,
            _options,
            zoneReplication,
            logger
        );
        var travel = new ZoneTravelRules(rate);
        var transit = new ZoneTransit(travel, Copies.OpenCopies, world.FindZone);
        var transfers = new ZoneTransfers(
            zonePlayers,
            world,
            content,
            locations,
            Copies,
            zoneReplication,
            travel,
            transit,
            logger
        );
        var teleporter = new AdminTeleporter(zonePlayers, world, content, adminTeleports, locations, travel, logger);
        var profileRefresher = staffProfiles is null
            ? null
            : new StaffProfileRefresher(zonePlayers, world, content, staffProfiles, logger);
        Placement = new PlayerPlacement(
            zonePlayers,
            world,
            content,
            spawnRequests,
            spawner,
            claims,
            persistence,
            presence,
            recorder,
            Directory,
            Copies,
            locations,
            transfers,
            teleporter,
            zoneReplication,
            _options,
            GetLastTick,
            logger,
            profileRefresher
        );
        _logger = logger;
        _layout = layout;

        var ingress = new ServerIngress(
            recorder?.Record(commands) ?? commands,
            sessions,
            Directory,
            decoder,
            router,
            rate,
            tuning.Ingress,
            logger: loggerFactory.CreateLogger<ServerIngress>(),
            keyframes: Replicator,
            protocolErrors: router
        );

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
            spawnStep: Placement,
            shared: states.Undoable
        )
        {
            ClockOffset = _options.ClockOffset,
        };

        _driver = new ServerTickDriver(this, rate, clock, tickMetrics, loggerFactory.CreateLogger<ServerTickDriver>());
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
    public Task PauseAsync(CancellationToken cancellationToken = default) => _driver.PauseAsync(cancellationToken);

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
    public InterestManager Interest { get; }

    /// <summary>The hash a recording holds for the current zones and saved states.</summary>
    /// <returns>The hash.</returns>
    public ulong RecordedStateHash() => ZoneStateHash.Compute(Directory.Zones, _states);

    /// <summary>Reads the saved states a recording started with. Call before the server starts.</summary>
    /// <param name="events">The events of the recording.</param>
    /// <exception cref="InvalidOperationException">A recorded state cannot be read.</exception>
    public void RestoreRecordedStates(IEnumerable<RecordingEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        foreach (var state in events.OfType<RecordedState>())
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
                "The tick host is single-use: it was stopped, and its zones and builders belong to the world runtime it already released. Compose a fresh host to restart the server."
            );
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
            _layout.Zones.Count
        );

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
        if (_lifetime is { } lifetime)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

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
        _moderation?.Advance(tick);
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
        ForgetDeletedCharacters(tick);

        NameOnlinePlayers();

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

    // Zones look up a whisper's recipient here, as they cannot look into each other.
    private void NameOnlinePlayers()
    {
        if (_online is null)
        {
            return;
        }

        _online.Clear();
        foreach (var entry in Observers.Values)
        {
            if (
                _world.FindZone(entry.Zone) is { } zone
                && zone.World.Entities.IsAlive(entry.LocalPlayer)
                && zone.World.Has<PlayerProfile>(entry.LocalPlayer)
            )
            {
                _online.Add(entry.CharacterKey, zone.World.Read<PlayerProfile>(entry.LocalPlayer).Name);
            }
        }
    }

    private void ForgetDeletedCharacters(Tick tick)
    {
        while (_deletedCharacters?.TryTake(out var character) == true)
        {
            _ = _parties?.TryLeave(tick, character, out _);
        }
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
            _content.ContentRevision.Value
        );
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _driver.DisposeAsync().ConfigureAwait(false);
        await ReleaseSessionsAsync(CancellationToken.None).ConfigureAwait(false);
        Replicator.Clear();
    }
}
