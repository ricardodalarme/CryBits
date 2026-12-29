using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Server.Operations;
using CryBits.Server.Replication;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Commands;
using CryBits.Server.Sessions.Drain;
using CryBits.Server.Ticking;
using CryBits.Server.Zones;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Setup;

/// <summary>Builds the objects of the authoritative tick and connects them to a <see cref="TickLoop"/>.</summary>
public static class TickLoopBuilder
{
    /// <summary>Builds every object of a tick, connects them, and returns the loop that runs them.</summary>
    /// <param name="core">Core host, clock, metrics, options, and zone layout services.</param>
    /// <param name="replication">Ingress, interest, snapshot, and event services.</param>
    /// <param name="persistence">Persistence, saved state, and recording services.</param>
    /// <param name="world">Player spawning, party, teleport, and moderation services.</param>
    /// <returns>The tick loop, not yet started.</returns>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The configured rate or tuning is out of range.</exception>
    /// <exception cref="ArgumentException">The declared zone layout is not usable.</exception>
    public static TickLoop Build(
        TickCoreServices core,
        TickReplicationServices replication,
        TickPersistenceServices persistence,
        TickWorldServices world
    )
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(replication);
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(world);

        var sessions = core.Sessions ?? throw new ArgumentNullException(nameof(core));
        var worldRuntime = core.World ?? throw new ArgumentNullException(nameof(core));
        var content = core.Content ?? throw new ArgumentNullException(nameof(core));
        var layout = core.Layout ?? throw new ArgumentNullException(nameof(core));
        var clock = core.Clock ?? throw new ArgumentNullException(nameof(core));
        var metrics = core.Metrics ?? throw new ArgumentNullException(nameof(core));
        var tickMetrics = core.TickMetrics ?? throw new ArgumentNullException(nameof(core));
        var server = core.Options?.Value ?? throw new ArgumentNullException(nameof(core));
        var loggerFactory = core.LoggerFactory ?? throw new ArgumentNullException(nameof(core));
        var tuning = core.Tuning ?? new TickTuning();

        var interest = replication.Interest ?? throw new ArgumentNullException(nameof(replication));
        var commands = replication.Commands ?? throw new ArgumentNullException(nameof(replication));
        var decoder = replication.Decoder ?? throw new ArgumentNullException(nameof(replication));
        var snapshots = replication.Snapshots ?? throw new ArgumentNullException(nameof(replication));
        var moduleEvents = replication.ModuleEvents ?? throw new ArgumentNullException(nameof(replication));
        var game = replication.Game?.Server() ?? throw new ArgumentNullException(nameof(replication));

        var characterPersistence = persistence.Persistence ?? throw new ArgumentNullException(nameof(persistence));
        var states = persistence.States ?? throw new ArgumentNullException(nameof(persistence));
        IReadOnlyList<ICharacterSaveState>? characterStates = persistence.CharacterStates is null
            ? null
            : [.. persistence.CharacterStates];

        var spawnRequests = world.SpawnRequests ?? throw new ArgumentNullException(nameof(world));
        var spawner = world.Spawner ?? throw new ArgumentNullException(nameof(world));
        var adminTeleports = world.AdminTeleports ?? throw new ArgumentNullException(nameof(world));

        ILogger logger = loggerFactory.CreateLogger<TickLoop>();

        var rate = server.CreateTickRate();
        var aliases = tuning.AliasCapacity;
        var eventBatch = tuning.EventBatchCapacity;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(aliases, nameof(core));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventBatch, nameof(core));

        // Open the recorder only after every argument and tuning check passes so a throwing Build never leaks a file handle.
        var recorder = persistence.Recorder
            ?? (server.Development && server.Record.Length > 0 ? new TickRecorder(server.Record) : null);

        var loopClock = new TickLoopClock();
        Tick GetLastTick() => loopClock.LastTick;

        var sends = new OutboundSends(metrics, logger, GetLastTick);
        var tickSessions = new TickSessions(sessions);
        var observers = new ObserverDirectory();
        var router = new EventRouter(sessions, content, tickSessions, observers, sends, metrics, moduleEvents);
        var partyNotices = new PartyNotices(
            world.Parties,
            new PartyObserverPort(observers, router, worldRuntime, logger)
        );
        var mapViews = new MapViews(
            new MapObserverPort(observers, router, worldRuntime, content),
            world.Parties,
            characterStates?.OfType<MapNotesStore>().FirstOrDefault(),
            characterStates?.OfType<ExploredStore>().FirstOrDefault()
        );
        var groups = replication.Groups ?? (world.Parties is null ? null : new PartyMapCopyGroups(world.Parties));
        var replicator = new Replicator(
            tickSessions,
            observers,
            interest,
            characterPersistence,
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
            worldRuntime,
            content,
            layout,
            characterPersistence,
            zoneReplication,
            moduleEvents.RegisterCaptures,
            server,
            eventBatch,
            logger
        );
        var locations = new CharacterLocations();
        var copies = new MapCopySet(
            worldRuntime,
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
        var transit = new ZoneTransit(travel, copies.OpenCopies, worldRuntime.FindZone);
        var transfers = new ZoneTransfers(
            zonePlayers,
            worldRuntime,
            content,
            locations,
            copies,
            zoneReplication,
            travel,
            transit,
            logger
        );
        var teleporter = new AdminTeleporter(
            zonePlayers,
            worldRuntime,
            content,
            adminTeleports,
            locations,
            travel,
            logger
        );
        var profileRefresher = world.StaffProfiles is null
            ? null
            : new StaffProfileRefresher(zonePlayers, worldRuntime, content, world.StaffProfiles, logger);
        var placement = new PlayerPlacement(
            zonePlayers,
            worldRuntime,
            content,
            spawnRequests,
            spawner,
            world.Claims,
            characterPersistence,
            world.Presence,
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
            characterPersistence,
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

        var zoneHost = new TickZoneHost(
            worldRuntime,
            layout,
            directory,
            copies,
            placement,
            world.DeletedCharacters,
            groups,
            world.Online
        );
        var replicationHost = new TickReplicationHost(
            interest,
            tickSessions,
            observers,
            replicator,
            partyNotices,
            mapViews
        );
        var persistenceHost = new TickPersistenceHost(
            characterPersistence,
            states,
            recorder,
            persistence.GameDay,
            world.Moderation
        );

        var loop = new TickLoop(
            sessions,
            content,
            metrics,
            server,
            logger,
            zoneHost,
            replicationHost,
            persistenceHost,
            pipeline,
            step => new ServerTickDriver(step, rate, clock, tickMetrics, loggerFactory.CreateLogger<ServerTickDriver>())
        );
        loopClock.Attach(loop);
        return loop;
    }
}
