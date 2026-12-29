using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Server.Accounts;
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
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Setup;

/// <summary>Builds the objects of the authoritative tick and connects them to a <see cref="TickLoop"/>.</summary>
public static class TickLoopBuilder
{
    /// <summary>Builds every object of a tick, connects them, and returns the loop that runs them.</summary>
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
    /// <param name="deletedCharacters">The characters deleted since the last tick, or <see langword="null"/>.</param>
    /// <param name="online">Where zones look up players of other zones, or <see langword="null"/>.</param>
    /// <param name="staffProfiles">The tick-boundary queue that refreshes online staff profiles, or <see langword="null"/>.</param>
    /// <param name="moderation">The tick-local mute view that advances with each tick, or <see langword="null"/>.</param>
    /// <param name="tuning">Bounds and policies, or <see langword="null"/> for the defaults.</param>
    /// <param name="characterStates">The per-character saved state stores, or <see langword="null"/>.</param>
    /// <returns>The tick loop, not yet started.</returns>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate is out of range.</exception>
    /// <exception cref="ArgumentException">The declared zone layout is not usable.</exception>
    public static TickLoop Build(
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
        DeletedCharacters? deletedCharacters,
        OnlinePlayers? online,
        StaffProfileRefreshQueue? staffProfiles,
        ModerationCache? moderation,
        TickTuning? tuning = null,
        IReadOnlyList<ICharacterSaveState>? characterStates = null
    )
    {
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(metrics);
        var server = options?.Value ?? throw new ArgumentNullException(nameof(options));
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

        var rate = server.CreateTickRate();
        _ = server.CreateSnapshotRate();
        var aliases = tuning.AliasCapacity;
        var eventBatch = tuning.EventBatchCapacity;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(aliases, nameof(tuning));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventBatch, nameof(tuning));

        // Only a tick asks for the last tick, and there is no tick before the loop below exists.
        TickLoop? loop = null;
        Tick GetLastTick() => loop!.LastTick;

        var sends = new OutboundSends(metrics, logger, GetLastTick);
        var tickSessions = new TickSessions(sessions);
        var observers = new ObserverDirectory();
        var router = new EventRouter(sessions, content, tickSessions, observers, sends, metrics, moduleEvents);
        var partyNotices = new PartyNotices(parties, new PartyObserverPort(observers, router, world, logger));
        var mapViews = new MapViews(
            new MapObserverPort(observers, router, world, content),
            parties,
            characterStates?.OfType<MapNotesStore>().FirstOrDefault(),
            characterStates?.OfType<ExploredStore>().FirstOrDefault()
        );
        var groups = parties is null ? null : new PartyMapCopyGroups(parties);
        var replicator = new Replicator(
            tickSessions,
            observers,
            interest,
            persistence,
            tuning.FlowPolicy ?? SnapshotClientFlowPolicy.Default,
            game,
            server,
            aliases,
            metrics,
            sends,
            logger
        );
        var zonePlayers = new ZonePlayers(sessions);
        var zoneReplication = new ZoneReplication(
            replicator,
            observers,
            interest,
            snapshots,
            router,
            sessions,
            sends,
            mapViews.Forget
        );
        var directory = new ZoneDirectory(
            world,
            content,
            layout,
            persistence,
            zoneReplication,
            moduleEvents.RegisterCaptures,
            server,
            eventBatch,
            logger
        );
        var locations = new CharacterLocations();
        var copies = new MapCopySet(
            world,
            content,
            layout,
            directory,
            locations,
            groups,
            server,
            zoneReplication,
            logger
        );
        var travel = new ZoneTravelRules(rate);
        var transit = new ZoneTransit(travel, copies.OpenCopies, world.FindZone);
        var transfers = new ZoneTransfers(
            zonePlayers,
            world,
            content,
            locations,
            copies,
            zoneReplication,
            travel,
            transit,
            logger
        );
        var teleporter = new AdminTeleporter(zonePlayers, world, content, adminTeleports, locations, travel, logger);
        var profileRefresher = staffProfiles is null
            ? null
            : new StaffProfileRefresher(zonePlayers, world, content, staffProfiles, logger);
        var placement = new PlayerPlacement(
            zonePlayers,
            world,
            content,
            spawnRequests,
            spawner,
            claims,
            persistence,
            presence,
            recorder,
            directory,
            copies,
            locations,
            transfers,
            teleporter,
            zoneReplication,
            server,
            GetLastTick,
            logger,
            profileRefresher
        );
        var ingress = new ServerIngress(
            recorder?.Record(commands) ?? commands,
            sessions,
            directory,
            decoder,
            router,
            rate,
            tuning.Ingress,
            logger: loggerFactory.CreateLogger<ServerIngress>(),
            keyframes: replicator,
            protocolErrors: router
        );

        var undoable = new List<ITickUndo>(states.Undoable);
        if (characterStates is not null)
        {
            foreach (var store in characterStates)
            {
                if (store is ITickUndo undo && !undoable.Any(existing => ReferenceEquals(existing, undo)))
                {
                    undoable.Add(undo);
                }
            }
        }

        var pipeline = new ServerTickPipeline(
            ingress,
            directory,
            snapshots,
            content,
            persistence,
            rate,
            loggerFactory.CreateLogger<ServerTickPipeline>(),
            replicator,
            router,
            spawnStep: placement,
            shared: undoable
        )
        {
            ClockOffset = server.ClockOffset,
        };

        loop = new TickLoop(
            sessions,
            world,
            content,
            layout,
            persistence,
            metrics,
            server,
            logger,
            recorder,
            states,
            gameDay,
            deletedCharacters,
            groups,
            online,
            moderation,
            interest,
            tickSessions,
            observers,
            replicator,
            partyNotices,
            mapViews,
            directory,
            copies,
            placement,
            pipeline,
            step => new ServerTickDriver(step, rate, clock, tickMetrics, loggerFactory.CreateLogger<ServerTickDriver>())
        );
        return loop;
    }
}
