using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Common;
using CryBits.Contracts.Death;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Party;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Spawning;
using CryBits.Contracts.Trade;
using CryBits.Contracts.Vitals;
using CryBits.Simulation.Party;
using VisualEffectMoment = CryBits.Content.Definitions.VisualEffectMoment;
using CryBits.Simulation.Variables;
using CryBits.Server.Composition;
using CryBits.Content.Rules;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Server.Admin;
using CryBits.Server.Characters;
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
using CryBits.Contracts.Events;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Ticking;

/// <summary>
/// The composed authoritative tick: ingress, zones, replication, global domain, persistence, and health.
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
public sealed partial class ServerTickHost :
    IServerTickHost,
    ITickHealth,
    ITickStep,
    IReplicationTickStep,
    IEventFanOutStep,
    IZoneTickSource,
    IKeyframeRequestSink,
    IProtocolErrorSink,
    ICommandRejectionSink,
    ICharacterSpawnTickStep,
    ITickControl,
    IAsyncDisposable
{
    /// <summary>A zone that fails this often within <see cref="ZoneFaultWindowSeconds"/> is closed.</summary>
    public const int MaxZoneFaults = 3;

    /// <summary>The window over which zone faults are counted, in seconds of ticks.</summary>
    public const int ZoneFaultWindowSeconds = 300;

    /// <summary>The most visual effects one observer is told about in one tick.</summary>
    public const int MaxVisualCuesPerTick = 32;

    private readonly ISessionManager _sessions;
    private readonly IWorldRuntime _world;
    private readonly ISnapshotService _snapshots;
    private readonly IContentReadiness _content;
    private readonly IServerZoneLayout _layout;
    private readonly InterestManager _interest;
    private readonly TickCharacterPersistence _persistence;
    private readonly ServerMetrics _metrics;
    private readonly ServerOptions _options;
    private readonly int _aliasCapacity;
    private readonly int _eventBatchCapacity;
    private readonly ISessionPresenceSink? _presence;
    private readonly CharacterSpawnQueue _spawnRequests;
    private readonly ICharacterSpawner _spawner;
    private readonly SnapshotClientFlowPolicy _flowPolicy;
    private readonly ILogger<ServerTickHost> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ModuleEventDispatcher? _moduleEvents;
    private readonly PartyRegistry? _parties;
    private readonly Dictionary<SessionId, ulong> _partyRosters = [];
    private readonly VariableStore? _variables;
    private int _partyDroppedChangesSeen;
    private readonly Dictionary<EntityKey, ServerObserverReplication> _observersByKey = [];
    private readonly Dictionary<ulong, PartyRosterSnapshot> _partyRosterCache = [];
    private readonly AdminTeleportQueue _adminTeleports;
    private readonly TickRecorder? _recorder;
    private readonly UtcGameDay? _gameDay;
    private readonly ServerIngress _ingress;
    private readonly ServerTickPipeline _pipeline;
    private readonly ServerTickDriver _driver;
    private readonly ZoneActorIndex _actors = new();
    private readonly Dictionary<SessionId, ServerObserverReplication> _observers = [];
    private readonly Dictionary<ZoneId, SnapshotBuilder> _builders = [];
    private readonly Dictionary<SessionId, byte[]> _keyframeRequests = [];
    private readonly List<SessionId> _releaseScratch = [];
    private readonly List<SessionActor> _sessionScratch = [];
    private readonly List<EntityHandle> _visibleScratch = [];
    private readonly Dictionary<SessionId, SpawnedCharacter> _spawned = [];
    private readonly Dictionary<EntityKey, SpawnedCharacter> _lingering = [];
    private readonly List<Arrival> _arrivals = [];

    // Long enough for the newcomer's and the others' snapshots to be out before the effect.
    private const int ArrivalDelayTicks = 6;

    private readonly record struct Arrival(ZoneId Zone, EntityHandle Who, Position At, long DueTick);
    private readonly HashSet<EntityKey> _unavailableTransferWarnings = [];
    private readonly List<CharacterSpawnTicket> _spawnTickets = [];
    private readonly List<SessionId> _spawnScratch = [];
    private readonly List<EntityKey> _lingeringScratch = [];

    private readonly Func<Guid, bool> _isClaimed;
    private SessionActor[] _tickSessions = [];
    private int _tickSessionCount;

    private readonly Dictionary<ZoneId, ZoneFaults> _faults = [];

    private ZoneTickRegistry _zones = new([]);
    private int _fanOutFaultFlag;
    private bool _zonesBuilt;
    private int _started;
    private int _running;
    private int _stopped;
    private CancellationTokenSource? _lifetime;
    private Task? _loop;

    /// <summary>Creates the composed tick host.</summary>
    /// <param name="sessions">The live session registry.</param>
    /// <param name="world">The zone runtime; zones are created through it so the entry gate sees them.</param>
    /// <param name="content">The live content source a zone is created against.</param>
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
    /// <param name="global">The cross-zone domain step, or <see langword="null"/> for none.</param>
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
    /// <param name="claims">
    /// The characters held by sessions, so a lingering one stays while a login loads it, or
    /// <see langword="null"/> when no session claims characters.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    /// <exception cref="ArgumentException">The declared zone layout is not usable.</exception>
    public ServerTickHost(
        ISessionManager sessions,
        IWorldRuntime world,
        IContentReadiness content,
        IServerZoneLayout layout,
        InterestManager interest,
        ISessionCommandSource commands,
        ICommandMessageDecoder decoder,
        TickCharacterPersistence persistence,
        ISnapshotService snapshots,
        IMonotonicClock clock,
        ServerMetrics metrics,
        IOptions<ServerOptions> options,
        ILoggerFactory loggerFactory,
        IGlobalDomainStep? global = null,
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
        VariableStore? variables = null)
    {
        _variables = variables;
        _isClaimed = claims is null ? static _ => false : claims.IsClaimed;
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
        _interest = interest ?? throw new ArgumentNullException(nameof(interest));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _logger = loggerFactory.CreateLogger<ServerTickHost>();

        var rate = _options.CreateTickRate();
        _ = _options.CreateSnapshotRate();
        _aliasCapacity = aliasCapacity ?? InterestManager.DefaultAliasCapacity;
        _eventBatchCapacity = eventBatchCapacity ?? TickEventAccumulator.DefaultCapacity;
        _presence = presence;
        _spawnRequests = spawnRequests ?? new CharacterSpawnQueue();
        _spawner = spawner ?? new CharacterSpawner();
        _moduleEvents = moduleEvents;
        _parties = parties;
        _recorder = recorder;
        _gameDay = gameDay;
        _adminTeleports = adminTeleports ?? new AdminTeleportQueue();
        _flowPolicy = flowPolicy ?? SnapshotClientFlowPolicy.Default;

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_aliasCapacity, nameof(aliasCapacity));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_eventBatchCapacity, nameof(eventBatchCapacity));

        // A zone without a builder would create a bare world with no component registry, and the entry gate
        // would still admit a client because the zone exists. Fail at composition, not at the first tick.
        ValidateLayout(_layout);

        _ingress = new ServerIngress(
            recorder?.Record(commands) ?? commands,
            sessions,
            this,
            decoder,
            this,
            rate,
            ingressOptions,
            logger: loggerFactory.CreateLogger<ServerIngress>(),
            keyframes: this,
            protocolErrors: this);

        _pipeline = new ServerTickPipeline(
            _ingress,
            this,
            global ?? NoGlobalDomainStep.Instance,
            snapshots,
            content,
            persistence,
            rate,
            loggerFactory.CreateLogger<ServerTickPipeline>(),
            this,
            this,
            spawnStep: this)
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

    /// <summary>The number of observers the tick currently replicates.</summary>
    public int ObserverCount => _observers.Count;

    /// <summary>The interest manager the tick and the command decoder share.</summary>
    public InterestManager Interest => _interest;

    /// <summary>The number of zones the host created, or zero before live content existed.</summary>
    public int ZoneCount => _zones.Zones.Count;

    /// <inheritdoc />
    public IReadOnlyList<ZoneTickPlan> Zones => _zones.Zones;

    /// <inheritdoc />
    public bool HasFaulted => _driver.HasFaulted;

    /// <inheritdoc />
    public bool TryGet(ZoneId zone, out ZoneTickPlan plan) => _zones.TryGet(zone, out plan);

    /// <summary>Returns the per-observer event emitter of a session.</summary>
    /// <param name="session">The session identity.</param>
    /// <param name="emitter">The emitter when the session is replicated.</param>
    /// <returns><see langword="true"/> when the session has an observer.</returns>
    public bool TryGetEmitter(SessionId session, out GameplayEventEmitter emitter)
    {
        if (_observers.TryGetValue(session, out var entry))
        {
            emitter = entry.Emitter;
            return true;
        }

        emitter = null!;
        return false;
    }

    /// <summary>Returns the snapshot builder of a zone.</summary>
    /// <param name="zone">The zone identity.</param>
    /// <param name="builder">The zone's builder when it exists.</param>
    /// <returns><see langword="true"/> when the zone was created.</returns>
    public bool TryGetBuilder(ZoneId zone, out SnapshotBuilder builder) => _builders.TryGetValue(zone, out builder!);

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

        if (_observers.Count > 0)
        {
            _releaseScratch.Clear();
            foreach (var session in _observers.Keys)
            {
                _releaseScratch.Add(session);
            }

            for (var index = 0; index < _releaseScratch.Count; index++)
            {
                ReleaseObserver(_releaseScratch[index]);
            }

            _releaseScratch.Clear();
        }

        // A request for a session that never registered an observer still has to be dropped.
        _keyframeRequests.Clear();
        ReleaseAllSpawns();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Runs on the tick thread before ingress and any zone system. Closed or draining sessions are removed
    /// from every zone first, then pending spawn requests are materialized; every result is delivered as an
    /// immutable message to the session inbox.
    /// </remarks>
    public void ExecuteSpawnRequests(Tick tick)
    {
        PruneReleasedSpawns(tick);
        ApplyAdminTeleports(tick);
        TransferWarped(tick);
        // After the transfers, so a copy runs one tick with the leaver on its way out and cancels its trade.
        ExpelFromCopies();
        CloseEmptyCopies(tick);

        _spawnTickets.Clear();
        var count = _spawnRequests.Drain(_spawnTickets);

        for (var index = 0; index < count; index++)
        {
            SpawnOne(_spawnTickets[index], tick);
        }

        _spawnTickets.Clear();
    }

    /// <summary>
    /// Applies queued administrative teleports at the tick boundary.
    /// </summary>
    /// <remarks>
    /// A same-zone teleport validates collision and rewrites the authoritative position and spatial index
    /// immediately. A cross-zone teleport writes a committed <see cref="ZoneTransfer"/> so the ordinary
    /// transfer path copies the character between zones and keeps the observer, persistence binding and
    /// spatial index consistent. An invalid destination leaves the character where it is and is logged.
    /// </remarks>
    private void ApplyAdminTeleports(Tick tick)
    {
        var pending = _adminTeleports.Drain();
        if (pending.Length == 0)
        {
            return;
        }

        var content = _content.Snapshot;
        if (content is null)
        {
            _logger.LogWarning(
                "Dropped {Count} admin teleport request(s) at tick {Tick} because no live content is published.",
                pending.Length,
                tick.Value);
            return;
        }

        foreach (var request in pending)
        {
            SessionId? foundSession = null;
            var spawned = default(SpawnedCharacter);
            foreach (var pair in _spawned)
            {
                if (!_sessions.TryGet(pair.Key, out var actor)
                    || actor.HasDisconnected
                    || actor.State != SessionState.Active
                    || actor.CharacterId != request.CharacterId
                    || actor.AccountId != request.AccountId)
                {
                    continue;
                }

                foundSession = pair.Key;
                spawned = pair.Value;
                break;
            }

            if (foundSession is not { } session
                || _world.FindZone(spawned.Zone) is not { } source
                || !source.World.Entities.IsAlive(spawned.Handle))
            {
                _logger.LogDebug(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: the character is not active in a simulated zone.",
                    request.CharacterId,
                    tick.Value);
                continue;
            }

            if (!content.Maps.TryGet(request.Map, out var targetMap))
            {
                _logger.LogWarning(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: map {MapId} is not part of the live content.",
                    request.CharacterId,
                    tick.Value,
                    request.Map.Value);
                continue;
            }

            var targetZone = targetMap.Definition.Zone;
            if (_world.FindZone(targetZone) is null)
            {
                _logger.LogWarning(
                    "Admin teleport of character {CharacterId} skipped at tick {Tick}: zone {ZoneId} is not simulated.",
                    request.CharacterId,
                    tick.Value,
                    targetZone);
                continue;
            }

            if (targetMap.Definition.Copy.IsShared
                ? source.CopyOf.IsEmpty && targetZone == source.Id
                : source.CopyOf == request.Map)
            {
                var current = source.World.Read<Position>(spawned.Handle);
                var destination = new Position(
                    request.Map,
                    request.Tile.ToWorldCenter(),
                    current.Facing);
                if (!FreeMovementKernel.Fits(
                        new MapWalls(new MapCatalogCollision(content.Maps), request.Map),
                        destination.World,
                        CharacterBody.Box))
                {
                    _logger.LogWarning(
                        "Admin teleport of character {CharacterId} skipped at tick {Tick}: destination tile {Tile} on map {MapId} is blocked.",
                        request.CharacterId,
                        tick.Value,
                        request.Tile,
                        request.Map.Value);
                    continue;
                }

                if (!source.World.Has<MovementState>(spawned.Handle)
                    || !source.World.Has<AttackState>(spawned.Handle))
                {
                    _logger.LogWarning(
                        "Admin teleport of character {CharacterId} skipped at tick {Tick}: the character is missing movement or combat state.",
                        request.CharacterId,
                        tick.Value);
                    continue;
                }

                var originalMovement = source.World.Read<MovementState>(spawned.Handle);
                var originalCombat = source.World.Read<AttackState>(spawned.Handle);
                var spatialRemoved = false;
                var spatialAdded = false;
                try
                {
                    source.Spatial.Remove(spawned.Handle);
                    spatialRemoved = true;

                    using (var position = source.World.Write<Position>(spawned.Handle))
                    {
                        position.Value = destination;
                    }

                    using (var movement = source.World.Write<MovementState>(spawned.Handle))
                    {
                        movement.Value = new MovementState(0, movement.Value.Mode, 0, Moving: false);
                    }

                    using (var combat = source.World.Write<AttackState>(spawned.Handle))
                    {
                        combat.Value = new AttackState(
                            EntityHandle.None,
                            0,
                            content.Rules.Combat.AttackCooldownTicks);
                    }

                    source.Spatial.Add(spawned.Handle, destination, collidable: false);
                    spatialAdded = true;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    RollbackSameZoneTeleport(
                        source,
                        spawned.Handle,
                        current,
                        originalMovement,
                        originalCombat,
                        spatialRemoved,
                        spatialAdded,
                        exception,
                        request.CharacterId,
                        tick.Value);
                }

                continue;
            }

            // Cross-zone: reuse the transfer path with a committed state, which skips the authored-warp
            // requirement and moves the entity when TransferWarped runs later in this same tick.
            using (var transfer = source.World.Write<ZoneTransfer>(spawned.Handle))
            {
                transfer.Value = new ZoneTransfer(
                    targetZone,
                    request.Map,
                    request.Tile,
                    TransferState.Committed);
            }

            _ = session;
        }
    }

    /// <summary>Restores a same-zone admin teleport that failed after mutating components or the spatial index.</summary>
    private void RollbackSameZoneTeleport(
        CryBits.Simulation.Zones.ZoneState zone,
        EntityHandle handle,
        Position originalPosition,
        MovementState originalMovement,
        AttackState originalCombat,
        bool spatialRemoved,
        bool spatialAdded,
        Exception source,
        Guid characterId,
        long tick)
    {
        try
        {
            if (zone.World.Entities.IsAlive(handle))
            {
                using (var position = zone.World.Write<Position>(handle))
                {
                    position.Value = originalPosition;
                }

                using (var movement = zone.World.Write<MovementState>(handle))
                {
                    movement.Value = originalMovement;
                }

                using (var combat = zone.World.Write<AttackState>(handle))
                {
                    combat.Value = originalCombat;
                }
            }
        }
        catch (Exception rollback) when (rollback is not OutOfMemoryException)
        {
            _logger.LogError(
                rollback,
                "Rolling back the admin teleport components of character {CharacterId} at tick {Tick} failed.",
                characterId,
                tick);
        }

        if (!spatialRemoved)
        {
            _logger.LogWarning(
                source,
                "Admin teleport of character {CharacterId} at tick {Tick} failed; the character stays in its source position.",
                characterId,
                tick);
            return;
        }

        try
        {
            if (spatialAdded)
            {
                zone.Spatial.Remove(handle);
            }

            zone.Spatial.Add(handle, originalPosition, collidable: false);
        }
        catch (Exception rollback) when (rollback is not OutOfMemoryException)
        {
            _logger.LogError(
                rollback,
                "Restoring the spatial entry of character {CharacterId} after a failed admin teleport at tick {Tick} failed.",
                characterId,
                tick);
        }

        _logger.LogWarning(
            source,
            "Admin teleport of character {CharacterId} at tick {Tick} failed; the character was restored to its source position.",
            characterId,
            tick);
    }

    /// <summary>
    /// Moves every character that stepped on a warp or requested a cross-zone respawn to its target zone,
    /// between ticks, so it is always in exactly one place. A target whose zone or content is not available
    /// yet keeps the request pending and warns once; a request that names an invalid destination is cleared.
    /// </summary>
    private void TransferWarped(Tick tick)
    {
        _spawnScratch.Clear();
        foreach (var pair in _spawned)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone
                && zone.World.Entities.IsAlive(pair.Value.Handle)
                && zone.World.Has<ZoneTransfer>(pair.Value.Handle)
                && zone.World.Read<ZoneTransfer>(pair.Value.Handle).HasTarget)
            {
                _spawnScratch.Add(pair.Key);
            }
            else
            {
                _unavailableTransferWarnings.Remove(pair.Value.Key);
            }
        }

        _spawnScratch.Sort(static (left, right) => left.Value.CompareTo(right.Value));

        foreach (var session in _spawnScratch)
        {
            Transfer(session, _spawned[session], tick);
        }

        _spawnScratch.Clear();

        // A character without a session travels too: its respawn may be in another zone.
        _lingeringScratch.Clear();
        foreach (var pair in _lingering)
        {
            if (_world.FindZone(pair.Value.Zone) is { } zone
                && zone.World.Entities.IsAlive(pair.Value.Handle)
                && zone.World.Has<ZoneTransfer>(pair.Value.Handle)
                && zone.World.Read<ZoneTransfer>(pair.Value.Handle).HasTarget)
            {
                _lingeringScratch.Add(pair.Key);
            }
        }

        _lingeringScratch.Sort(static (left, right) => left.Value.CompareTo(right.Value));

        foreach (var key in _lingeringScratch)
        {
            Transfer(null, _lingering[key], tick);
        }

        _lingeringScratch.Clear();
    }

    /// <summary>Finds the authored warp, tile or area, under the entity to the exact target the component names.</summary>
    private static bool TryFindWarp(
        ContentSnapshot content,
        in Position from,
        in ZoneTransfer transfer,
        out Direction facing)
    {
        facing = from.Facing;

        if (!content.Maps.TryGet(from.Map, out var sourceMap))
        {
            return false;
        }

        foreach (var warp in sourceMap.Definition.Warps)
        {
            if (warp.From == from.Tile
                && warp.Target.Map == transfer.TargetMap
                && warp.Target.Position == transfer.TargetPosition)
            {
                facing = warp.Target.Facing;
                return true;
            }
        }

        foreach (var area in sourceMap.Definition.Areas)
        {
            if (area.Warp is { } target
                && area.Kind == MapAreaKind.Warp
                && area.Rect.Contains(from.World)
                && target.Map == transfer.TargetMap
                && target.Position == transfer.TargetPosition)
            {
                facing = target.Facing;
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the entity is a dead player whose respawn tick has arrived.</summary>
    private static bool IsPlayerRespawnPending(CryBits.Simulation.Ecs.World world, EntityHandle handle, Tick tick)
    {
        if (!world.Has<PlayerProfile>(handle)
            || !world.Has<VitalPools>(handle)
            || !world.Read<VitalPools>(handle).IsDead
            || !world.Has<Spawn>(handle))
        {
            return false;
        }

        var spawn = world.Read<Spawn>(handle);
        return spawn.RespawnAtTick != 0 && spawn.RespawnAtTick <= tick.Value;
    }

    /// <summary>
    /// Resolves a pending respawn's destination from the class start in pinned content, never from the
    /// warp table: the class start tile or one of its four cardinal neighbours is the only valid target.
    /// </summary>
    private static bool TryResolveRespawnDestination(
        ContentSnapshot content,
        in PlayerProfile profile,
        in Spawn ledger,
        in ZoneTransfer transfer,
        out Position destination)
    {
        destination = default;
        if (!content.Definitions.Classes.TryGet(profile.Class, out var classDefinition))
        {
            return false;
        }

        var place = DeathPenalty.RecordedPlace(content.Maps, classDefinition, ledger.SpawnMap, ledger.SpawnTile);
        if (place.Map != transfer.TargetMap || !IsRespawnTile(place.Position, transfer.TargetPosition))
        {
            return false;
        }

        destination = new Position(place.Map, transfer.TargetPosition.ToWorldCenter(), place.Facing);
        return true;
    }

    /// <summary>Whether a respawn tile is the preferred start or one of its cardinal neighbours.</summary>
    private static bool IsRespawnTile(TilePosition start, TilePosition tile)
    {
        if (tile == start)
        {
            return true;
        }

        long dx = (long)tile.X - start.X;
        long dy = (long)tile.Y - start.Y;
        return (dx == 0 && (dy == 1 || dy == -1)) || (dy == 0 && (dx == 1 || dx == -1));
    }

    /// <summary>Logs an unavailable destination once per entity while its request stays pending.</summary>
    private void WarnUnavailableTransfer(EntityKey key, in ZoneTransfer transfer)
    {
        if (!_unavailableTransferWarnings.Add(key))
        {
            return;
        }

        _logger.LogWarning(
            "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the target zone or content is not ready, so the request stays pending.",
            key,
            transfer.TargetMap,
            transfer.TargetZone);
    }

    /// <summary>Clears a resolved or rejected pending transfer from the source zone.</summary>
    private static void ClearTransfer(ZoneState source, EntityHandle handle)
    {
        using var clear = source.World.Write<ZoneTransfer>(handle);
        clear.Value = default;
    }

    private void Transfer(SessionId? session, SpawnedCharacter spawned, Tick tick)
    {
        var source = _world.FindZone(spawned.Zone)!;
        var transfer = source.World.Read<ZoneTransfer>(spawned.Handle);

        var content = _content.Snapshot;
        if (content is null
            || !_content.IsContentReady
            || content.Revision != _content.ContentRevision)
        {
            WarnUnavailableTransfer(spawned.Key, transfer);
            return;
        }

        SessionActor? actor = null;
        if (session is { } owner && !_sessions.TryGet(owner, out actor))
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the session is not available.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        if (!content.Maps.TryGet(transfer.TargetMap, out var targetMap)
            || targetMap.Definition.Zone != transfer.TargetZone)
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the map does not belong to that zone.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        var from = source.World.Read<Position>(spawned.Handle);
        Position destination;
        if (transfer.State == TransferState.Committed)
        {
            // A committed transfer is an administrative teleport or a warp effect: it names its destination
            // directly instead of requiring an authored warp edge at the source tile.
            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), from.Facing);
        }
        else if (IsPlayerRespawnPending(source.World, spawned.Handle, tick))
        {
            if (!TryResolveRespawnDestination(
                    content,
                    source.World.Read<PlayerProfile>(spawned.Handle),
                    source.World.Read<Spawn>(spawned.Handle),
                    transfer,
                    out destination))
            {
                ClearTransfer(source, spawned.Handle);
                _logger.LogWarning(
                    "Entity {EntityKey} cannot respawn on map {MapId} in zone {ZoneId}; the pending respawn does not match the return place.",
                    spawned.Key,
                    transfer.TargetMap,
                    transfer.TargetZone);
                return;
            }
        }
        else
        {
            if (!TryFindWarp(content, from, transfer, out Direction facing))
            {
                ClearTransfer(source, spawned.Handle);
                _logger.LogWarning(
                    "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; no warp leads from map {SourceMap} tile {Tile} to that destination.",
                    spawned.Key,
                    transfer.TargetMap,
                    transfer.TargetZone,
                    from.Map,
                    from.Tile);
                return;
            }

            destination = new Position(transfer.TargetMap, transfer.TargetPosition.ToWorldCenter(), facing);
        }

        if (!FreeMovementKernel.Fits(
                new MapWalls(new MapCatalogCollision(content.Maps), transfer.TargetMap),
                destination.World,
                CharacterBody.Box))
        {
            ClearTransfer(source, spawned.Handle);
            _logger.LogWarning(
                "Entity {EntityKey} cannot enter map {MapId} in zone {ZoneId}; the destination is blocked.",
                spawned.Key,
                transfer.TargetMap,
                transfer.TargetZone);
            return;
        }

        var copied = !targetMap.Definition.Copy.IsShared;
        var target = copied
            ? FindOrOpenCopy(content, targetMap.Definition, spawned.Key)
            : _world.FindZone(transfer.TargetZone);
        if (target is null && copied)
        {
            ClearTransfer(source, spawned.Handle);
            if (session is { } refused)
            {
                Notify(refused, content, "rpg.copy.full", "That place is full right now. Try again soon.");
            }

            return;
        }

        if (target is null || ReferenceEquals(target, source))
        {
            WarnUnavailableTransfer(spawned.Key, transfer);
            return;
        }

        _unavailableTransferWarnings.Remove(spawned.Key);
        ClearTransfer(source, spawned.Handle);
        var structuralStart = target.World.Changes.StructuralChanges.Length;
        var revisionStart = target.World.Revision;
        EntityHandle handle;
        try
        {
            handle = source.World.CopyTo(spawned.Handle, target.World);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogWarning(
                exception,
                "Entity {EntityKey} could not be copied to zone {ZoneId}; the character stays in its source zone.",
                spawned.Key,
                transfer.TargetZone);
            return;
        }

        var indexed = false;
        try
        {
            using (var write = target.World.Write<Position>(handle))
            {
                write.Value = destination;
            }

            // These name entities and places of the zone that was left.
            using (var write = target.World.Write<MovementState>(handle))
            {
                write.Value = new MovementState(0, write.Value.Mode, 0, Moving: false);
            }

            using (var write = target.World.Write<AttackState>(handle))
            {
                // A door does not end a fight, and the new place gives a moment of protection.
                var left = write.Value;
                write.Value = new AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCooldownTicks)
                {
                    FightUntilTick = left.FightUntilTick,
                    AggressionTick = left.AggressionTick,
                    ProtectedUntilTick = tick.Value
                        + ((long)content.Rules.FairPlay.ProtectionSeconds * _options.TickRate),
                };
            }

            using (var write = target.World.Write<ShopSession>(handle))
            {
                write.Value = default;
            }

            target.Spatial.Add(handle, destination, collidable: false);
            indexed = true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (indexed)
            {
                target.Spatial.Remove(handle);
            }

            target.World.RollbackSpawn(handle, structuralStart, revisionStart);
            _logger.LogWarning(
                exception,
                "Entity {EntityKey} could not be prepared in zone {ZoneId}; the target copy was rolled back and the character stays in its source zone.",
                spawned.Key,
                transfer.TargetZone);
            return;
        }

        source.Spatial.Remove(spawned.Handle);
        _ = source.World.Destroy(spawned.Handle);

        var moved = new SpawnedCharacter(target.Id, spawned.Key, handle);
        if (session is not { } id || actor is null)
        {
            _lingering[spawned.Key] = moved;
            return;
        }

        _spawned[id] = moved;
        _arrivals.Add(new Arrival(target.Id, handle, destination, tick.Value + ArrivalDelayTicks));

        // The observer leaves with its aliases; replication registers it again in the new zone and the
        // client gets a full snapshot. The persistence binding stays: it is the same character.
        if (_observers.Remove(id, out var detached))
        {
            RemoveObserverKey(detached);
        }

        _keyframeRequests.Remove(id);
        _partyRosters.Remove(id);
        // The map marks told stay remembered: the client still holds them, so a new place with none must say so.
        _ = _interest.UnregisterObserver(id);
        ReleaseBuilders(id);
        actor.Observer.EnterZone(target.Id);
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
        _recorder?.BeginTick(tick);
        // The one place the clock is read for the simulation, so the recording has every day it saw.
        if (_gameDay?.Sample() == true)
        {
            _recorder?.Day(_gameDay.Today);
        }

        EnsureZones();
        PruneClosedSessions();
        SnapshotTickSessions();

        var result = _pipeline.Execute(tick);
        EmitPartyChanges();
        UpdatePartyRosters(tick);
        UpdateMapMarks(tick);

        var faulted = _pipeline.FaultedZones;
        for (var index = 0; index < faulted.Count; index++)
        {
            RestartFaultedZone(faulted[index], tick);
        }

        _metrics.CommandsAccepted(result.CommandsAccepted);
        _metrics.CommandsRejected(result.CommandsRejected);
        _recorder?.EndTick(_zones.Zones);

        return result;
    }

    /// <inheritdoc />
    public void Replicate(ZoneTickPlan plan, Tick tick)
    {
        if (!_builders.TryGetValue(plan.Zone.Id, out var builder) || !IsSnapshotTick(tick))
        {
            return;
        }

        _actors.BeginTick(tick);
        var count = SnapshotZoneSessions(plan.Zone.Id);

        for (var index = 0; index < count; index++)
        {
            ReplicateObserver(builder, plan, _sessionScratch[index], tick);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The zone's whole-tick batch is drained once, after the zone committed its tick and after its
    /// replication pass refreshed the observer alias tables. Observers are visited in ascending session
    /// order, so two hosts that simulate the same tick frame the same bytes in the same order.
    /// </para>
    /// <para>
    /// Every fact is offered to every observer of the zone exactly once. A fact whose subject has no alias in
    /// one observer's table is skipped by the emitter, never encoded with a foreign alias (ADR-057): the
    /// observer either sees the entity's snapshot and its alias, or it does not receive the fact. A private
    /// chat line is not offered at all to an observer that is neither its addressee nor its sender.
    /// </para>
    /// <para>
    /// One observer's failure does not abort the tick and does not starve the others: the emission of that
    /// observer stops, the rest still run, and the fault is reported through
    /// <see cref="EventFanOutResult.Faulted"/> and the metrics.
    /// </para>
    /// <para>
    /// <b>Fault symmetry.</b> A send can fail in three shapes and they are classified the same way: the
    /// emitter throws synchronously, the emitter returns a faulted <see cref="ValueTask"/>, or the failure
    /// surfaces only when the pending send completes. All three count one fan-out fault and log at error
    /// level; cancellation is not a fault, because it belongs to a closing session. The two synchronous
    /// shapes mark <em>this</em> tick faulted. A failure that completes later cannot, because the tick never
    /// waits for a client's queue, so it is latched and reported by the next fan-out of any zone.
    /// </para>
    /// </remarks>
    public EventFanOutResult FanOut(ZoneTickPlan plan, Tick tick)
    {
        ShowArrivals(plan, tick);

        var batch = plan.EventBatch;
        if (batch is null)
        {
            return default;
        }

        // A fault that completed after the previous fan-out returned belongs to the next result, so it is
        // surfaced instead of being reduced to a metric nobody reads.
        var faulted = Interlocked.Exchange(ref _fanOutFaultFlag, 0) != 0;

        var consumed = batch.Count;
        var dropped = batch.DroppedCount;

        _metrics.EventsDropped(dropped);

        if (consumed == 0)
        {
            return new EventFanOutResult(0, dropped, faulted);
        }

        _metrics.EventsConsumed(consumed);

        var count = SnapshotZoneSessions(plan.Zone.Id);

        for (var index = 0; index < count; index++)
        {
            var actor = _sessionScratch[index];

            if (actor.State != SessionState.Active
                || actor.HasDisconnected
                || !_observers.TryGetValue(actor.Id, out var entry)
                || entry.Zone != plan.Zone.Id)
            {
                // The session has no observer in this zone yet, or it belongs to another zone: it has no
                // alias table to resolve the facts against, so it must not receive them.
                continue;
            }

            try
            {
                EmitBatch(entry, batch, tick);
            }
            catch (OperationCanceledException)
            {
                // A cancelled send belongs to a closing session, not to the fan-out: the observer is skipped
                // and the remaining observers still receive theirs.
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                ReportEmissionFault(exception, actor.Id, plan.Zone.Id, tick);
            }
        }

        // A synchronous failure of any observer — a throwing send or a faulted ValueTask — is picked up here,
        // so it marks the tick that produced the fact. A failure that surfaced while that tick was running is
        // reported by this drain; one that completes later is reported by the next one.
        faulted |= Interlocked.Exchange(ref _fanOutFaultFlag, 0) != 0;

        return new EventFanOutResult(consumed, dropped, faulted);
    }

    // A door to another zone raises no event of the simulation, so the host shows who came through it.
    private void ShowArrivals(ZoneTickPlan plan, Tick tick)
    {
        for (var index = _arrivals.Count - 1; index >= 0; index--)
        {
            var arrival = _arrivals[index];
            if (arrival.Zone != plan.Zone.Id || tick.Value < arrival.DueTick)
            {
                continue;
            }

            _arrivals.RemoveAt(index);
            if (!plan.Zone.World.Entities.IsAlive(arrival.Who))
            {
                continue;
            }

            var count = SnapshotZoneSessions(plan.Zone.Id);
            if (_content.Snapshot is not { } content)
            {
                continue;
            }

            foreach (var effect in content.Definitions.VisualEffects.Items)
            {
                if (effect.Moment != VisualEffectMoment.Appear)
                {
                    continue;
                }

                var fact = new VisualCueEvent(
                    arrival.Who, effect.Id, arrival.At.Map, arrival.At.World, tick, arrival.Who);
                for (var session = 0; session < count; session++)
                {
                    if (_observers.TryGetValue(_sessionScratch[session].Id, out var entry)
                        && entry.Zone == plan.Zone.Id)
                    {
                        SendEvent(entry, entry.Emitter.EmitAsync(fact));
                    }
                }
            }
        }
    }

    /// <summary>Offers every type's facts of one tick to one observer, in batch order.</summary>
    /// <param name="entry">The observer whose alias table resolves the payloads.</param>
    /// <param name="batch">The zone's whole-tick batch.</param>
    /// <param name="tick">The authoritative tick the facts belong to.</param>
    /// <remarks>
    /// Emission order inside a type is the emission order of the phase that produced it, and the type order
    /// is fixed by this method, so the frames a session receives are a function of the tick only. Every
    /// emitter call is observed instead of awaited: the tick never blocks on a client's queue.
    /// </remarks>
    private void EmitBatch(ServerObserverReplication entry, TickEventAccumulator batch, Tick tick)
    {
        // A rejection is not a broadcast: only the player whose command was refused hears of it.
        var rejections = batch.Read<CommandRejectedEvent>();
        for (var index = 0; index < rejections.Length; index++)
        {
            if (rejections[index].Actor == entry.LocalPlayer)
            {
                SendEvent(entry, entry.Emitter.EmitAsync(rejections[index]));
            }
        }

        var chat = batch.Read<ChatMessageEvent>();
        for (var index = 0; index < chat.Length; index++)
        {
            EmitFact(entry, chat[index]);
        }

        var damage = batch.Read<DamageDealtEvent>();
        for (var index = 0; index < damage.Length; index++)
        {
            EmitFact(entry, damage[index]);
        }

        // Bounded per observer, so a crowd of effects cannot fill the reliable channel.
        var visuals = batch.Read<VisualCueEvent>();
        var sent = 0;
        for (var index = 0; index < visuals.Length && sent < MaxVisualCuesPerTick; index++)
        {
            if (entry.Emitter.Shows(visuals[index]))
            {
                SendEvent(entry, entry.Emitter.EmitAsync(visuals[index]));
                sent++;
            }
        }

        var died = batch.Read<EntityDiedEvent>();
        for (var index = 0; index < died.Length; index++)
        {
            EmitFact(entry, died[index]);
        }

        var respawned = batch.Read<EntityRespawnedEvent>();
        for (var index = 0; index < respawned.Length; index++)
        {
            EmitFact(entry, respawned[index]);
        }

        var experience = batch.Read<ExperienceAwardedEvent>();
        for (var index = 0; index < experience.Length; index++)
        {
            EmitFact(entry, experience[index]);
        }

        var levelUp = batch.Read<LevelUpEvent>();
        for (var index = 0; index < levelUp.Length; index++)
        {
            EmitFact(entry, levelUp[index]);
        }

        var itemUsed = batch.Read<ItemUsedEvent>();
        for (var index = 0; index < itemUsed.Length; index++)
        {
            EmitFact(entry, itemUsed[index]);
        }

        var equipped = batch.Read<ItemEquippedEvent>();
        for (var index = 0; index < equipped.Length; index++)
        {
            EmitFact(entry, equipped[index]);
        }

        var unequipped = batch.Read<ItemUnequippedEvent>();
        for (var index = 0; index < unequipped.Length; index++)
        {
            EmitFact(entry, unequipped[index]);
        }

        var dropped = batch.Read<ItemDroppedEvent>();
        for (var index = 0; index < dropped.Length; index++)
        {
            EmitFact(entry, dropped[index]);
        }

        var pickedUp = batch.Read<ItemPickedUpEvent>();
        for (var index = 0; index < pickedUp.Length; index++)
        {
            EmitFact(entry, pickedUp[index]);
        }

        // The shop window concerns only the player who asked.
        var opened = batch.Read<ShopOpenedEvent>();
        for (var index = 0; index < opened.Length; index++)
        {
            if (opened[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, opened[index]);
            }
        }

        var closed = batch.Read<ShopClosedEvent>();
        for (var index = 0; index < closed.Length; index++)
        {
            if (closed[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, closed[index]);
            }
        }

        // A conversation concerns only the player it is held with.
        var cues = batch.Read<EventCueEvent>();
        for (var index = 0; index < cues.Length; index++)
        {
            if (cues[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, cues[index]);
            }
        }

        var dialogueShown = batch.Read<DialogueShownEvent>();
        for (var index = 0; index < dialogueShown.Length; index++)
        {
            if (dialogueShown[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, dialogueShown[index]);
            }
        }

        var dialogueClosed = batch.Read<DialogueClosedEvent>();
        for (var index = 0; index < dialogueClosed.Length; index++)
        {
            if (dialogueClosed[index].Entity == entry.LocalPlayer)
            {
                EmitFact(entry, dialogueClosed[index]);
            }
        }

        var purchased = batch.Read<ShopPurchaseEvent>();
        for (var index = 0; index < purchased.Length; index++)
        {
            EmitFact(entry, purchased[index]);
        }

        var sold = batch.Read<ShopSaleEvent>();
        for (var index = 0; index < sold.Length; index++)
        {
            EmitFact(entry, sold[index]);
        }

        // A visible trade update must precede the commit fact: the client applies the updates and then
        // clears the window on the commit. Emitting the commit first would let a late Confirmed update
        // re-open the closed window and leave the waiting flag stuck.
        var tradeUpdates = batch.Read<TradeUpdatedEvent>();
        for (var index = 0; index < tradeUpdates.Length; index++)
        {
            var update = tradeUpdates[index];

            if (update.ParticipantA.Equals(entry.CharacterKey)
                || update.ParticipantB.Equals(entry.CharacterKey))
            {
                EmitFact(entry, update);
            }
        }

        var trade = batch.Read<TradeCommittedEvent>();
        for (var index = 0; index < trade.Length; index++)
        {
            var committed = trade[index];

            if (committed.ParticipantA.Equals(entry.CharacterKey)
                || committed.ParticipantB.Equals(entry.CharacterKey))
            {
                EmitFact(entry, committed);
            }
        }

        if (_moduleEvents is not null && entry.Observer is { } observer)
        {
            _moduleEvents.Dispatch(
                observer,
                entry.LocalPlayer,
                batch,
                (ulong)tick.Value,
                message => SendEvent(entry, entry.Emitter.EmitModuleAsync(message)));
        }
    }

    /// <summary>Frames one chat fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ChatMessageEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one damage fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in DamageDealtEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one death fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in EntityDiedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one respawn fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in EntityRespawnedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one experience fact for one observer.</summary>

    private void EmitFact(ServerObserverReplication entry, in ExperienceAwardedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one level-up fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in LevelUpEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one item-use fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemUsedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one equip fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemEquippedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one unequip fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemUnequippedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one drop fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemDroppedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one pickup fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ItemPickedUpEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-opened fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopOpenedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-closed fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopClosedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    private void EmitFact(ServerObserverReplication entry, in EventCueEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one dialogue-shown fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in DialogueShownEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one dialogue-closed fact for its player.</summary>
    private void EmitFact(ServerObserverReplication entry, in DialogueClosedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-purchase fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopPurchaseEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one shop-sale fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in ShopSaleEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one trade-commit fact for one observer.</summary>
    private void EmitFact(ServerObserverReplication entry, in TradeCommittedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Frames one visible trade-state fact for one participant.</summary>
    private void EmitFact(ServerObserverReplication entry, in TradeUpdatedEvent fact) =>
        SendEvent(entry, entry.Emitter.EmitAsync(fact));

    /// <summary>Observes one framed emission without waiting for it.</summary>
    /// <param name="entry">The observer that owns the emitter.</param>
    /// <param name="send">The emission result: framed, or skipped because the subject is not visible.</param>
    /// <remarks>
    /// A send that already carries a failure is classified here, in the tick that produced it, exactly like a
    /// synchronously throwing transport. A send that is merely incomplete is observed later.
    /// </remarks>
    private void SendEvent(ServerObserverReplication entry, ValueTask<bool> send)
    {
        if (send.IsCompletedSuccessfully)
        {
            RecordEmission(send.Result);
            return;
        }

        if (send.IsCanceled)
        {
            // The transport already reported cancellation: a closing session, not a fan-out fault.
            return;
        }

        if (send.IsFaulted)
        {
            // Reading Exception marks it observed; the tick must not let an unobserved task exception surface.
            Exception exception = send.AsTask().Exception!;

            if (IsCancellation(exception))
            {
                // A cancellation surfaced as a fault (a transport that completes with a faulted task carrying
                // an OperationCanceledException) is the same closing session, not a fan-out fault.
                return;
            }

            // The failure is already known in this tick, so it is classified here exactly like a
            // synchronously throwing transport: counted, logged at error level, and folded into the result of
            // the fan-out that is running.
            Interlocked.Exchange(ref _fanOutFaultFlag, 1);

            ReportEmissionFault(exception, entry.Session, entry.Zone, LastTick);
            return;
        }

        _ = CompleteEmissionAsync(send, entry.Session, entry.Zone);
    }

    /// <summary>Records one emission outcome.</summary>
    /// <param name="framed">Whether the emitter framed the fact.</param>
    private void RecordEmission(bool framed)
    {
        if (framed)
        {
            _metrics.EventsEmitted(1);
        }
        else
        {
            _metrics.EventsSkipped(1);
        }
    }

    /// <summary>Completes an emission that did not finish synchronously.</summary>
    /// <param name="send">The pending emission.</param>
    /// <param name="session">The session the fact was addressed to.</param>
    /// <param name="zone">The zone the fact belongs to.</param>
    /// <remarks>
    /// A failure that surfaces here is a fan-out fault of the same class as a synchronous one: it is counted,
    /// logged at error level, and latched so the next fan-out reports the tick as faulted. Cancellation is the
    /// closing session, not a fault. The tick that produced the fact has already returned, so this path can
    /// only attribute the fault to the next one.
    /// </remarks>
    private async Task CompleteEmissionAsync(ValueTask<bool> send, SessionId session, ZoneId zone)
    {
        try
        {
            RecordEmission(await send.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // A cancelled send belongs to a closing session.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException && !IsCancellation(exception))
        {
            Interlocked.Exchange(ref _fanOutFaultFlag, 1);
            ReportEmissionFault(exception, session, zone, LastTick);
        }
    }

    /// <summary>Returns whether an emission failure is a cancellation rather than a fault.</summary>
    /// <param name="exception">The failure to classify.</param>
    /// <returns><see langword="true"/> when every cause is a cancellation.</returns>
    /// <remarks>
    /// An awaiting caller sees an <see cref="OperationCanceledException"/> directly, while reading a faulted
    /// task's <see cref="Task.Exception"/> yields the aggregate. Both are a closing session, not a fan-out
    /// fault, so the classification has to look through the aggregate.
    /// </remarks>
    private static bool IsCancellation(Exception exception) =>
        exception is OperationCanceledException
        || (exception is AggregateException aggregate
            && aggregate.InnerExceptions.Count > 0
            && aggregate.InnerExceptions.All(static inner => inner is OperationCanceledException));

    /// <summary>Counts and logs one failed emission.</summary>
    /// <param name="exception">The failure.</param>
    /// <param name="session">The session whose lane failed.</param>
    /// <param name="zone">The zone the fact belongs to.</param>
    /// <param name="tick">The tick the failure is attributed to.</param>
    private void ReportEmissionFault(Exception exception, SessionId session, ZoneId zone, Tick tick)
    {
        _metrics.EventFanOutFault();
        _logger.LogError(
            exception,
            "Emitting the facts of zone {ZoneId} at tick {Tick} to session {SessionId} failed; the other observers still receive theirs and the tick keeps running.",
            zone,
            tick.Value,
            session);
    }

    /// <inheritdoc />
    public void Reject(SessionId session, ProtocolErrorCode code, string detail)
    {
        if (!_sessions.TryGetFrames(session, out var frames))
        {
            // The session already closed; there is no peer left to tell.
            return;
        }

        _metrics.ProtocolError((ushort)code);

        var send = frames.SendProtocolErrorAsync(code, detail);
        if (!send.IsCompletedSuccessfully)
        {
            _ = ObserveAsync(send.AsTask(), session);
        }
    }

    /// <inheritdoc />
    public void Request(SessionId session, ReadOnlyMemory<byte> payload)
    {
        // Latest request wins: a client only ever needs the newest keyframe, and a queue would let a peer
        // grow server memory one control frame at a time.
        _keyframeRequests[session] = payload.ToArray();
        _metrics.KeyframeRequested();
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// This is the ingress rejection path: a frame is refused before the graph runs, so the fact is not part of
    /// the zone's event batch and is never fanned out. It is delivered to the acting session's observer only,
    /// because a rejection names the actor that must learn about it.
    /// </para>
    /// </remarks>
    public void Reject(in CryBits.Contracts.Common.CommandRejectedEvent rejection)
    {
        if (!TryFindSession(rejection.Actor, out var session)
            || !_observers.TryGetValue(session, out var entry))
        {
            // A rejection for a session that is not replicated (or names no actor) has nowhere to go; the
            // ingress metrics and the log already recorded it.
            return;
        }

        var send = entry.Emitter.EmitAsync(rejection);
        if (!send.IsCompletedSuccessfully)
        {
            _ = ObserveAsync(send.AsTask(), entry.Session);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        await ReleaseSessionsAsync(CancellationToken.None).ConfigureAwait(false);
        _keyframeRequests.Clear();
        _builders.Clear();
    }

    /// <summary>Validates the declared zone layout before any tick can run.</summary>
    /// <param name="layout">The layout to validate.</param>
    /// <exception cref="ArgumentException">
    /// A zone names no identity, declares no factory, or is declared more than once.
    /// </exception>
    /// <remarks>
    /// Every zone must supply its factory. The bare-world path the world runtime offers registers no
    /// components, so a zone created that way exists for the entry gate but cannot host an entity, be
    /// replicated, or be saved — a failure an operator would see only after a client connected.
    /// </remarks>
    private static void ValidateLayout(IServerZoneLayout layout)
    {
        var definitions = layout.Zones;
        var seen = new HashSet<ZoneId>(definitions.Count);

        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];

            if (definition.Zone.IsEmpty)
            {
                throw new ArgumentException(
                    "A composed zone definition must name a zone identity.",
                    nameof(layout));
            }

            if (definition.Factory is null)
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} declares no factory. A bare zone registers no components, so it could be entered but never replicated or saved; supply the zone builder that registers the systems' components.",
                    nameof(layout));
            }

            if (!seen.Add(definition.Zone))
            {
                throw new ArgumentException(
                    $"The composed zone {definition.Zone} is declared more than once.",
                    nameof(layout));
            }
        }
    }

    /// <summary>Builds the zones once live content exists.</summary>
    /// <remarks>
    /// A zone pins the content revision it was created with and captures the live one at each
    /// <c>BeginTick</c>, so a revision that lands later changes the next tick instead of the running one.
    /// The registry sorts the plans by identity, which is what makes the tick order host-independent.
    /// </remarks>
    private void EnsureZones()
    {
        if (_zonesBuilt)
        {
            return;
        }

        var definitions = _layout.Zones;
        if (definitions.Count == 0 || !_content.IsContentReady)
        {
            return;
        }

        var content = _content.Snapshot
            ?? throw new InvalidOperationException("Content reports itself ready but no snapshot is published.");

        var plans = new List<ZoneTickPlan>(definitions.Count);

        for (var index = 0; index < definitions.Count; index++)
        {
            plans.Add(BuildZone(definitions[index], content));
        }

        _zones = new ZoneTickRegistry(plans);
        _zonesBuilt = true;

        _logger.LogInformation(
            "Created {ZoneCount} zone(s) against content revision {Revision}.",
            _zones.Zones.Count,
            content.Revision.Value);
    }

    private ZoneTickPlan BuildZone(ServerZoneDefinition definition, ContentSnapshot content)
    {
        // The constructor already refused a definition without a factory, so this is the only path.
        var zone = _world.AdoptZone(definition.Factory!(content));

        // One batch per zone: the plan attaches it to the zone's boundary, so the accumulator captures
        // every phase of that zone's tick and nothing of another zone's.
        var batch = new TickEventAccumulator(_eventBatchCapacity);
        _moduleEvents?.RegisterCaptures(batch);
        var plan = ZoneTickPlan.Create(
            zone,
            definition.ScheduledSystems,
            batch);

        _builders[zone.Id] = new SnapshotBuilder(zone, flowPolicy: _flowPolicy);
        _interest.RegisterZone(zone);
        return plan;
    }

    /// <summary>
    /// Discards a faulted zone and rebuilds it from content (ADR-069). Its players are disconnected without
    /// saving anything of the failed tick, so they return to their last good snapshot when they log in
    /// again. A zone that keeps failing is closed.
    /// </summary>
    private void RestartFaultedZone(ZoneId id, Tick tick)
    {
        // Visit sessions in ascending identity order so two hosts disconnect the same players in the same
        // order, and skip a session that is already aborting or gone.
        _sessionScratch.Clear();
        foreach (var actor in _sessions.Sessions)
        {
            if (actor.AbortReason == SessionCloseReason.None && !actor.HasDisconnected)
            {
                _sessionScratch.Add(actor);
            }
        }

        _sessionScratch.Sort(SessionActorOrder.Instance);

        for (var index = 0; index < _sessionScratch.Count; index++)
        {
            var actor = _sessionScratch[index];
            var spawnedHere = _spawned.TryGetValue(actor.Id, out var spawned) && spawned.Zone == id;
            if (!spawnedHere && actor.Observer.Zone != id)
            {
                continue;
            }

            Reject(actor.Id, ProtocolErrorCode.Internal, "This area had an error and restarted. Please log in again.");
            actor.RequestAbort(SessionCloseReason.InternalError);

            if (spawnedHere)
            {
                DespawnSpawned(actor.Id, spawned.Zone, spawned.Key, spawned.Handle, tick);
            }

            ReleaseObserver(actor.Id);
        }

        _sessionScratch.Clear();

        if (_lingering.Count > 0)
        {
            _lingeringScratch.Clear();
            foreach (var pair in _lingering)
            {
                if (pair.Value.Zone == id)
                {
                    _lingeringScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _lingeringScratch.Count; index++)
            {
                var key = _lingeringScratch[index];
                if (_lingering.Remove(key, out var entry))
                {
                    DespawnEntity(entry.Zone, entry.Key, entry.Handle, tick);
                }
            }

            _lingeringScratch.Clear();
        }

        if (_copies.ContainsKey(id))
        {
            // A copy is not rebuilt: the next warp into the map opens a fresh one.
            CloseCopy(id);
            return;
        }

        // The zone world owns its ground entities, so its stacks cannot stay on the ground: they become
        // released custody overlays that keep the items durable until the next load consumes them.
        _persistence.Ledger.ForgetZoneGround(id);
        _ = _interest.UnregisterZone(id);
        _world.DiscardZone(id);
        _builders.Remove(id);
        _snapshots.Release(id);

        if (!_faults.TryGetValue(id, out var faults))
        {
            faults = _faults[id] = new ZoneFaults();
        }

        var window = (long)_options.TickRate * ZoneFaultWindowSeconds;
        faults.Recent.Enqueue(tick.Value);
        while (faults.Recent.Peek() <= tick.Value - window)
        {
            _ = faults.Recent.Dequeue();
        }

        var plans = _zones.Zones.Where(plan => plan.Zone.Id != id).ToList();

        if (faults.Recent.Count >= MaxZoneFaults)
        {
            _logger.LogCritical(
                "Zone {ZoneId} failed {Count} times within {Seconds} seconds and is closed until the server restarts.",
                id,
                faults.Recent.Count,
                ZoneFaultWindowSeconds);
        }
        else if (_content.Snapshot is { } content)
        {
            try
            {
                var definition = _layout.Zones.First(candidate => candidate.Zone == id);
                plans.Add(BuildZone(_layout.Rebuild(definition, ++faults.Restarts), content));
                _logger.LogWarning("Zone {ZoneId} restarted from content at tick {Tick}.", id, tick.Value);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogCritical(exception, "Zone {ZoneId} could not be rebuilt and is closed.", id);
            }
        }

        _zones = new ZoneTickRegistry(plans);
    }

    /// <summary>Releases every observer whose session is gone or no longer simulates.</summary>
    private void PruneClosedSessions()
    {
        if (_observers.Count == 0)
        {
            return;
        }

        _releaseScratch.Clear();

        foreach (var session in _observers.Keys)
        {
            if (!_sessions.TryGet(session, out var actor)
                || actor.HasDisconnected
                || actor.State is SessionState.Draining or SessionState.Closed)
            {
                _releaseScratch.Add(session);
            }
        }

        for (var index = 0; index < _releaseScratch.Count; index++)
        {
            ReleaseObserver(_releaseScratch[index]);
        }

        _releaseScratch.Clear();
    }

    /// <summary>Replicates one observer of one zone.</summary>
    private void ReplicateObserver(SnapshotBuilder builder, ZoneTickPlan plan, SessionActor actor, Tick tick)
    {
        if (actor.State != SessionState.Active || actor.HasDisconnected)
        {
            return;
        }

        var character = actor.Character;
        if (character is null)
        {
            return;
        }

        if (actor.Observer.Zone != plan.Zone.Id)
        {
            // The session observes another zone; this zone must not encode it.
            return;
        }

        if (!_actors.TryResolve(plan.Zone, tick, character.Key, out var handle)
            || !plan.Zone.World.Entities.IsAlive(handle)
            || !plan.Zone.World.Has<Position>(handle))
        {
            // The character is not spawned in this zone yet: it enters replication on a later tick.
            return;
        }

        if (!_observers.TryGetValue(actor.Id, out var entry))
        {
            if (!TryRegisterObserver(plan.Zone, actor, character, handle))
            {
                return;
            }

            entry = _observers[actor.Id];
        }
        else if (entry.Zone != plan.Zone.Id)
        {
            // A zone change releases every alias and ledger of the previous zone; the interest reset marks
            // the next snapshot as a keyframe.
            ReleaseBuilders(actor.Id);
            entry.Zone = plan.Zone.Id;
            entry.LocalPlayer = handle;
        }

        if (entry.LocalPlayer != handle)
        {
            entry.LocalPlayer = handle;
            _interest.SetLocalPlayer(actor.Id, handle);
        }

        var position = plan.Zone.World.Read<Position>(handle);

        if (!_interest.TryGetObserver(actor.Id, out var observer))
        {
            return;
        }

        if (_parties is not null && entry.PartyRevision != _parties.Revision)
        {
            Span<EntityKey> partyKeys = stackalloc EntityKey[PartyRegistry.MaxMembers];
            var partyCount = _parties.CopyPartyMembers(character.Key, partyKeys);
            _interest.SetParty(actor.Id, partyKeys[..partyCount]);
            entry.PartyRevision = _parties.Revision;
        }

        _ = _interest.SyncFrom(actor.Id, actor.Observer, position);

        // Recompute the interest set so entered/left aliases and pending spawns are diffed for this tick.
        // The query is the only per-tick entry point that assigns or retires an alias.
        _ = _interest.Query(actor.Id, _visibleScratch);

        if (ServeKeyframe(entry, builder, observer))
        {
            return;
        }

        var result = builder.Build(observer, reliableKeyframe: entry.Sender.KeyframesAreReliable);
        ApplyFlowHint(entry, observer, result.Flow);

        switch (result.Status)
        {
            case SnapshotBuildStatus.Skipped:
                _metrics.SnapshotCoalesced();
                return;

            case SnapshotBuildStatus.Invariant:
                _metrics.SnapshotFailed();
                _logger.LogWarning(
                    "The snapshot of session {SessionId} in zone {ZoneId} failed with {Error} at tick {Tick}; the tick is kept and the next snapshot retries.",
                    actor.Id,
                    plan.Zone.Id,
                    result.Error.Code,
                    tick.Value);
                return;
        }

        if (result.DeferredCount > 0)
        {
            _metrics.SnapshotsDeferred(result.DeferredCount);
        }

        if (!result.HasPayload)
        {
            return;
        }

        SendSnapshot(entry, result, keyframe: result.IsKeyframe);
    }

    /// <summary>Returns whether the configured snapshot cadence builds a snapshot on this tick.</summary>
    /// <param name="tick">The tick about to replicate.</param>
    /// <returns><see langword="true"/> when a snapshot is due.</returns>
    /// <remarks>
    /// The cadence is integer-only and independent of the tick rate. A tick boundary belongs to the
    /// snapshot stream when the accumulated snapshot count advances, so 20 Hz on a 30 Hz tick builds two
    /// of every three ticks and 10 Hz builds one in three. Snapshots never run faster than ticks.
    /// </remarks>
    private bool IsSnapshotTick(Tick tick)
    {
        if (_options.SnapshotRate >= _options.TickRate)
        {
            return true;
        }

        long current = checked(tick.Value * (long)_options.SnapshotRate) / _options.TickRate;
        long previous = tick.Value <= 0
            ? -1
            : checked((tick.Value - 1) * (long)_options.SnapshotRate) / _options.TickRate;
        return current != previous;
    }

    /// <summary>Answers a pending keyframe request at the observer's current zone.</summary>
    /// <returns><see langword="true"/> when the request was answered and the regular build must be skipped.</returns>
    private bool ServeKeyframe(
        ServerObserverReplication entry,
        SnapshotBuilder builder,
        ObserverInterest observer)
    {
        if (!_keyframeRequests.Remove(entry.Session, out var payload))
        {
            return false;
        }

        var result = builder.BuildKeyframeResponse(observer, payload);

        if (result.Success)
        {
            if (result.AlreadySentThisTick)
            {
                return false;
            }

            _metrics.KeyframeServed();
            var send = entry.Sender.SendKeyframeResponseAsync(result);
            if (!send.IsCompletedSuccessfully)
            {
                _ = ObserveAsync(send.AsTask(), entry.Session);
            }

            _metrics.SnapshotsSent(1);
            return true;
        }

        if (result.ErrorCode == KeyframeResponseErrorCode.ZoneMismatch)
        {
            // The request named a zone the session already left. Its zone change already forced a keyframe
            // in the zone it observes now, so dropping the stale request loses nothing and must never
            // become a session-fatal protocol error.
            _metrics.KeyframeDropped();
            return false;
        }

        _metrics.KeyframeFailed();
        var failure = entry.Sender.SendKeyframeResponseAsync(result);
        if (!failure.IsCompletedSuccessfully)
        {
            _ = ObserveAsync(failure.AsTask(), entry.Session);
        }

        _logger.LogWarning(
            "The keyframe request of session {SessionId} could not be answered ({ErrorCode}); the session is kept and a structured error is framed.",
            entry.Session,
            result.ErrorCode);

        return true;
    }

    /// <summary>Applies the flow hint of one built snapshot to the observer's interest state.</summary>
    /// <remarks>
    /// <para>
    /// A slow client is marked slow and takes the reduced radius immediately. Recovery is slower on purpose:
    /// after <see cref="SnapshotClientFlowPolicy.SlowClientRecoveryBuilds"/> consecutive attempts whose
    /// <b>measured backlog is below the threshold</b>, the observer's own registered radius comes back, so a
    /// link that recovers does not keep a permanently reduced area of interest and a marginal link does not
    /// oscillate.
    /// </para>
    /// <para>
    /// A coalesced build counts as an attempt. The builder computes the hint before it decides to skip, so the
    /// hint of a skipped result still reports the backlog measured on that tick; skipping only means no
    /// payload was encoded, not that no evidence arrived.
    /// </para>
    /// <para>
    /// The measured backlog, not <see cref="SnapshotFlowHint.SuggestedSlowClient"/>, is what ends the latch.
    /// The hint folds the observer's own slow flag into its verdict (it also governs the reduced budget and
    /// the build interval), so it would keep reporting "slow" forever once set. Only evidence that the client
    /// caught up can clear the latch, which is what makes the policy two-way instead of one-way.
    /// </para>
    /// <para>
    /// The "needs a fresh session" fact is permanent (aliases are never reused) and the hint repeats it on
    /// every build, so it is logged once per observer and counted every time.
    /// </para>
    /// </remarks>
    private void ApplyFlowHint(
        ServerObserverReplication entry,
        ObserverInterest observer,
        in SnapshotFlowHint hint)
    {
        if (hint.AliasExhausted)
        {
            _metrics.AliasExhausted();
        }

        if (hint.SuggestedReconnect && !entry.ReconnectReported)
        {
            entry.ReconnectReported = true;
            _logger.LogWarning(
                "Session {SessionId} spent its lifetime alias budget and its own player has no alias; the client needs a fresh session. This is reported once per observer.",
                entry.Session);
        }

        if (hint.BacklogSnapshots >= _flowPolicy.SlowClientBacklogSnapshots)
        {
            entry.CleanBuilds = 0;
            _interest.SetSlowClient(entry.Session, true);

            if (hint.SuggestedRadiusChunks < entry.BaseRadiusChunks)
            {
                entry.RadiusReduced = true;

                if (hint.SuggestedRadiusChunks != observer.Policy.RadiusChunks)
                {
                    SetRadius(entry.Session, observer, hint.SuggestedRadiusChunks);
                }
            }

            return;
        }

        if (!entry.RadiusReduced)
        {
            // The client is not lagging and no reduction is outstanding: release the budget latch so a
            // transient backlog does not outlive the condition that set it.
            _interest.SetSlowClient(entry.Session, false);
            return;
        }

        entry.CleanBuilds++;

        if (entry.CleanBuilds < _flowPolicy.SlowClientRecoveryBuilds)
        {
            return;
        }

        entry.CleanBuilds = 0;
        entry.RadiusReduced = false;
        _interest.SetSlowClient(entry.Session, false);

        if (observer.Policy.RadiusChunks == entry.BaseRadiusChunks)
        {
            return;
        }

        SetRadius(entry.Session, observer, entry.BaseRadiusChunks);

        _logger.LogInformation(
            "Session {SessionId} recovered from the slow-client budget after {CleanBuilds} clean replication attempt(s); its interest radius is restored to {RadiusChunks} chunk(s).",
            entry.Session,
            _flowPolicy.SlowClientRecoveryBuilds,
            entry.BaseRadiusChunks);
    }

    /// <summary>Replaces an observer's interest radius, keeping its party rule and budget.</summary>
    private void SetRadius(SessionId session, ObserverInterest observer, int radiusChunks) =>
        _interest.SetPolicy(
            session,
            new InterestPolicy(radiusChunks, observer.Policy.Party, observer.Policy.Budget));

    /// <summary>Registers an observer and binds the character it loaded.</summary>
    private bool TryRegisterObserver(ZoneState zone, SessionActor actor, CharacterSnapshot character, EntityHandle handle)
    {
        var transport = actor.Snapshots;
        if (transport is null)
        {
            // The session has no snapshot lane, so replication would have nowhere to send. Skipping is
            // explicit: a host that composes replication binds the lane in the actor factory.
            return false;
        }

        if (actor.Observer.Zone != zone.Id || !zone.World.Has<Position>(handle))
        {
            return false;
        }

        var position = zone.World.Read<Position>(handle);
        var observer = _interest.RegisterObserver(actor.Id, zone.Id, handle, position, _aliasCapacity);

        // The durable identity is bound before the first projection so a save can never invent one.
        _ = _persistence.Roster.EnsureCharacterBound(character.Key, character.Record);

        var entry = new ServerObserverReplication(
            actor.Id,
            zone.Id,
            character.Key,
            handle,
            new SnapshotSender(actor.Frames, transport),
            new GameplayEventEmitter(actor.Frames, observer, characterKey: character.Key),
            observer)
        {
            BaseRadiusChunks = observer.Policy.RadiusChunks,
        };

        _observers[actor.Id] = entry;
        _observersByKey[character.Key] = entry;

        return true;
    }

    /// <summary>Releases every builder ledger of a session.</summary>
    private void ReleaseBuilders(SessionId session)
    {
        // Not just the current zone: a session that changed zone must not leave a ledger (and its known-alias
        // set) behind in the zone it left.
        foreach (var builder in _builders.Values)
        {
            _ = builder.Release(session);
        }
    }

    private void SpawnOne(CharacterSpawnTicket ticket, Tick tick)
    {
        if (!_sessions.TryGet(ticket.SessionId, out var actor)
            || actor.HasDisconnected
            || actor.State is SessionState.Draining or SessionState.Closed
            || actor.State != SessionState.EnteringZone)
        {
            return;
        }

        if (_world.FindZone(ticket.Zone) is not { } zone)
        {
            DeliverSpawnFailure(ticket, CharacterErrors.ContentNotReady, "The requested zone is not simulated.");
            return;
        }

        ContentSnapshot? live = _content.Snapshot;
        if (live is null || live.Revision != ticket.Content.Revision)
        {
            DeliverSpawnFailure(
                ticket,
                CharacterErrors.ContentNotReady,
                "Live content changed after the handshake pinned its revision.");
            return;
        }

        if (_lingering.Remove(ticket.Spawn.Key, out var lingering))
        {
            if (_world.FindZone(lingering.Zone) is { } lingeringZone
                && lingeringZone.World.Entities.IsAlive(lingering.Handle))
            {
                if (!_persistence.Roster.Return(lingering.Key))
                {
                    _ = _persistence.Roster.EnsureCharacterBound(lingering.Key, ticket.Spawn.Record);
                }

                _spawned[ticket.SessionId] = new SpawnedCharacter(lingering.Zone, lingering.Key, lingering.Handle);
                _recorder?.Joined(ticket.SessionId, ticket.Spawn.Record);
                _spawner.Returned(live, ticket.Spawn);

                if (!actor.TryEnqueue(new SessionMessage.CharacterSpawned(lingering.Zone, lingering.Handle, lingering.Key)))
                {
                    _spawned.Remove(ticket.SessionId);
                    _recorder?.Left(ticket.SessionId);
                    if (ShouldLinger(lingering.Zone, lingering.Handle, tick))
                    {
                        Linger(lingering);
                    }
                    else
                    {
                        DespawnEntity(lingering.Zone, lingering.Key, lingering.Handle, tick);
                    }
                }

                return;
            }

            _persistence.Roster.UnbindCharacter(lingering.Key);
            _presence?.SessionReleased(lingering.Key, tick);
        }

        if (TryFindLiveEntityKey(ticket.Spawn.Key, out _))
        {
            DeliverSpawnFailure(
                ticket,
                CharacterErrors.AlreadyOnline,
                "The character is already live in a simulated zone.");
            return;
        }

        var spawn = _persistence.Ledger.ReturnPending(ticket.Spawn);
        zone = PlaceInCopy(zone, ticket.Content, ref spawn);
        Result<EntityHandle> spawned = _spawner.Spawn(zone, ticket.Content, spawn, tick);
        if (spawned.IsFailure)
        {
            DeliverSpawnFailure(ticket, spawned.Error.Code, spawned.Error.Message);
            return;
        }

        EntityHandle handle = spawned.Value;
        Protect(zone, handle, ticket.Content, tick);
        _ = _persistence.Roster.EnsureCharacterBound(spawn.Key, spawn.Record);
        _spawned[ticket.SessionId] = new SpawnedCharacter(zone.Id, ticket.Spawn.Key, handle);
        _recorder?.Joined(ticket.SessionId, ticket.Spawn.Record);

        if (!actor.TryEnqueue(new SessionMessage.CharacterSpawned(zone.Id, handle, ticket.Spawn.Key)))
        {
            DespawnSpawned(ticket.SessionId, zone.Id, ticket.Spawn.Key, handle, tick);
            _logger.LogWarning(
                "Session {SessionId} closed before its character spawn result could be delivered; the spawn was rolled back.",
                ticket.SessionId);
        }
    }

    /// <summary>Gives a character that just entered the world a moment that players cannot hit.</summary>
    private void Protect(ZoneState zone, EntityHandle handle, ContentSnapshot content, Tick tick)
    {
        if (!zone.World.Has<AttackState>(handle))
        {
            return;
        }

        using var write = zone.World.Write<AttackState>(handle);
        write.Value = write.Value with
        {
            ProtectedUntilTick = tick.Value + ((long)content.Rules.FairPlay.ProtectionSeconds * _options.TickRate),
        };
    }

    private void DeliverSpawnFailure(CharacterSpawnTicket ticket, string code, string detail)
    {
        if (!_sessions.TryGet(ticket.SessionId, out var actor)
            || actor.State is SessionState.Draining or SessionState.Closed
            || actor.HasDisconnected)
        {
            return;
        }

        if (!actor.TryEnqueue(new SessionMessage.CharacterSpawnFailed(ticket.Zone, code, detail)))
        {
            _logger.LogWarning(
                "Session {SessionId} could not receive its character spawn failure {ErrorCode}.",
                ticket.SessionId,
                code);
        }
    }

    private bool TryFindLiveEntityKey(EntityKey key, out EntityHandle handle)
    {
        foreach (var plan in _zones.Zones)
        {
            var world = plan.Zone.World;
            foreach (var candidate in world.Entities.Alive())
            {
                if (world.Entities.Key(candidate).Equals(key))
                {
                    handle = candidate;
                    return true;
                }
            }
        }

        handle = EntityHandle.None;
        return false;
    }

    private void PruneReleasedSpawns(Tick tick)
    {
        if (_spawned.Count > 0)
        {
            _spawnScratch.Clear();
            foreach (var pair in _spawned)
            {
                if (!_sessions.TryGet(pair.Key, out var actor)
                    || actor.HasDisconnected
                    || actor.State is SessionState.Draining or SessionState.Closed
                    || actor.AbortReason != SessionCloseReason.None)
                {
                    _spawnScratch.Add(pair.Key);
                }
            }

            for (var index = 0; index < _spawnScratch.Count; index++)
            {
                var session = _spawnScratch[index];
                if (_spawned.TryGetValue(session, out var entry))
                {
                    if (ShouldLinger(entry.Zone, entry.Handle, tick))
                    {
                        _spawned.Remove(session);
                        _recorder?.Left(session);
                        Linger(entry);
                    }
                    else
                    {
                        DespawnSpawned(session, entry.Zone, entry.Key, entry.Handle, tick);
                    }
                }
            }

            _spawnScratch.Clear();
        }

        if (_lingering.Count == 0)
        {
            return;
        }

        _lingeringScratch.Clear();
        foreach (var pair in _lingering)
        {
            if (!ShouldLinger(pair.Value.Zone, pair.Value.Handle, tick))
            {
                _lingeringScratch.Add(pair.Key);
            }
        }

        for (var index = 0; index < _lingeringScratch.Count; index++)
        {
            var key = _lingeringScratch[index];
            if (_persistence.Roster.TryReleaseLingering(key, _isClaimed) && _lingering.Remove(key, out var entry))
            {
                DespawnEntity(entry.Zone, entry.Key, entry.Handle, tick);
            }
        }

        _lingeringScratch.Clear();
    }

    /// <summary>Whether a disconnected character must remain in the world because it is still in combat.</summary>
    private bool ShouldLinger(ZoneId zoneId, EntityHandle handle, Tick tick)
    {
        if (_world.FindZone(zoneId) is not { } zone || !zone.World.Entities.IsAlive(handle))
        {
            return false;
        }

        // Wait one tick for DeathSystem to respawn a corpse that died while lingering, then despawn it cleanly.
        if (zone.World.Has<VitalPools>(handle) && zone.World.Read<VitalPools>(handle).IsDead)
        {
            return true;
        }

        return zone.Content.Rules.FairPlay.LingerInCombat
            && zone.World.Has<AttackState>(handle)
            && zone.World.Read<AttackState>(handle).FightUntilTick > tick.Value;
    }

    private void ReleaseAllSpawns()
    {
        if (_spawned.Count > 0)
        {
            _spawnScratch.Clear();
            foreach (var session in _spawned.Keys)
            {
                _spawnScratch.Add(session);
            }

            for (var index = 0; index < _spawnScratch.Count; index++)
            {
                var session = _spawnScratch[index];
                if (_spawned.TryGetValue(session, out var entry))
                {
                    DespawnSpawned(session, entry.Zone, entry.Key, entry.Handle, LastTick);
                }
            }

            _spawnScratch.Clear();
        }

        if (_lingering.Count == 0)
        {
            return;
        }

        _lingeringScratch.Clear();
        foreach (var key in _lingering.Keys)
        {
            _lingeringScratch.Add(key);
        }

        for (var index = 0; index < _lingeringScratch.Count; index++)
        {
            var key = _lingeringScratch[index];
            if (_lingering.Remove(key, out var entry))
            {
                DespawnEntity(entry.Zone, entry.Key, entry.Handle, LastTick);
            }
        }

        _lingeringScratch.Clear();
    }

    private void DespawnSpawned(
        SessionId session,
        ZoneId zoneId,
        EntityKey key,
        EntityHandle handle,
        Tick tick)
    {
        _spawned.Remove(session);
        _recorder?.Left(session);
        DespawnEntity(zoneId, key, handle, tick);
    }

    private void DespawnEntity(
        ZoneId zoneId,
        EntityKey key,
        EntityHandle handle,
        Tick tick)
    {
        _unavailableTransferWarnings.Remove(key);

        if (_world.FindZone(zoneId) is { } zone && zone.World.Entities.IsAlive(handle))
        {
            try
            {
                zone.Spatial.Remove(handle);
            }
            catch (InvalidOperationException)
            {
                // The index already dropped the handle; the entity is still destroyed below.
            }

            _ = zone.World.Destroy(handle);
        }

        _persistence.Roster.Release(key);
        _presence?.SessionReleased(key, tick);
    }

    private void Linger(SpawnedCharacter character)
    {
        _lingering[character.Key] = character;
        _persistence.Roster.Linger(character.Key);
    }

    /// <summary>Drains the party registry's facts and tells every entitled player.</summary>
    private void EmitPartyChanges()
    {
        if (_parties is null)
        {
            return;
        }

        Span<PartyChangeFact> facts = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];
        var count = _parties.DrainPendingChanges(facts);

        var droppedChanges = _parties.DroppedChangeCount;
        if (droppedChanges != _partyDroppedChangesSeen)
        {
            if (droppedChanges > _partyDroppedChangesSeen)
            {
                _logger.LogWarning(
                    "The party change ring dropped {DroppedCount} fact(s) before the drain ({TotalDroppedCount} total); some party transition notifications were lost.",
                    droppedChanges - _partyDroppedChangesSeen,
                    droppedChanges);
            }

            _partyDroppedChangesSeen = droppedChanges;
        }

        for (var index = 0; index < count; index++)
        {
            var fact = facts[index];
            var change = new PartyChangedEvent(fact.Member, fact.Kind, fact.Leader, fact.Tick);

            switch (fact.Kind)
            {
                case PartyChangeKind.Invited:
                    SendPartyEventTo(fact.Member, in change);
                    break;

                case PartyChangeKind.Declined:
                    SendPartyEventTo(fact.Leader, in change);
                    SendPartyEventTo(fact.Member, in change);
                    break;

                case PartyChangeKind.Disbanded:
                    SendPartyEventTo(fact.Member, in change);
                    break;

                default:
                    if (_parties.TryGetParty(fact.Party, out var view))
                    {
                        for (var memberIndex = 0; memberIndex < view.MemberCount; memberIndex++)
                        {
                            SendPartyEventTo(view.MemberAt(memberIndex), in change);
                        }
                    }

                    if (fact.Kind is PartyChangeKind.Left or PartyChangeKind.Kicked)
                    {
                        SendPartyEventTo(fact.Member, in change);
                    }

                    break;
            }
        }
    }

    /// <summary>Pushes every party roster whose membership, names, or vitals changed.</summary>
    /// <param name="tick">The tick the roster represents.</param>
    /// <remarks>
    /// The roster content of one party is the same for every member, so it is built and fingerprinted once
    /// per party per tick and shared across its observers. Each observer still keeps the last fingerprint
    /// it was sent, which is what avoids re-sending an unchanged roster.
    /// </remarks>
    private void UpdatePartyRosters(Tick tick)
    {
        if (_parties is null || _observers.Count == 0)
        {
            return;
        }

        _partyRosterCache.Clear();

        foreach (var entry in _observers.Values)
        {
            if (entry.Observer is null || entry.CharacterKey.IsEmpty)
            {
                continue;
            }

            if (!_parties.TryGetParty(entry.CharacterKey, out var view))
            {
                // The observer is no longer in a party: forget its fingerprint so a later party starts
                // with a clean slate. The membership change fact already cleared the client window.
                _partyRosters.Remove(entry.Session);
                continue;
            }

            if (!_partyRosterCache.TryGetValue(view.Id.Value, out var snapshot))
            {
                snapshot = BuildPartyRoster(view);
                _partyRosterCache[view.Id.Value] = snapshot;
            }

            if (_partyRosters.TryGetValue(entry.Session, out var previous) && previous == snapshot.Hash)
            {
                continue;
            }

            _partyRosters[entry.Session] = snapshot.Hash;
            var roster = new PartyRosterEvent(
                view.Id.Value,
                snapshot.Leader,
                snapshot.Members,
                snapshot.MemberCount,
                tick);
            SendEvent(entry, entry.Emitter.EmitAsync(roster));
        }

        _partyRosterCache.Clear();
    }

    /// <summary>Builds the roster payload and fingerprint of one party.</summary>
    /// <param name="view">The party's immutable roster view.</param>
    /// <returns>The roster members, leader, and fingerprint shared by every observer of the party.</returns>
    private PartyRosterSnapshot BuildPartyRoster(in PartyView view)
    {
        Span<byte> keyBytes = stackalloc byte[16];
        var members = default(PartyMemberList);
        var hash = Mix(0xcbf29ce484222325UL, view.Id.Value);

        for (var index = 0; index < view.MemberCount; index++)
        {
            var member = view.MemberAt(index);
            var name = default(CryBits.Core.Collections.FixedString64);
            var hp = 0;
            var maxHp = 0;

            if (TryFindObserver(member, out var memberEntry)
                && _world.FindZone(memberEntry.Zone) is { } zone
                && zone.World.Entities.IsAlive(memberEntry.LocalPlayer)
                && zone.World.Has<PlayerProfile>(memberEntry.LocalPlayer)
                && zone.World.Has<CryBits.Contracts.Vitals.VitalPools>(memberEntry.LocalPlayer))
            {
                name = zone.World.Read<PlayerProfile>(memberEntry.LocalPlayer).Name;
                var vitals = zone.World.Read<CryBits.Contracts.Vitals.VitalPools>(memberEntry.LocalPlayer);
                hp = vitals.Hp;
                maxHp = vitals.MaxHp;
            }

            members[index] = new PartyMemberState(member, name, hp, maxHp);

            _ = member.Value.TryWriteBytes(keyBytes);
            for (var byteIndex = 0; byteIndex < keyBytes.Length; byteIndex++)
            {
                hash = Mix(hash, keyBytes[byteIndex]);
            }

            var nameBytes = name.AsSpan();
            for (var byteIndex = 0; byteIndex < nameBytes.Length; byteIndex++)
            {
                hash = Mix(hash, nameBytes[byteIndex]);
            }

            hash = Mix(hash, (ulong)(uint)hp);
            hash = Mix(hash, (ulong)(uint)maxHp);
        }

        _ = view.Leader.Value.TryWriteBytes(keyBytes);
        for (var byteIndex = 0; byteIndex < keyBytes.Length; byteIndex++)
        {
            hash = Mix(hash, keyBytes[byteIndex]);
        }

        return new PartyRosterSnapshot(view.Leader, members, view.MemberCount, hash);
    }

    /// <summary>Sends one party transition to a member's live observer, if it has one.</summary>
    /// <param name="member">The durable identity of the member.</param>
    /// <param name="change">The transition fact.</param>
    private void SendPartyEventTo(EntityKey member, in PartyChangedEvent change)
    {
        if (TryFindObserver(member, out var entry))
        {
            SendEvent(entry, entry.Emitter.EmitAsync(change));
        }
    }

    /// <summary>Finds the live observer of one durable character identity.</summary>
    /// <param name="member">The durable identity to find.</param>
    /// <param name="entry">The observer entry when one exists.</param>
    /// <returns><see langword="true"/> when the character is observed by a live session.</returns>
    private bool TryFindObserver(EntityKey member, out ServerObserverReplication entry)
    {
        if (_observersByKey.TryGetValue(member, out var candidate) && candidate.Observer is not null)
        {
            entry = candidate;
            return true;
        }

        entry = null!;
        return false;
    }

    /// <summary>Forgets the durable-key lookup of one detached observer entry.</summary>
    /// <param name="entry">The observer entry that was removed from the session table.</param>
    private void RemoveObserverKey(ServerObserverReplication entry)
    {
        if (_observersByKey.TryGetValue(entry.CharacterKey, out var mapped)
            && mapped.Session == entry.Session)
        {
            _observersByKey.Remove(entry.CharacterKey);
        }
    }

    /// <summary>Mixes one value into a roster fingerprint.</summary>
    private static ulong Mix(ulong hash, ulong value) => unchecked((hash ^ value) * 1099511628211UL);

    /// <summary>The shared roster payload and fingerprint of one party on one tick.</summary>
    /// <param name="Leader">The party leader.</param>
    /// <param name="Members">The inline roster entries.</param>
    /// <param name="MemberCount">The number of valid entries.</param>
    /// <param name="Hash">The fingerprint of membership, leader, names, and vitals.</param>
    private readonly record struct PartyRosterSnapshot(
        EntityKey Leader,
        PartyMemberList Members,
        int MemberCount,
        ulong Hash);

    /// <summary>Retires every tick-side fact of a session.</summary>
    private void ReleaseObserver(SessionId session)
    {
        _keyframeRequests.Remove(session);
        _partyRosters.Remove(session);
        _mapMarks.Remove(session);
        _mapFog.Remove(session);

        if (_observers.Remove(session, out var entry))
        {
            RemoveObserverKey(entry);

            // A character that stays in the world keeps its binding and its place in its party.
            if (KeepsCharacter(session, entry.CharacterKey))
            {
                _ = _interest.UnregisterObserver(session);
                ReleaseBuilders(session);
                return;
            }

            _persistence.Roster.UnbindCharacter(entry.CharacterKey);

            // The character leaves the world: the presence seam tells the world-scoped aggregates (the party
            // registry today) that its durable member is offline, so a disconnected player cannot stay
            // "online" in a registry no tick can repair.
            _presence?.SessionReleased(entry.CharacterKey, LastTick);
        }

        _ = _interest.UnregisterObserver(session);
        ReleaseBuilders(session);
    }

    /// <summary>Whether a session's character stays in the world after the session goes.</summary>
    private bool KeepsCharacter(SessionId session, EntityKey key) =>
        _lingering.ContainsKey(key)
        || (_spawned.TryGetValue(session, out var spawned) && ShouldLinger(spawned.Zone, spawned.Handle, LastTick));

    /// <summary>Queues one built snapshot without waiting for the client.</summary>
    /// <param name="entry">The observer's replication state.</param>
    /// <param name="result">The snapshot the builder produced.</param>
    /// <param name="keyframe">
    /// Whether this is a full keyframe, which travels reliably on the bulk channel when the transport can
    /// lose snapshot payloads.
    /// </param>
    private void SendSnapshot(
        ServerObserverReplication entry,
        in SnapshotBuildResult result,
        bool keyframe = false)
    {
        ValueTask<bool> send = keyframe
            ? entry.Sender.SendKeyframeAsync(result)
            : entry.Sender.SendAsync(result);

        _metrics.SnapshotsSent(1);

        if (!send.IsCompletedSuccessfully)
        {
            _ = ObserveAsync(send.AsTask(), entry.Session);
        }
    }

    /// <summary>Observes a send that did not complete synchronously.</summary>
    private async Task ObserveAsync(Task task, SessionId session)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A cancelled send belongs to a closing session.
        }
        catch (TransportException exception) when (exception.TransportErrorValue.Code == TransportErrorCode.Unsupported)
        {
            _logger.LogWarning(
                exception,
                "A message for session {SessionId} cannot be sent on its connection; the client may be missing state.",
                session);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(
                exception,
                "Queueing outbound traffic for session {SessionId} failed; the next snapshot supersedes it.",
                session);
        }
    }

    /// <summary>Copies the active sessions once per tick, ascending by identity.</summary>
    /// <remarks>
    /// The session manager returns a fresh array on every read, so the tick copies it once and every zone
    /// filters that copy instead of allocating one array per zone.
    /// </remarks>
    private void SnapshotTickSessions()
    {
        var live = _sessions.Sessions;

        if (_tickSessions.Length < live.Count)
        {
            _tickSessions = new SessionActor[Math.Max(live.Count, _tickSessions.Length == 0 ? 16 : _tickSessions.Length * 2)];
        }

        var count = 0;
        foreach (var actor in live)
        {
            if (actor.State == SessionState.Active
                && !actor.HasDisconnected
                && actor.Character is not null
                && !actor.Observer.Zone.IsEmpty)
            {
                _tickSessions[count++] = actor;
            }
        }

        Array.Sort(_tickSessions, 0, count, SessionActorOrder.Instance);
        _tickSessionCount = count;
    }

    /// <summary>Copies the active sessions that observe one zone into the scratch array.</summary>
    /// <remarks>
    /// The session manager is the authority, not the observer registry: a session that just became Active is
    /// replicated on the same tick its observer is registered, and a session that left the zone is dropped by
    /// the zone filter before its builder could encode it.
    /// </remarks>
    private int SnapshotZoneSessions(ZoneId zone)
    {
        _sessionScratch.Clear();

        for (var index = 0; index < _tickSessionCount; index++)
        {
            if (_tickSessions[index].Observer.Zone == zone)
            {
                _sessionScratch.Add(_tickSessions[index]);
            }
        }

        return _sessionScratch.Count;
    }

    /// <summary>Finds the session that owns an acting entity handle.</summary>
    /// <param name="actor">The acting handle a rejection fact names.</param>
    /// <param name="session">The owning session when the handle is observed.</param>
    /// <returns><see langword="true"/> when an observer owns the handle.</returns>
    /// <remarks>
    /// The lookup is a scan of the live observers, which is bounded by the session count and only runs for a
    /// rejection. It keeps the rejection sink free of a second session index that could drift from the
    /// observer registry.
    /// </remarks>
    private bool TryFindSession(EntityHandle actor, out SessionId session)
    {
        if (!actor.IsNone)
        {
            SessionId? found = null;

            foreach (var pair in _observers)
            {
                if (pair.Value.LocalPlayer != actor)
                {
                    continue;
                }

                if (found is null || pair.Key.Value.CompareTo(found.Value.Value) < 0)
                {
                    found = pair.Key;
                }
            }

            if (found is { } owner)
            {
                session = owner;
                return true;
            }
        }

        session = default;
        return false;
    }

    /// <summary>Orders sessions by ascending identity so replication never depends on dictionary order.</summary>
    private sealed class SessionActorOrder : IComparer<SessionActor>
    {
        /// <summary>The shared comparer.</summary>
        public static SessionActorOrder Instance { get; } = new();

        /// <inheritdoc />
        public int Compare(SessionActor? x, SessionActor? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            return y is null ? 1 : x.Id.Value.CompareTo(y.Id.Value);
        }
    }
    private readonly record struct SpawnedCharacter(ZoneId Zone, EntityKey Key, EntityHandle Handle);

    private sealed class ZoneFaults
    {
        public Queue<long> Recent { get; } = new();

        public int Restarts { get; set; }
    }

}
