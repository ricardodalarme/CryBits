using CryBits.Contracts.Modules;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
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
using CryBits.Simulation.State;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CryBits.Server.Setup;

/// <summary>Core host, clock, metrics, and layout services needed to build a <see cref="TickLoop"/>.</summary>
/// <param name="Sessions">The live session registry.</param>
/// <param name="World">The zone runtime; zones are created through it so the entry gate sees them.</param>
/// <param name="Content">The content the server runs; a queued change goes live at a tick boundary.</param>
/// <param name="Layout">The zones to create and the systems each one schedules.</param>
/// <param name="Clock">The monotonic clock the driver reads.</param>
/// <param name="Metrics">The server metrics recorder.</param>
/// <param name="TickMetrics">Lag, catch-up, and faulted-tick instruments.</param>
/// <param name="Options">The server options: rate, interest radius, and shutdown budget.</param>
/// <param name="LoggerFactory">The logger factory.</param>
/// <param name="Tuning">Bounds and policies, or <see langword="null"/> for defaults.</param>
public sealed record TickCoreServices(
    ISessionManager Sessions,
    IWorldRuntime World,
    ContentHost Content,
    IZoneLayout Layout,
    IMonotonicClock Clock,
    ServerMetrics Metrics,
    TickMetrics TickMetrics,
    IOptions<ServerOptions> Options,
    ILoggerFactory LoggerFactory,
    TickTuning? Tuning = null
);

/// <summary>Ingress, interest, snapshot, and event services needed to build a <see cref="TickLoop"/>.</summary>
/// <param name="Interest">The tick-thread interest manager.</param>
/// <param name="Commands">The ordered command queue the session actors write to.</param>
/// <param name="Decoder">The bound gameplay command decoder.</param>
/// <param name="Snapshots">The replication baseline seam.</param>
/// <param name="ModuleEvents">The dispatcher of the game's module events.</param>
/// <param name="Game">The frozen game model whose server components clients receive.</param>
/// <param name="Groups">The group membership source for private map copies, or <see langword="null"/>.</param>
public sealed record TickReplicationServices(
    InterestManager Interest,
    ISessionCommandSource Commands,
    ICommandMessageDecoder Decoder,
    ISnapshotService Snapshots,
    ModuleEventDispatcher ModuleEvents,
    GameModel Game,
    IGroupMembership? Groups = null
);

/// <summary>Persistence, saved state, and recording services needed to build a <see cref="TickLoop"/>.</summary>
/// <param name="Persistence">The character persistence boundary.</param>
/// <param name="States">The world-scoped saved states captured after every tick.</param>
/// <param name="CharacterStates">The per-character saved state stores, or <see langword="null"/>.</param>
/// <param name="Recorder">Records the simulation's inputs, or <see langword="null"/> to use options.</param>
/// <param name="GameDay">The day daily quests see, or <see langword="null"/> to have none.</param>
public sealed record TickPersistenceServices(
    TickCharacterPersistence Persistence,
    SavedStates States,
    IEnumerable<ICharacterSaveState>? CharacterStates = null,
    TickRecorder? Recorder = null,
    UtcGameDay? GameDay = null
);

/// <summary>Player spawning, party, teleport, and moderation services needed to build a <see cref="TickLoop"/>.</summary>
/// <param name="SpawnRequests">The bounded queue session actors request spawns through.</param>
/// <param name="Spawner">The spawn producer the tick thread runs.</param>
/// <param name="AdminTeleports">The tick-boundary administrative teleport queue.</param>
/// <param name="Presence">Where a released character is reported, or <see langword="null"/>.</param>
/// <param name="Parties">The world-scoped party registry, or <see langword="null"/> when parties are off.</param>
/// <param name="Claims">The characters held by sessions, or <see langword="null"/>.</param>
/// <param name="DeletedCharacters">The characters deleted since the last tick, or <see langword="null"/>.</param>
/// <param name="Online">Where zones look up players of other zones, or <see langword="null"/>.</param>
/// <param name="StaffProfiles">The tick-boundary queue that refreshes online staff profiles, or <see langword="null"/>.</param>
/// <param name="Moderation">The tick-local mute view that advances with each tick, or <see langword="null"/>.</param>
public sealed record TickWorldServices(
    CharacterSpawnQueue SpawnRequests,
    ICharacterSpawner Spawner,
    AdminTeleportQueue AdminTeleports,
    ISessionPresenceSink? Presence = null,
    PartyRegistry? Parties = null,
    CharacterClaims? Claims = null,
    DeletedCharacters? DeletedCharacters = null,
    OnlinePlayers? Online = null,
    StaffProfileRefreshQueue? StaffProfiles = null,
    ModerationCache? Moderation = null
);

/// <summary>Zone-management collaborators owned by <see cref="TickLoop"/>.</summary>
internal sealed record TickZoneHost(
    IWorldRuntime World,
    IZoneLayout Layout,
    ZoneDirectory Directory,
    MapCopySet Copies,
    PlayerPlacement Placement,
    DeletedCharacters? DeletedCharacters,
    IGroupMembership? Groups,
    OnlinePlayers? Online
);

/// <summary>Replication and observer collaborators owned by <see cref="TickLoop"/>.</summary>
internal sealed record TickReplicationHost(
    InterestManager Interest,
    TickSessions Sessions,
    ObserverDirectory Observers,
    Replicator Replicator,
    PartyNotices PartyNotices,
    MapViews MapViews
);

/// <summary>Persistence, recording, and tick-local state collaborators owned by <see cref="TickLoop"/>.</summary>
internal sealed record TickPersistenceHost(
    TickCharacterPersistence Persistence,
    SavedStates States,
    TickRecorder? Recorder,
    UtcGameDay? GameDay,
    ModerationCache? Moderation
);

/// <summary>Forwards the latest tick number from <see cref="TickLoop"/> once attached.</summary>
internal sealed class TickLoopClock
{
    private TickLoop? _loop;

    public Tick LastTick => _loop?.LastTick ?? Tick.Zero;

    public void Attach(TickLoop loop) => _loop = loop;
}
