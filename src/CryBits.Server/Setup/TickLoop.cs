using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Metrics;
using CryBits.Server.Moderation;
using CryBits.Server.Operations;
using CryBits.Server.Options;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Game;
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Setup;

/// <summary>
/// Runs the authoritative tick: ingress, zones, replication, persistence, and health.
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
    private readonly IGroupMembership? _groups;
    private readonly OnlinePlayers? _online;
    private readonly IWorldRuntime _world;
    private readonly UtcGameDay? _gameDay;
    private readonly ServerTickPipeline _pipeline;
    private readonly ServerTickDriver _driver;
    private readonly TickSessions _tickSessions;
    private readonly PartyNotices _partyNotices;
    private readonly MapViews _mapViews;
    private readonly ModerationCache? _moderation;

    private int _started;

    private int _running;

    private int _stopped;

    private CancellationTokenSource? _lifetime;

    private Task? _loop;

    /// <summary>Takes the finished objects a tick runs. <see cref="TickLoopBuilder"/> builds them.</summary>
    // The loop receives the objects TickLoopBuilder built; splitting them would hide the tick order.
    internal TickLoop(
        ISessionManager sessions,
        IWorldRuntime world,
        ContentHost content,
        IZoneLayout layout,
        TickCharacterPersistence persistence,
        ServerMetrics metrics,
        ServerOptions options,
        ILogger logger,
        TickRecorder? recorder,
        SavedStates states,
        UtcGameDay? gameDay,
        DeletedCharacters? deletedCharacters,
        IGroupMembership? groups,
        OnlinePlayers? online,
        ModerationCache? moderation,
        InterestManager interest,
        TickSessions tickSessions,
        ObserverDirectory observers,
        Replicator replicator,
        PartyNotices partyNotices,
        MapViews mapViews,
        ZoneDirectory directory,
        MapCopySet copies,
        PlayerPlacement placement,
        ServerTickPipeline pipeline,
        Func<ITickStep, ServerTickDriver> createDriver
    )
    {
        _sessions = sessions;
        _world = world;
        _content = content;
        _layout = layout;
        _persistence = persistence;
        _metrics = metrics;
        _options = options;
        _logger = logger;
        _recorder = recorder;
        _states = states;
        _gameDay = gameDay;
        _deletedCharacters = deletedCharacters;
        _groups = groups;
        _online = online;
        _moderation = moderation;
        Interest = interest;
        _tickSessions = tickSessions;
        Observers = observers;
        Replicator = replicator;
        _partyNotices = partyNotices;
        _mapViews = mapViews;
        Directory = directory;
        Copies = copies;
        Placement = placement;
        _pipeline = pipeline;
        // The driver runs this loop, so only the loop can hand itself to it.
        _driver = createDriver(this);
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
        _partyNotices.EmitChanges();
        _partyNotices.UpdateRosters(tick);
        _mapViews.Update(tick);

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
            _ = _groups?.Remove(character, tick);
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
        _recorder?.Dispose();
    }
}
