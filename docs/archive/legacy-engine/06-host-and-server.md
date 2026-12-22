# Host & Server (Composition Root, Gameplay Services, Replication)

## 1. Purpose & Scope

This document covers the authoritative server runtime: the process entry point (`CryBits.Server`), the dependency-injection composition root, the gameplay services that answer client packets, the simulation tick loop, and the replication layer that turns simulation state into server packets. In scope: every file in `src/CryBits.Server/**` (8 files) and `src/CryBits.Host/**` (31 files).

Out of scope: the simulation systems themselves (`CryBits.Simulation/Systems/**`), the packet unions and `MemoryPack` wire format (`CryBits.Protocol`), the transport implementation (`CryBits.Transport/Udp`), and persistence repositories (`CryBits.Persistence`). They are referenced here only where this subsystem calls into them. The client, editors, and launcher are out of scope except where they instantiate Host types (see §2).

## 2. Position in the Architecture

`CryBits.Host` is a class library (`src/CryBits.Host/CryBits.Host.csproj`) with no `OutputType`; `CryBits.Server` is the only executable that hosts it in a dedicated process.

| Direction | Project | Evidence |
|---|---|---|
| Host references | `CryBits.Definitions`, `CryBits.Protocol`, `CryBits.Transport`, `CryBits.Simulation`, `CryBits.Persistence` | `src/CryBits.Host/CryBits.Host.csproj:22-28` |
| Server references | `CryBits.Host`, `CryBits.Definitions`, `CryBits.Protocol`, `CryBits.Transport` | `src/CryBits.Server/CryBits.Server.csproj:24-29` |
| Referenced by | `CryBits.Server`, `CryBits.Client.Launcher` | `InternalsVisibleTo` in `src/CryBits.Host/CryBits.Host.csproj:18-21` |
| Referenced by (offline) | `CryBits.Client.Launcher.Offline.EmbeddedHostRunner` constructs `WorldHost`, all services and a `PacketDispatcher` by hand, in-process over a loopback transport | `src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:71-128` |
| Never references | Simulation never references Host (no `WorldHost`/`CryBits.Host` usage under `src/CryBits.Simulation/**`) | one-way dependency Host → Simulation |

Runtime processes:

| Process | Role |
|---|---|
| `CryBits.Server` (console) | Authoritative world; UDP listener via `UdpTransport`; console command loop on a background thread |
| `CryBits.Client.Launcher` | Embedded/offline host: same `WorldHost` + services + dispatcher, no `CryBits.Server` involved, transport is a loopback pair (`EmbeddedHostRunner.cs:84-128`) |

`CryBits.Host` declares `[assembly: InternalsVisibleTo("CryBits.Server")]` and `...("CryBits.Client.Launcher")`, which is why internal types (`PacketDispatcher`, `AuthService`, `Session.ReplicationState`, `HostPipelineBuilder`, `WorldInitializer`, `DeltaReplicator`, `DeltaEncoder`, `AckHandler`) are usable from those two assemblies (`src/CryBits.Host/CryBits.Host.csproj:18-21`).

## 3. Key Concepts & Vocabulary

| Term | Definition | Where defined |
|---|---|---|
| Session | One connected client: transport session id, optional `Account`, optional in-world `Character`, replication state | `src/CryBits.Host/Core/Session.cs:10-33` |
| Account | Authenticated identity: username, BCrypt hash, `Access` level, cached character slots | `src/CryBits.Host/Core/Account.cs:5-16` |
| Intent | Immutable command record produced from client input (`MoveIntent`, `ChatMessageIntent`, …) that simulation systems consume from `Tick.Intents` | `src/CryBits.Simulation/Intents/Intent.cs:5` |
| Intent tag | Wire byte identifying an intent CLR type; registered once at process start in `Program.cs` | `src/CryBits.Protocol/Serialization/IntentRegistry.cs:3-22`, `src/CryBits.Server/Program.cs:32-56` |
| Funnel | `IntentFunnel`, the lock-protected hand-off queue between packet-handler code and the tick loop | `src/CryBits.Host/Ingress/IntentFunnel.cs:5-29` |
| Tick | One simulation step: number, intent buffer, event buffer | `src/CryBits.Simulation/Core/Tick.cs:5` |
| `CurrentTick` | The `Tick` being executed right now, set for the whole duration of `WorldHost.Tick()` | `src/CryBits.Host/Core/WorldHost.cs:21,49,58` |
| Dirty set | `world.Dirty` entity ids marked on any component `Set`/`Remove`/`Destroy`; cleared once per tick by `DeltaReplicator` | `src/CryBits.Simulation/Core/DirtyTracking.cs:3-11`, cleared at `src/CryBits.Host/Replication/DeltaReplicator.cs:32` |
| Chunk | 32×32 tile block; the unit of both spatial indexing and map streaming | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12` |
| AOI / interest | The 5×5 chunk square around an observer's chunk that defines which entities it can see | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:53-60`, used at `src/CryBits.Host/Replication/InterestManager.cs:19-20` |
| Chunk subscription | Per-observer `HashSet<ChunkCoord>` of currently streamed chunks, diffed each replicated tick into entered/left sets | `src/CryBits.Host/Replication/InterestManager.cs:11,14-31` |
| Keyframe | Full snapshot of every entity on a map, sent only when a character enters the world | `src/CryBits.Host/Replication/DeltaEncoder.cs:72-96`, sent at `src/CryBits.Host/Services/CharacterService.cs:262-265` |
| Delta | Per-observer incremental packet containing added/changed entities, removed component tags, removed entities | `src/CryBits.Protocol/Packets/Server/DeltaPacket.cs:5-14` |
| `BaselineTick` | Tick number the delta was computed against; equals `ObserverState.LastAckedTick` | `src/CryBits.Host/Replication/DeltaEncoder.cs:18` |
| `LastAckedTick` | Highest delta tick the client confirmed via `AckPacket`; also used as a component-version watermark | `src/CryBits.Host/Replication/ObserverState.cs:5`, updated in `src/CryBits.Host/Network/Handlers/AckHandler.cs:12` |
| Component tag | Byte tag per component CLR type, used inside `KeyframePacket`/`DeltaPacket` payloads | `src/CryBits.Protocol/Serialization/ComponentTypeRegistry.cs:3-17` |

## 4. Directory & File Map

### 4.1 `src/CryBits.Host/Core`

| File | Lines | Responsibility |
|---|---|---|
| `Account.cs` | 17 | Authenticated account record plus nested `CharacterSlot` struct (name + texture index) shown at character select |
| `Session.cs` | 34 | Per-connection mutable state: `Account`, `InEditor`, `Character`, `IsPlaying`, internal `ReplicationState` |
| `SessionManager.cs` | 22 | Ordered session list (`List<Session>`) plus `EntityId → Session` map; `IEnumerable<Session>` |
| `WorldHost.cs` | 60 | Owns `World`, `ITransport`, `TickPipeline`, `SessionManager`, `PackageSender`, `IntentFunnel`, `TickDriver`; `Tick()` body |
| `WorldInitializer.cs` | 18 | Clears `World.MapDefs`, refills from `World.Catalog.Maps`, spawns one NPC entity per `MapNpc` |

### 4.2 `src/CryBits.Host` (root)

| File | Lines | Responsibility |
|---|---|---|
| `DataLoader.cs` | 35 | Reads maps (file repo) and classes/NPCs/items/shops (JSON content repo) into `DefinitionCatalog` |
| `HostPipelineBuilder.cs` | 38 | Static factory assembling the 16-system `TickPipeline`, `DeltaReplicator` last |

### 4.3 `src/CryBits.Host/Hosting`

| File | Lines | Responsibility |
|---|---|---|
| `LoggingConfiguration.cs` | 33 | `AddCryBitsLogging` extension: clears providers, adds ZLogger console (timestamp + level prefix) and optional daily rolling file |

### 4.4 `src/CryBits.Host/Ingress`

| File | Lines | Responsibility |
|---|---|---|
| `IntentFunnel.cs` | 30 | `lock`-guarded `List<Intent>`; `Submit` from packet thread, `Drain` returns an `IntentBuffer` and clears |
| `IntentIngress.cs` | 60 | The single `IntentPacket` handler: resolves tag → CLR type, MemoryPack-deserializes, intercepts trade/party intents, funnels the rest with `SourceEntityId` overwritten |

### 4.5 `src/CryBits.Host/Network`

| File | Lines | Responsibility |
|---|---|---|
| `PacketDispatcher.cs` | 94 | Reflects `[PacketHandler]` methods, compiles `(Session, IClientPacket)` delegates, deserializes+dispatches bytes |
| `PackageSender.cs` | 47 | Serializes `IServerPacket` and sends to a session / entity / all playing sessions / everyone on a map |
| `Handlers/AckHandler.cs` | 14 | Applies `AckPacket.LastReceivedTick` to `ObserverState.LastAckedTick` if newer |
| `Senders/AccountSender.cs` | 37 | `CharactersPacket`, `CreateCharacterPacket`, `JoinPacket`, `JoinGamePacket` |
| `Senders/AuthSender.cs` | 20 | `AlertPacket` (+ optional `transport.Disconnect`) and server `ConnectPacket` |
| `Senders/ChatSender.cs` | 50 | `MessagePacket` to one entity/session, to a map, to all, and private-message routing |
| `Senders/ContentSender.cs` | 52 | `MapPacket`/`MapsPacket` (chunk-stripped unless editor), `MapRevisionPacket`, `ClassesPacket`, `ItemsPacket`, `NpcsPacket`, `ShopsPacket` |

### 4.6 `src/CryBits.Host/Replication`

| File | Lines | Responsibility |
|---|---|---|
| `ChunkPayloadBuilder.cs` | 31 | Builds `ChunkPayload` from `Map.Chunks` (tiles MemoryPack-serialized, weather/fog/lighting overrides) |
| `DeltaEncoder.cs` | 103 | Builds `DeltaPacket` per observer (Added/Changed + removals + entities leaving view) and `KeyframePacket` snapshots |
| `DeltaReplicator.cs` | 101 | Final pipeline system: on dirty-or-events, per-session interest diff, chunk payloads, evictions, delta send, event fanout, `Dirty.Clear()` |
| `EventFanout.cs` | 66 | Converts `PlayerWarpedEvent` → map/map-revision/chunk payloads and `ChatMessageEvent` → `MessagePacket` |
| `InterestManager.cs` | 50 | Tracks per-observer chunk subscriptions and returns entered/left diffs; exposes observable entities |
| `ObserverState.cs` | 8 | Per-session replication cursor: `LastAckedTick`, `KnownEntities` (server ids) |

### 4.7 `src/CryBits.Host/Scheduling`

| File | Lines | Responsibility |
|---|---|---|
| `TickDriver.cs` | 23 | `PeriodicTimer` loop at 20 Hz calling `WorldHost.Tick()` inside try/catch |

### 4.8 `src/CryBits.Host/Services`

| File | Lines | Responsibility |
|---|---|---|
| `AuthService.cs` | 141 | Login (BCrypt verify, duplicate-session check, editor vs client payload), registration, account row insert |
| `CharacterService.cs` | 287 | Create/list/select/delete characters, spawn into world (`Join`), send initial world payloads, save-and-remove (`Leave`) |
| `ContentService.cs` | 162 | Editor-gated CRUD of classes/maps/NPCs/items/shops plus read requests |
| `Party/PartyService.cs` | 163 | Invite/accept/decline/leave state machine, party broadcasts, `XpShareIntent` injection |
| `Party/PartySession.cs` | 9 | `Members` list + `Leader` |
| `Trade/TradeService.cs` | 150 | Invite/accept/decline/leave, offer bookkeeping, both-confirmed commit via `TradeCommitIntent` |
| `Trade/TradeSession.cs` | 18 | Two entity ids, two offer slot arrays, two `TradeStatus` fields |

### 4.9 `src/CryBits.Server`

| File | Lines | Responsibility |
|---|---|---|
| `Program.cs` | 170 | Top-level statements: intent tag registration, DI container, `ServerContext` wiring, console thread, `app.RunAsync` |
| `Server.cs` | 112 | `IHostedService`: ordered startup, transport event handlers, tick loop start, shutdown; session lifecycle callbacks |
| `ConsoleLoop.cs` | 15 | Blocking `Console.ReadLine()` loop on a background thread calling `CommandDispatcher.Dispatch` |
| `Commands/CommandDispatcher.cs` | 107 | CommandLineParser-based verb dispatch, `help`, usage synthesis |
| `Commands/IConsoleCommand.cs` | 7 | Single `Execute()` method |
| `Commands/DefineAccessCommand.cs` | 33 | `defineaccess <playerName> <level>`; mutates the in-memory `Account.AccessLevel` of an online player |
| `Commands/SeedCommand.cs` | 303 | `seed [-f]`; writes starter items, shop, NPCs, 5-chunk map, two classes to disk and re-initializes the world |
| `Commands/ServerContext.cs` | 12 | Static `Host`, `Catalog`, `LoggerFactory` hand-off to command instances |

## 5. Core Types

### 5.1 `CryBits.Host.Core.WorldHost` (public sealed class)

```csharp
public WorldHost(ITransport transport, World simulation, TickPipeline pipeline,
    SessionManager sessions, PackageSender packageSender, ILogger<TickDriver> tickDriverLogger);

public World Simulation { get; }
public ITransport Transport { get; }
public TickPipeline Pipeline { get; }
public SessionManager Sessions { get; }
public PackageSender PackageSender { get; }
public IntentFunnel IntentFunnel { get; } = new();
public Tick? CurrentTick { get; set; }
public EntityRegistry Entities => Simulation.Entities;
public Dictionary<Guid, Map> Maps => Simulation.MapDefs;
public EntityId? FindPlayer(string name);
public void StartTickLoop(CancellationToken ct);   // fire-and-forget: _ = _tickDriver.MainAsync(ct)
public void Tick();
```

The constructor creates its own `TickDriver(this, tickDriverLogger)` (`WorldHost.cs:37`), so the driver is not a DI service. `StartTickLoop` discards the returned task (`WorldHost.cs:40-43`), so loop faults are only observed through `TickDriver`'s internal try/catch.

`Tick()` is the entire simulation step (`WorldHost.cs:45-59`):

```csharp
Simulation.TickCount++;
var tick = new Tick(Simulation.TickCount, new IntentBuffer(), new EventBuffer());
CurrentTick = tick;                 // non-null during poll + pipeline
Transport.Poll();                   // <- client packets are handled here, synchronously
var funnelIntents = IntentFunnel.Drain();
foreach (var intent in funnelIntents.All) tick.Intents.Enqueue(intent);
Pipeline.Execute(Simulation, tick);
CurrentTick = null;
```

### 5.2 `CryBits.Host.Core.Session` / `SessionManager` / `Account`

`Session(Guid id)` is a mutable bag: `Account?`, `bool InEditor`, `EntityId? Character`, computed `bool IsPlaying => Character is not null`, and `internal ObserverState? ReplicationState` (`Session.cs:10-33`). It has no locking and no identity beyond the transport-assigned `Guid`.

`SessionManager` keeps two independent stores (`SessionManager.cs:8-18`):

| Member | Backing store | Used by |
|---|---|---|
| `Add`/`Remove`/`Find`/indexer/`GetEnumerator` | `List<Session> _sessions` | `Server` callbacks, `PackageSender`, `ContentService`, `DeltaReplicator`, `DefineAccessCommand` |
| `Register`/`Unregister`/`Get(EntityId)` | `Dictionary<EntityId, Session> _entityMap` | `CharacterService.Join/Leave`, `PackageSender.ToPlayer(EntityId,…)`, `EventFanout`, `TradeService`, `PartyService` |

`Account` holds `Username`, `PasswordHash`, `AccessLevel` (`CryBits.Definitions.Common.Access` = `None`/`Editor`/`Administrator`) and a `List<CharacterSlot>` cache loaded from the repository at login (`Account.cs:5-16`).

### 5.3 `CryBits.Host.Network.PacketDispatcher` (internal sealed)

```csharp
internal int Count { get; }
internal void Register(object handler);
internal void Dispatch(Session session, byte[] data);
private static Action<Session, IClientPacket> BuildInstanceHandler(MethodInfo method, object instance);
```

Single dictionary `Dictionary<Type, Action<Session, IClientPacket>> _handlers`, keyed by concrete client packet type (`PacketDispatcher.cs:14`). Registration scans `BindingFlags.Instance | NonPublic | Public` methods for `[PacketHandler]` (`PacketDispatcher.cs:20-22`), requires exactly one parameter assignable to `IClientPacket` (`:26-30`), rejects duplicate packet types (`:34-37`), and compiles a delegate (`:39`).

`BuildInstanceHandler` (`PacketDispatcher.cs:54-93`) supports exactly two shapes:

| First parameter | Emitted expression | Behavior |
|---|---|---|
| `Session` | `Call(instance, method, session, Convert(packet, TPacket))` (`:63-70`) | Always invoked |
| `EntityId` | `IfThen(session.Character.HasValue, Block{ entityId = session.Character.Value; Call(...) })` (`:72-88`) | Silently skipped when the session has no character |
| anything else | throws `InvalidOperationException` (`:90-92`) | Startup failure |

Dispatch deserializes with `PacketSerializer.Deserialize<IClientPacket>(data)` (MemoryPack union on `IClientPacket`), then looks up by `packet.GetType()`; unknown types log a warning and are dropped (`PacketDispatcher.cs:43-52`).

### 5.4 `CryBits.Host.Network.PackageSender` (public sealed)

```csharp
public void ToPlayer(Session session, IServerPacket packet, DeliveryChannel delivery = DeliveryChannel.ReliableOrdered);
public void ToPlayer(EntityId entityId, IServerPacket packet, DeliveryChannel delivery = DeliveryChannel.ReliableOrdered);
public void ToAll(IServerPacket packet, DeliveryChannel delivery = DeliveryChannel.ReliableOrdered);
public void ToMap(Guid mapId, IServerPacket packet, DeliveryChannel delivery = DeliveryChannel.ReliableOrdered);
```

`ToPlayer(EntityId,…)` resolves through `sessions.Get(entityId)!` (null-forgiving; `PackageSender.cs:23`). `ToAll` filters `IsPlaying`; `ToMap` filters `IsPlaying && Character.HasValue` and compares `Position.MapId` (`:31-45`). Every method re-serializes per call except `ToAll`/`ToMap`, which serialize once.

### 5.5 Senders

| Type | Visibility | Methods |
|---|---|---|
| `AccountSender` | internal | `Characters(Session)`, `CreateCharacter(Session)`, `Join(Session, EntityId)`, `JoinGame(Session)` |
| `AuthSender` | internal | `Alert(Session, string, bool disconnect = true)` — sends then optionally `transport.Disconnect`; `Connect(Session)` |
| `ChatSender` | public | `Message(EntityId, text, Color)`, `SendMessage(Session, text, int argb)`, `MessageMap`, `MessageGlobal`, `MessagePrivate` |
| `ContentSender` | internal | `Map(session, map, editor=false)`, `Maps`, `MapRevision`, `Classes`, `Items`, `Npcs`, `Shops` |

`ContentSender.Map`/`Maps` deliberately drop chunk data for non-editor sessions: `map with { Chunks = [] }` (`ContentSender.cs:16,23`). `ChatSender.MessageMap`, `MessageGlobal`, and `MessagePrivate` have no call sites in the repository; chat text reaches clients through `ChatSystem` → `ChatMessageEvent` → `EventFanout` instead.

### 5.6 `IntentFunnel` / `IntentIngress`

`IntentFunnel` is the only lock in the Host (`IntentFunnel.cs:7`): `Submit(Intent)` appends under `_lock`; `Drain()` copies to a new `IntentBuffer` and clears under `_lock`. It exists so packet handling and any non-tick caller can enqueue work that the tick loop will pick up.

`IntentIngress.Handle(EntityId, IntentPacket)` (`IntentIngress.cs:20-59`) is the sole client→simulation bridge:

1. `IntentRegistry.GetTypeForTag(packet.IntentTag)`; unknown tag → warning, return (`:23-28`).
2. `MemoryPackSerializer.Deserialize(intentType, packet.Data)`; failure → error log, return (`:30,55-58`).
3. Trade intents (`TradeInvite/Accept/Decline/Leave/Offer/OfferState`) are executed immediately against `TradeService` (`:32-43`).
4. Party intents (`PartyInvite/Accept/Decline/Leave`) are executed immediately against `PartyService` (`:44-51`).
5. Everything else is `funnel.Submit(intent with { SourceEntityId = entityId })` (`:53`), which overwrites any client-supplied source id.

### 5.7 Replication types

`ObserverState` (`ObserverState.cs:3-8`) is two fields: `long LastAckedTick` and `HashSet<long> KnownEntities` (server-side entity ids known to the client). It is created in `CharacterService.Join` (`CharacterService.cs:260`) and nulled in `Leave` (`:163`).

`InterestManager` (`InterestManager.cs:8-44`) holds `ChunkGrid _grid = world.SpatialGrid`, `Dictionary<EntityId, HashSet<ChunkCoord>> _subscriptions`, and `private const int AoiRadius = 2` which is declared but never passed to `GetNeighborhood` (`:12`); the effective radius comes from `ChunkGrid.GetNeighborhood(center, radius = 2)` (`ChunkGrid.cs:53`).

`SubscriptionDiff` is a `record` with `HashSet<ChunkCoord> Entered`/`Left` (`InterestManager.cs:46-50`).

`DeltaReplicator` implements `ISimulationSystem` (`Execute(World, Tick)`) and is registered as the last pipeline system (`HostPipelineBuilder.cs:35`). Its constructor takes `World, SessionManager, DeltaEncoder, EventFanout, ITransport, InterestManager` (`DeltaReplicator.cs:13-19`).

`EventFanout` takes `SessionManager, ChatSender, ContentSender, ITransport` (`EventFanout.cs:14-18`).

`ChunkPayloadBuilder` is a static class with `Build(World, Guid mapId, short chunkX, short chunkY) → ChunkPayload?` returning `null` when the map or chunk is absent (`ChunkPayloadBuilder.cs:10-30`).

### 5.8 Services

| Type | Visibility | Constructor dependencies |
|---|---|---|
| `AuthService` | internal | `AuthSender, ContentSender, AccountSender, AccountRepository, CharacterRepository, DefinitionCatalog, WorldHost, ILogger` |
| `CharacterService` | internal | `ILogger, CharacterRepository, AuthSender, ContentSender, AccountSender, ChatSender, DefinitionCatalog, WorldHost, DeltaEncoder, InterestManager, ITransport, PartyService` |
| `ContentService` | internal | `AuthSender, ContentSender, ContentRepository, MapRepository, DefinitionCatalog, WorldHost, WorldInitializer` |
| `PartyService` | public | `IntentFunnel, PackageSender, ChatSender, SessionManager, World` |
| `TradeService` | public | `IntentFunnel, PackageSender, SessionManager, World` |

`TradeSession` (internal) holds `EntityA/EntityB`, `TradeSlot[] OfferA/OfferB` sized `MaxInventory` (30), and `TradeStatus StatusA/StatusB` initialised to `Waiting` (`TradeSession.cs:8-18`). `PartySession` (public) holds `List<EntityId> Members` seeded with the leader and `EntityId Leader` (`PartySession.cs:5-9`).

### 5.9 `TickDriver` (public sealed)

```csharp
public async Task MainAsync(CancellationToken ct)
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / SimulationConstants.TicksPerSecond));
    while (await timer.WaitForNextTickAsync(ct))
        try { host.Tick(); }
        catch (Exception ex) { logger.ZLogError(ex, $"Tick loop threw an exception"); }
}
```

`SimulationConstants.TicksPerSecond` is 20 (`src/CryBits.Simulation/SimulationConstants.cs:5`), so the period is 50 ms. The loop runs on whatever thread the `PeriodicTimer` continuation resumes on (thread pool; the loop body is synchronous). Exceptions never terminate the loop.

### 5.10 `Server` (internal sealed, `IHostedService`)

Primary constructor parameters (`Server.cs:15-24`): `ITransport`, `WorldHost`, `DataLoader`, `PacketDispatcher`, `WorldInitializer`, `CharacterService`, `DataConnection`, `IEnumerable<object> packetHandlers`, `ILogger<Server>`. It owns `CancellationTokenSource? _cts` created in `StartAsync` and cancelled in `StopAsync` (`:26,67,84`).

## 6. Execution Model / Control Flow

### 6.1 Composition root — every registration in order

All registrations are in the single `ConfigureServices` lambda in `src/CryBits.Server/Program.cs:60-131`. Every one is a singleton; there are no scoped or transient registrations.

| # | Registration | Lifetime | Line | Resolves to / depends on |
|---|---|---|---|---|
| 1 | `services.AddLogging(...)` + `logging.AddConfiguration(cfg.GetSection("Logging"))` + `AddCryBitsLogging(enableRollingFile: true)` | logging services | 62-66 | ZLogger console + rolling file |
| 2 | `AddSingleton<DefinitionCatalog>()` | singleton | 68 | empty catalog, filled by `DataLoader` |
| 3 | `AddSingleton(_ => SqliteConnection)` | singleton | 71-80 | creates `Directories.Database.Directory`, opens `Data Source={Directories.Database.FullName}`, executes `PRAGMA journal_mode=WAL;` |
| 4 | `AddSingleton(sp => new DataConnection(...))` | singleton | 81-83 | `DataOptions().UseSQLite(conn.ConnectionString, SQLiteProvider.Microsoft)`; separate connection from #3 |
| 5 | `AddSingleton<AccountRepository>()` | singleton | 86 | ← `DataConnection` |
| 6 | `AddSingleton<CharacterRepository>()` | singleton | 87 | ← `DataConnection` |
| 7 | `AddSingleton<ContentRepository>()` | singleton | 88 | parameterless (file-based, no ctor deps) |
| 8 | `AddSingleton<MapRepository>()` | singleton | 89 | parameterless |
| 9 | `AddSingleton<DataLoader>()` | singleton | 90 | ← ContentRepository, MapRepository, DefinitionCatalog, ILogger |
| 10 | `AddSingleton<ITransport>(_ => new UdpTransport())` | singleton | 92 | concrete `CryBits.Transport.Udp.UdpTransport` |
| 11 | `AddSingleton<World>()` | singleton | 94 | container supplies `DefinitionCatalog`; `bool enableDirtyTracking = true` is not registered so the ctor default applies → `world.Dirty` non-null |
| 12 | `AddSingleton(sp => sp.GetRequiredService<World>().Entities)` | singleton | 95 | alias for `EntityRegistry` |
| 13 | `AddSingleton<SessionManager>()` | singleton | 96 | empty list + map |
| 14 | `AddSingleton(sp => HostPipelineBuilder.Build(sp.GetRequiredService<DeltaReplicator>()))` | singleton | 97 | ← `DeltaReplicator`; factory runs at first resolution (during `WorldHost` construction) |
| 15 | `AddSingleton<PackageSender>()` | singleton | 98 | ← ITransport, SessionManager, EntityRegistry |
| 16 | `AddSingleton<WorldHost>()` | singleton | 99 | ← ITransport, World, TickPipeline, SessionManager, PackageSender, `ILogger<TickDriver>`; constructs `TickDriver` internally |
| 17 | `AddSingleton(sp => sp.GetRequiredService<WorldHost>().IntentFunnel)` | singleton | 100 | alias for the funnel created by `WorldHost` |
| 18 | `AddSingleton<WorldInitializer>()` | singleton | 101 | ← WorldHost |
| 19 | `AddSingleton<PacketDispatcher>()` | singleton | 103 | ← `ILogger<PacketDispatcher>`; empty handler dictionary until registration |
| 20 | `AddSingleton<AccountSender>()` | singleton | 105 | ← PackageSender |
| 21 | `AddSingleton<AuthSender>()` | singleton | 106 | ← PackageSender, ITransport |
| 22 | `AddSingleton<ChatSender>()` | singleton | 107 | ← PackageSender, EntityRegistry |
| 23 | `AddSingleton<ContentSender>()` | singleton | 108 | ← PackageSender |
| 24 | `AddSingleton<TradeService>()` | singleton | 110 | ← IntentFunnel, PackageSender, SessionManager, World |
| 25 | `AddSingleton<PartyService>()` | singleton | 111 | ← IntentFunnel, PackageSender, ChatSender, SessionManager, World |
| 26 | `AddSingleton<AuthService>()` | singleton | 112 | ← AuthSender, ContentSender, AccountSender, both repositories, DefinitionCatalog, WorldHost, ILogger |
| 27 | `AddSingleton<CharacterService>()` | singleton | 113 | ← see §5.8 (includes `PartyService`, not `TradeService`) |
| 28 | `AddSingleton<ContentService>()` | singleton | 114 | ← AuthSender, ContentSender, ContentRepository, MapRepository, DefinitionCatalog, WorldHost, WorldInitializer |
| 29 | `AddSingleton<DeltaEncoder>()` | singleton | 115 | ← World |
| 30 | `AddSingleton<EventFanout>()` | singleton | 116 | ← SessionManager, ChatSender, ContentSender, ITransport |
| 31 | `AddSingleton<InterestManager>()` | singleton | 117 | ← World |
| 32 | `AddSingleton<DeltaReplicator>()` | singleton | 118 | ← World, SessionManager, DeltaEncoder, EventFanout, ITransport, InterestManager |
| 33 | `AddSingleton<AckHandler>()` | singleton | 119 | no ctor deps |
| 34 | `AddSingleton<IntentIngress>()` | singleton | 120 | ← IntentFunnel, TradeService, PartyService, ILogger |
| 35 | `AddSingleton<CommandDispatcher>()` | singleton | 122 | ← `ILogger<CommandDispatcher>` |
| 36 | `AddSingleton<object>(sp => sp.GetRequiredService<AuthService>())` | singleton | 124 | handler registration, see below |
| 37 | `AddSingleton<object>(sp => sp.GetRequiredService<CharacterService>())` | singleton | 125 | handler registration |
| 38 | `AddSingleton<object>(sp => sp.GetRequiredService<ContentService>())` | singleton | 126 | handler registration |
| 39 | `AddSingleton<object>(sp => sp.GetRequiredService<AckHandler>())` | singleton | 127 | handler registration |
| 40 | `AddSingleton<object>(sp => sp.GetRequiredService<IntentIngress>())` | singleton | 128 | handler registration |
| 41 | `AddHostedService<Server>()` | singleton (`IHostedService`) | 130 | ← ITransport, WorldHost, DataLoader, PacketDispatcher, WorldInitializer, CharacterService, DataConnection, `IEnumerable<object>`, `ILogger<Server>` |

Dependency facts that constrain refactoring:

- `WorldHost` → `TickPipeline` → `DeltaReplicator` → (`World`, `DeltaEncoder`, `EventFanout`, `InterestManager`). `DeltaReplicator` receives the `World` from DI *and* the same `World` as `Execute` parameter; both are the singleton.
- `IEnumerable<object>` resolution returns the five `object` registrations in registration order: AuthService, CharacterService, ContentService, AckHandler, IntentIngress (`Program.cs:124-128`). A single `GetRequiredService<object>()` would return the **last** one (IntentIngress) — the "last registration wins" rule. Nothing calls `GetRequiredService<object>()`; only `Server`'s `IEnumerable<object>` parameter consumes them.
- The `AddSingleton<object>(sp => sp.GetRequiredService<T>())` pattern is what lets one injected list carry heterogeneous handler objects without a marker interface. The factory returns the exact singleton instance, so `PacketDispatcher` reflects the same `AuthService`/`CharacterService`/… that other services use.
- Two aliases point at objects owned by other singletons: `EntityRegistry` (`Program.cs:95`) and `IntentFunnel` (`Program.cs:100`). Anything injected with `IntentFunnel` shares `WorldHost.IntentFunnel`.

Handler registration → dispatch end-to-end:

```
Program.cs:124-128    5 × AddSingleton<object>(factory → existing service)
Program.cs:130        AddHostedService<Server>()
Server ctor          Server(..., IEnumerable<object> packetHandlers, ...)
Server.cs:57-58      foreach (handler in packetHandlers) dispatcher.Register(handler)
PacketDispatcher.cs:18-41
                      handler.GetType().GetMethods(Instance|NonPublic|Public)
                      .Where(m => GetCustomAttribute<PacketHandlerAttribute>() != null)
                      → find the IClientPacket parameter → key = that type
                      → BuildInstanceHandler(method, handler) compiled once
PacketDispatcher.cs:43-52
                      PacketSerializer.Deserialize<IClientPacket>(bytes) → runtime type → delegate
```

Registration must happen before the tick loop starts, because dispatch is what creates sessions' world state; `Server.StartAsync` registers handlers at `Server.cs:57-58` and starts ticking at `:68`.

`MemoryPack` union order is fixed by `[MemoryPackUnion(n, …)]` on `IClientPacket`/`IServerPacket` (`src/CryBits.Protocol/Packets/Client/IClientPacket.cs:5-24`, `.../Server/IServerPacket.cs:6-31`); the dispatcher never uses the tag as a dictionary key — it uses the deserialized CLR type.

### 6.2 Startup sequence — `Server.StartAsync`

`Program.cs` executes in this order before any hosted service starts:

| Step | Line | Detail |
|---|---|---|
| 1 | `Program.cs:32-56` | 25 `IntentRegistry.Register<T>(tag)` calls (Move=1 … ShopClose=25) as top-level statements — these run at assembly entry, before the host builder exists |
| 2 | `Program.cs:58` | `Host.CreateDefaultBuilder(args)` (appsettings + env configuration) |
| 3 | `Program.cs:60-131` | DI registrations (§6.1) |
| 4 | `Program.cs:133` | `builder.Build()` — container built, not yet started |
| 5 | `Program.cs:135-138` | `ILogger<Program>` resolved, `ServerContext.LoggerFactory` set, version log |
| 6 | `Program.cs:140-142` | `WorldHost` resolved → `World`, `TickPipeline`, `DeltaReplicator` etc. constructed; `ServerContext.Host` and `ServerContext.Catalog` set |
| 7 | `Program.cs:144-161` | `CancellationTokenSource`; Ctrl+C, `ProcessExit`, `UnhandledException`, `UnobservedTaskException` hooks |
| 8 | `Program.cs:163-165` | `CommandDispatcher.Register<DefineAccessCommand>().Register<SeedCommand>()` |
| 9 | `Program.cs:167-168` | background `Thread` running `ConsoleLoop.Run(dispatcher, cts.Token)` (`IsBackground = true`) |
| 10 | `Program.cs:170` | `await app.RunAsync(cts.Token)` → hosted service `StartAsync` |

Note: `WorldHost` is resolved eagerly at step 6, but `Server` is constructed by the host when `RunAsync` starts, before its `StartAsync` body runs. `Server`'s constructor requires `DataConnection`, so the `SqliteConnection`/`DataConnection` singletons are opened at that point — still **before** `Server.StartAsync` executes. That is why the connection factory itself creates the database directory (`Program.cs:73`) in addition to `Directories.Create()` (`Server.cs:42`).

`Server.StartAsync` ordered steps (`Server.cs:28-71`):

| Order | Line | Action | If moved/reordered |
|---|---|---|---|
| 1 | 30-38 | `Console.Title`, ASCII banner, `logger.ZLogInformation("Server starting")` | cosmetic |
| 2 | 42 | `Directories.Create()` — creates `BaseDir/Content` and `BaseDir` for `data.db` | content/DB paths would be missing for the file repositories used later |
| 3 | 45 | `SchemaBootstrap.EnsureCreated(dataConnection)` — creates `AccountModel`, `CharacterModel` tables with `CheckExistence` | login/character save would throw on missing tables |
| 4 | 49 | `ComponentTypes.RegisterDefault()` — 19 component tags (1-16, 19, 20, 21) | must precede the first replication; `DeltaEncoder` skips any component whose `ComponentTypeRegistry.Tag(type)` is null (`DeltaEncoder.cs:39-40,53-54`), so late registration silently drops components rather than throwing |
| 5 | 50 | `dataLoader.LoadAll()` — fills `DefinitionCatalog` maps/classes/NPCs/items/shops | `WorldInitializer` and all senders read the catalog |
| 6 | 51 | `worldInitializer.Initialize()` — `MapDefs.Clear()`, refill, spawn NPCs | must precede ticks so NPCs exist and `Maps` is populated |
| 7 | 53-54 | `transport.Start(config.Port, config.GameName, config.MaxPlayers)` | starts UDP listener; LiteNetLib callbacks only fire from `PollEvents`, which only `WorldHost.Tick` calls (`UdpTransport.cs:64`), so no packet can be handled before step 10 |
| 8 | 57-58 | `foreach (handler in packetHandlers) dispatcher.Register(handler)`; logs `dispatcher.Count` (19) | if this ran after step 10, early packets would deserialize but find no handler and be dropped with "Unknown packet tag" |
| 9 | 61-63 | `transport.OnConnected/OnDisconnected/OnDataReceived` subscribed | same reasoning: handlers are useless until these are wired; `OnSessionDataReceived` looks up the session that `OnConnected` created |
| 10 | 67-68 | `_cts = new CancellationTokenSource(); host.StartTickLoop(_cts.Token)` | first `Tick()` — `Poll()` starts delivering packets and the pipeline starts mutating the world |

`StartAsync` returns `Task.CompletedTask` (`:70`); the tick loop task is unreferenced.

### 6.3 Tick loop

```
PeriodicTimer(50ms)  ──►  TickDriver.MainAsync loop
                              │ try { host.Tick(); } catch { log only }
                              ▼
WorldHost.Tick()
  1. Simulation.TickCount++                          (WorldHost.cs:47)
  2. tick = new Tick(TickCount, new IntentBuffer(), new EventBuffer())  (:48)
  3. CurrentTick = tick                              (:49)
  4. Transport.Poll()                                (:51)
       └─ LiteNetLib PollEvents → PeerConnectedEvent / PeerDisconnectedEvent / NetworkReceiveEvent
          → Server.OnSessionConnected / OnSessionDisconnected / OnSessionDataReceived
          → PacketDispatcher.Dispatch(session, bytes) → [PacketHandler] method
  5. funnelIntents = IntentFunnel.Drain(); enqueue into tick.Intents   (:53-55)
  6. Pipeline.Execute(Simulation, tick)              (:56)
       16 systems in fixed order (HostPipelineBuilder.cs:20-35):
       VitalsRegen → NpcBrain → PathFollow → Movement → Combat → Aggro → Leveling → Death
       → Equipment → Inventory → GroundItem → Hotbar → Shop → Chat → NpcRespawn → DeltaReplicator
  7. CurrentTick = null                              (:58)
```

Consequences that follow directly from this order:

- Packet handlers execute **inside** `Transport.Poll()`, i.e. inside `Tick()`, on the same thread as the pipeline, *before* any system runs. A handler that mutates the world (spawn/destroy/`Set`) marks entities dirty; `DeltaReplicator`, being the last system, replicates those changes in the same tick.
- A handler that emits a tick event can do so because `CurrentTick` is already set: `CharacterService.Leave` uses `host.CurrentTick?.Events.Emit(new PlayerDisconnectedEvent(...))` (`CharacterService.cs:166-167`). `Leave` runs from `OnSessionDisconnected`, also inside `Poll()`.
- `CurrentTick` is non-null for the entire poll+pipeline window and null between ticks. Its only readers are `CharacterService.Leave` (`CharacterService.cs:166-167`) — nothing else in Host or Server reads it (`grep CurrentTick`).
- Because `TickDriver` catches everything, an exception thrown by a handler aborts the remaining `PollEvents` callbacks and the rest of the pipeline for that tick, is logged, and the loop continues on the next 50 ms tick. `CurrentTick` is left non-null in that case because line 58 is skipped.

Single-threaded guarantee — what actually touches `World`:

| Caller | Thread | Mutates `World`? | Evidence |
|---|---|---|---|
| `Pipeline.Execute` (16 systems incl. `DeltaReplicator`) | tick loop continuation (thread pool) | yes | `WorldHost.cs:56` |
| All 19 `[PacketHandler]` methods | same thread, inside `Transport.Poll()` | yes (spawn, destroy, component set/remove) | `WorldHost.cs:51`, `Server.cs:106-111` |
| `Server.OnSessionConnected` / `OnSessionDisconnected` | same thread, inside `Poll()` | yes (`Sessions.Add/Remove`, `CharacterService.Leave` → `Destroy`) | `Server.cs:89-104` |
| `Server.StopAsync` | host shutdown thread | yes — calls `CharacterService.Leave` for every playing session **before** cancelling the tick loop (`_cts?.Cancel()` is line 84, after the loop at 75-82) | `Server.cs:73-86` |
| `SeedCommand.Execute` | console thread | yes — `worldInitializer.Initialize()` clears `World.MapDefs` and spawns NPCs; also rewrites `DefinitionCatalog` | `SeedCommand.cs:49-53,291-299` |
| `DefineAccessCommand.Execute` | console thread | no `World` mutation; mutates `session.Account.AccessLevel` and reads `Sessions` | `DefineAccessCommand.cs:22-31` |
| `ContentService.WriteMaps` | tick thread (inside `Poll`) | yes — calls `worldInitializer.Initialize()` mid-tick | `ContentService.cs:49` |

So the world is single-threaded *only* with respect to the tick loop; the console thread (`ConsoleLoop`) and the host shutdown thread are not part of that guarantee. `SessionManager`'s `List`/`Dictionary` and `Session` fields have no synchronization.

The `IntentFunnel` lock is the only cross-thread hand-off primitive. In the `CryBits.Server` process, all `Submit` calls originate on the tick thread itself (`IntentIngress`, `TradeService`, `PartyService`), so the lock is uncontended in practice; the funnel is still the designated path for intents created outside system execution.

### 6.4 End-to-end packet path

```
 client bytes (UDP)
        │
        ▼
 UdpTransport.NetworkReceiveEvent            src/CryBits.Transport/Udp/UdpTransport.cs:46-53
   (Guid sessionId ← peer lookup, bytes = GetRemainingBytes)
        │  OnDataReceived(sessionId, bytes)
        ▼
 Server.OnSessionDataReceived                src/CryBits.Server/Server.cs:106-111
   session = host.Sessions.Find(s => s.Id == id)   // List scan
        │
        ▼
 PacketDispatcher.Dispatch(session, data)    src/CryBits.Host/Network/PacketDispatcher.cs:43-52
   MemoryPack deserialize → IClientPacket concrete type → compiled delegate
        │
        ├── Session-first handler  (auth / character / content / ack)
        │
        └── EntityId-first handler (IntentIngress)  [skipped if session.Character == null]
                 │  MemoryPack deserialize Intent
                 ├── trade/party intents → TradeService / PartyService  (immediate, on tick thread)
                 └── everything else → IntentFunnel.Submit(intent with { SourceEntityId = entityId })
                                              src/CryBits.Host/Ingress/IntentIngress.cs:53
        ▼
 WorldHost.Tick()                            src/CryBits.Host/Core/WorldHost.cs:45-59
   Poll() returns → IntentFunnel.Drain() → tick.Intents
        ▼
 TickPipeline.Execute                        src/CryBits.Host/HostPipelineBuilder.cs:20-35
   15 gameplay systems mutate World / emit SimEvents / mark dirty
        ▼
 DeltaReplicator.Execute (last)              src/CryBits.Host/Replication/DeltaReplicator.cs:21-33
   dirty maps → per-session InterestManager.Update
     ├─ entered chunks → ChunkPayloadBuilder.Build → ChunkPayload (ReliableOrdered)
     ├─ left chunks    → ChunkRevisionPacket{Version=-1}        (ReliableOrdered)
     └─ visible set    → DeltaEncoder.EncodeDelta → DeltaPacket (Sequenced)
   tick.Events → EventFanout
     ├─ PlayerWarpedEvent(NeedsMapData) → MapPacket + MapRevisionPacket + 5×5 ChunkPayload
     └─ ChatMessageEvent               → MessagePacket
   world.Dirty.Clear()
        ▼
 transport.Send(sessionId, bytes, DeliveryChannel)   src/CryBits.Host/Network/PackageSender.cs:13-18
        │
        ▼
 UdpTransport.Send → peer.Send(data, (DeliveryMethod)delivery)
```

### 6.5 Session lifecycle

```
Connection handshake (LiteNetLib connection request/accept over UDP)
  UdpTransport.PeerConnectedEvent → new Guid → OnConnected
  Server.OnSessionConnected: host.Sessions.Add(new Session(id))            Server.cs:89-93
        │
        ▼  AUTH
  client ConnectPacket {Username, Password, IsClientAccess}
  AuthService.Connect                                                     AuthService.cs:26-98
    1. accountRepository.Find(user)                  → null ⇒ Alert + transport.Disconnect
    2. duplicate online username check via Sessions.Find        (:40-45)
    3. session.Account = new Account{...} (hash, Access from DB) (:47-52)
    4. BCrypt.Verify(password, hash)                  → false ⇒ Alert + disconnect
    5. session.Account.AccessLevel = Access.Administrator       (:61)
    6a. editor path (IsClientAccess): AccessLevel < Editor ⇒ Alert;
        InEditor = true; Maps(editor=true) + Items + Shops + Classes + Npcs + ConnectPacket  (:65-80)
    6b. client path: load CharacterSlots from CharacterRepository.GetSlots, Classes,
        CharactersPacket; 0 slots ⇒ CreateCharacterPacket; else ConnectPacket              (:81-97)
        │
        ▼  CHARACTER SELECT
  CharacterUsePacket {CharacterIndex}
  CharacterService.CharacterUse → repository Find(account, name) → Join(session, data)     :111-120
        (or CreateCharacterPacket → CharacterService.CreateCharacter: repository Save, then Join: 42-108)
        │
        ▼  ENTER WORLD — CharacterService.Join                                 :230-273
    PlayerSpawner.Spawn(world, data) → EntityId                             :233
    Sessions.Register(entityId, session)   ── _entityMap[entityId] = session  :238
    session.Character = entityId                                            :239
    JoinPacket(playerId) → ItemsPacket → NpcsPacket → ShopsPacket → MapPacket (no chunks) :241-245
    5×5 neighborhood ChunkPayload (ReliableOrdered)                         :248-258
    session.ReplicationState = new ObserverState()                          :260
    KeyframePacket for every entity on the map (ReliableOrdered)            :262-265
    KnownEntities = keyframe entity ids                                     :267-268
    Remove<MapLoadingTag>; JoinGamePacket; ChatSender.Message(welcome)      :270-272
        │
        ▼  PLAY (see §6.4)
        │
        ▼  DISCONNECT
  UdpTransport.PeerDisconnectedEvent → OnDisconnected(Guid)
  Server.OnSessionDisconnected                                            Server.cs:95-104
    session = Sessions.Find(id); characterId = session?.Character
    if characterId != null → characterService.Leave(characterId)
    Sessions.Remove(session)
        │
        ▼
  CharacterService.Leave(entityId)                                        CharacterService.cs:149-173
    session = Sessions.Get(entityId); require session.Account
    if world.IsAlive(entityId) → WriteCharacterSave(session, entityId)    :155-159
    session.ReplicationState = null                                       :163
    interestManager.RemoveObserver(entityId)                              :164
    host.CurrentTick?.Events.Emit(PlayerDisconnectedEvent)                :166-167
    partyService.HandleDisconnect(entityId)                               :169
    Sessions.Unregister(entityId)   ── _entityMap.Remove                  :170
    world.Destroy(entityId)         ── components removed, spatial grid cleared  :171
    session.Character = null                                              :172
```

Synchronization between the three stores:

| Store | Written | Cleared |
|---|---|---|
| `Session.Character` | `CharacterService.Join` (`:239`) | `CharacterService.Leave` (`:172`) |
| `SessionManager._entityMap` | `Sessions.Register` (`:238`) | `Sessions.Unregister` (`:170`) |
| `Session.ReplicationState` | `Join` (`:260`) | `Leave` (`:163`) |
| `InterestManager._subscriptions` | lazily on first `Update(observer)` for a dirty map (`InterestManager.cs:29`) | `RemoveObserver` (`:33`) |
| `ObserverState.KnownEntities` | `Join` from keyframe (`:267-268`), and inside `EncodeDelta` as entities enter/leave view (`DeltaEncoder.cs:29,66`) | same |

`Server.StopAsync` performs the same `Leave` for every playing session before cancelling the loop (`Server.cs:75-82`), but does not remove sessions from `SessionManager`; the process is exiting.

An `AlertPacket` sent with the default `disconnect: true` (`AuthSender.cs:9-14`) calls `transport.Disconnect`, which removes the peer from `UdpTransport._peers` immediately (`UdpTransport.cs:72-79`); the resulting `PeerDisconnectedEvent` (next `PollEvents`) is what triggers `OnSessionDisconnected`.

### 6.6 Replication flow

`DeltaReplicator.Execute` early-outs when nothing is dirty and no events were emitted (`DeltaReplicator.cs:23-28`), so replication cost is zero on quiet ticks.

`DeltaPacket` shape (serialized as `IServerPacket`, union tag 24):

```csharp
class DeltaPacket { long TickNumber; long BaselineTick; Guid MapId;
                    List<EntityDelta> Entities; List<long> RemovedEntities; }
class EntityDelta { long EntityId; EntityKind Kind; DeltaAction Action;   // Added=0, Changed=1
                    List<ComponentData> Components; List<byte> RemovedTags; }
class ComponentData { byte Tag; byte[] Data; }                            // Data = MemoryPack of the component
```

Per dirty tick, for each playing session whose character's map is in the dirty-map set (`DeltaReplicator.cs:37-45`):

1. `InterestManager.Update(observerId)` recomputes `desired = GetNeighborhood(chunk(pos))` — radius 2 in both axes, i.e. 25 chunk coordinates, which are produced arithmetically and not clamped to loaded map bounds — diffs against `_subscriptions[observer]`, stores `desired` (`InterestManager.cs:14-31`, `ChunkGrid.cs:53-60`).
2. Each `Entered` chunk → `ChunkPayloadBuilder.Build` → `ChunkPayload` on `ReliableOrdered` (`DeltaReplicator.cs:51-52,85-93`).
3. Each `Left` chunk → `ChunkRevisionPacket{ Version = -1 }` on `ReliableOrdered` (`:53-54,95-100`) — version `-1` is the eviction signal.
4. `visible = InterestManager.GetObservableEntities(observerId)` = union of `SpatialGrid` contents over subscribed chunks (`InterestManager.cs:38-43`); empty ⇒ no delta.
5. `DeltaEncoder.EncodeDelta(mapId, tickNumber, observer, visible)` (`DeltaEncoder.cs:12-70`):
   - entity not alive ⇒ skipped and treated as not visible (`:24`);
   - `Action = Added` iff `KnownEntities.Add(serverId)` returns true, else `Changed` (`:29,34`);
   - for `Added`, **all** registered components are serialized; for `Changed`, only components whose `Entities.GetVersion(entityId, type) > observer.LastAckedTick` (`:42-43`);
   - for `Changed`, removal tags with `removalVersion > LastAckedTick` are added (`:49-56`);
   - a delta with no components and no removals is dropped from the packet (`:58`);
   - ids in `KnownEntities` that are no longer visible are appended to `RemovedEntities` and removed from `KnownEntities` (`:62-67`);
   - returns `null` when the packet would be empty (`:69`).
6. Non-null delta → serialized and sent on `DeliveryChannel.Sequenced` (`DeltaReplicator.cs:69-70`) — the only server packet on `Sequenced`. Note that this label maps to LiteNetLib `ReliableOrdered` because of the enum-ordinal mismatch (`03-protocol-and-transport.md` §5.6, `12-runtime-flows.md` §8.3).
7. After all sessions: `eventFanout.Fanout(tick, world)`, then `world.Dirty.Clear()` (`:30-32`).

Ack interaction:

```
server: DeltaPacket{ TickNumber = T, BaselineTick = observer.LastAckedTick }
client: applies, records LastAppliedServerTick = max(prev, T)
client: AckPacket{ LastReceivedTick = LastAppliedServerTick }      (src/CryBits.Client/Network/Senders/AckSender.cs:9-13)
server: AckHandler.Handle → if packet.LastReceivedTick > LastAckedTick then LastAckedTick = …   (AckHandler.cs:9-13)
```

`LastAckedTick` is used for exactly two things: the outgoing `BaselineTick` field and the component/removal version watermark in `EncodeDelta`. There is no per-tick delta history or backlog: a delta is encoded from current state against the ack watermark, so a stale ack simply widens the set of components re-sent. Because `KnownEntities` is mutated at encode time and deltas are not reliable, a dropped `Sequenced` delta can leave the client missing an entity that the server believes it knows; there is no re-add path except a new keyframe. The server emits `KeyframePacket` only from `CharacterService.Join` (`CharacterService.cs:263`); no handler responds to a client keyframe request (the client's `SnapshotApplier` requests one when `BaselineTick` is ahead of its applied tick, `src/CryBits.Client/Replication/SnapshotApplier.cs:45-49`, but no corresponding client packet exists in `IClientPacket`).

### 6.7 Console thread

- `Program.cs:167-168` creates a background `Thread` (default stack/priority, `IsBackground = true`) running `ConsoleLoop.Run(dispatcher, cts.Token)`.
- `ConsoleLoop.Run` writes `"Execute: "` and blocks on `Console.ReadLine()`; it ignores `ct` except in the `while` condition, so a cancelled loop still blocks in `ReadLine` until the process exits (`ConsoleLoop.cs:9-13`).
- Commands are instantiated by `CommandLineParser` from registered `Type`s, so each command needs a parameterless constructor; both commands get their dependencies through `ServerContext` statics instead of DI (`DefineAccessCommand.cs:11`, `SeedCommand.cs:29-32`).
- The thread starts before `app.RunAsync`, so console commands can execute before `Server.StartAsync` has created directories/schema; `ServerContext.Host` and `Catalog` are already set at `Program.cs:141-142`.

### 6.8 Thread inventory

| Thread | Created at | Work | Tick-thread assumptions broken? |
|---|---|---|---|
| Tick-loop continuation (thread pool; one at a time) | `Program.cs:170` → `Server.StartAsync` → `WorldHost.StartTickLoop` (`WorldHost.cs:40-43`) | `Transport.Poll`, all packet handlers, full pipeline | — (this *is* the tick thread) |
| Console thread | `Program.cs:167-168` | `ReadLine`, `CommandDispatcher` → `DefineAccessCommand`, `SeedCommand` | yes — `SeedCommand` mutates `DefinitionCatalog`, `World.MapDefs` and spawns entities (`SeedCommand.cs:291-299`) |
| Host shutdown thread | `IHost.StopAsync` | `Server.StopAsync` → `CharacterService.Leave` per session | yes — runs before `_cts.Cancel()` (`Server.cs:75-84`) |
| LiteNetLib internal (if any) | `UdpTransport.Start` | none observed: callbacks are only raised from `PollEvents` (`UdpTransport.cs:64`) | no |

## 7. Data Model

### 7.1 In-memory session state

| Field | Type | Set when | Cleared when | Consumers |
|---|---|---|---|---|
| `Session.Id` | `Guid` | transport connect | session removed | `transport.Send/Disconnect`, logs |
| `Session.Account` | `Account?` | `AuthService.Connect/Register` | never (session discarded) | all Session-first handlers, `DefineAccessCommand` |
| `Session.InEditor` | `bool` | `AuthService.Connect` editor path (`AuthService.cs:73`) | never | `ContentService.RequestMap/RequestMaps`, `ContentSender.Map/Maps`, `EventFanout` |
| `Session.Character` | `EntityId?` | `CharacterService.Join` | `CharacterService.Leave` | `IsPlaying`, dispatcher `EntityId` gate, `PackageSender.ToMap`, `DeltaReplicator` |
| `Session.ReplicationState` | `ObserverState?` (internal) | `Join` | `Leave` and `AckHandler` guard | `AckHandler`, `DeltaReplicator` |

`ObserverState`: `long LastAckedTick` (default 0, monotonic via `AckHandler`), `HashSet<long> KnownEntities` (server ids, unbounded, pruned only when an entity leaves view — `DeltaEncoder.cs:62-67`).

### 7.2 Host-owned service state

| Owner | Field | Shape | Lifetime |
|---|---|---|---|
| `TradeService` | `_activeTrades` | `Dictionary<EntityId, TradeSession>` with **both** participants mapped to the same instance (`TradeService.cs:45-46`) | until commit/leave |
| `TradeService` | `_pendingInvitations` | `Dictionary<EntityId invitee, EntityId inviter>` (`:21,34`) | until accept/decline, or overwritten |
| `PartyService` | `_activeParties` | `List<PartySession>` (`:20`) | until ≤1 member remains (`:115-126`) |
| `PartyService` | `_pendingInvitations` | `Dictionary<EntityId invitee, EntityId inviter>` (`:21,56`) | until accept/decline/disconnect |
| `InterestManager` | `_subscriptions` | `Dictionary<EntityId, HashSet<ChunkCoord>>` (`:11`) | until `RemoveObserver` |
| `PacketDispatcher` | `_handlers` | `Dictionary<Type packet, Action<Session, IClientPacket>>` (`:14`) | process |

### 7.3 Persistence side effects

| Operation | Repository call | Effect |
|---|---|---|
| Login | `AccountRepository.Find(user)` | read `AccountModel` |
| Register | `AccountRepository.Save(new AccountModel{Username, PasswordHash = BCrypt hash, Access})` | `InsertOrReplace` (`AuthService.cs:130-135`) |
| Character list | `CharacterRepository.GetSlots(account)` | reads `CharacterModel` rows (`Account`+`Name`+`TextureNum` columns) |
| Character create | `CharacterRepository.Save(account, Character)` | JSON blob into `Data` column, `CreatedAt` preserved, `UpdatedAt` = now (`src/CryBits.Persistence/Repositories/CharacterRepository.cs:27-42`) |
| Character delete | `CharacterRepository.Delete(account, name)` | deletes row |
| **Only** world exit | `CharacterRepository.Save(account, Character)` from `WriteCharacterSave` | full state snapshot: position, level/xp/points, attributes, hp/mp, 30 inventory slots, equipment, 10 hotbar slots (`CharacterService.cs:175-228`) |
| Editor content write | `ContentRepository.SaveAll<T>` / `MapRepository.SaveAllMaps` | JSON files under `Content/` (`ContentService.cs:32,48,75,91,107`) |
| Seed | `ContentRepository.SaveAll` ×4 + `MapRepository.SaveAllMaps` | same files (`SeedCommand.cs:291-297`) |

There is no periodic autosave and no save-on-demand packet: `WriteCharacterSave` has exactly one caller, `CharacterService.Leave` (`CharacterService.cs:157`).

### 7.4 Wire shapes owned here

| Packet | Fields | Producer |
|---|---|---|
| `DeltaPacket` | `TickNumber`, `BaselineTick`, `MapId`, `Entities[EntityDelta]`, `RemovedEntities[long]` | `DeltaReplicator.SendDelta` |
| `KeyframePacket` | `TickNumber`, `MapId`, `Entities[KeyframeEntity]` | `DeltaEncoder.EncodeKeyframe` |
| `ChunkPayload` | `MapId`, `ChunkX`, `ChunkY`, `Version`, `TileData` (MemoryPack of `TileData[32,32]`), `WeatherOverride`, `FogOverride`, `LightingOverride` | `ChunkPayloadBuilder` |
| `ChunkRevisionPacket` | `MapId`, `ChunkX`, `ChunkY`, `Version` (`-1` = evict) | `DeltaReplicator.SendChunkEviction` |
| `IntentPacket` (client→server) | `byte IntentTag`, `byte[] Data` (MemoryPack intent payload) | client |

`EntityKind` is inferred from component presence: `PlayerTag` → Player, `NpcTag` → Npc, `GroundItemTag` → GroundItem, otherwise Player (`DeltaEncoder.cs:98-102`).

## 8. Contracts & Boundaries

| Contract | Shape | Implementors / consumers |
|---|---|---|
| `ITransport` | `Start`, `Stop`, `Poll`, `Send(Guid, byte[], DeliveryChannel)`, `Disconnect`, events `OnConnected`/`OnDisconnected`/`OnDataReceived` | `UdpTransport` (server), loopback transports (launcher); consumed by `WorldHost`, `PackageSender`, `AuthSender`, `CharacterService`, `DeltaReplicator`, `EventFanout` |
| `[PacketHandler]` | Attribute on an `internal`/`public` **instance** method with exactly two parameters: `Session` or `EntityId`, then an `IClientPacket` subtype | 19 methods across 5 objects (§8.2) |
| `IEnumerable<object>` | DI contract that carries handler objects into `Server` | `Program.cs:124-128` → `Server.cs:24,57-58` |
| `ISimulationSystem` | `void Execute(World, Tick)` | `DeltaReplicator` plus 15 simulation systems (`HostPipelineBuilder.cs:20-35`) |
| `IConsoleCommand` | `void Execute()` with `[Verb]`-decorated properties | `DefineAccessCommand`, `SeedCommand`; dispatched by `CommandDispatcher` |

No Host type raises its own events; the only events consumed are the three `ITransport` callbacks and `World.Events` component lifecycle events (used inside the simulation and for `ChunkGrid` maintenance).

Public surface leakage notes:

- `PackageSender` is `public` and exposes `DeliveryChannel` (from `CryBits.Transport`) and `IServerPacket` in its signatures; `ChatSender` is `public` and takes `System.Drawing.Color`.
- `SessionManager` is `public` but mutable via `Add/Remove/Register/Unregister`, and it exposes `Session` objects whose `ReplicationState` is internal — external assemblies can see sessions but not replication state.
- `Session` is `public`; `Session.ReplicationState` is `internal`, guarded by `InternalsVisibleTo`.
- `PacketDispatcher`, all services except `PartyService`/`TradeService`, `DeltaReplicator`, `DeltaEncoder`, `AckHandler`, `WorldInitializer`, `HostPipelineBuilder`, `DataLoader`(public), `LoggingConfiguration`(public) — mixed visibility: `DataLoader`, `LoggingConfiguration`, `WorldHost`, `PackageSender`, `ChatSender`, `InterestManager`, `ChunkPayloadBuilder`, `TickDriver`, `SessionManager`, `Session`, `Account`, `PartyService`, `TradeService`, `PartySession` are `public`; `PacketDispatcher`, `AuthService`, `CharacterService`, `ContentService`, `AckHandler`, `IntentIngress`(public), `DeltaReplicator`, `DeltaEncoder`, `EventFanout`, `ObserverState`, `TradeSession`, `WorldInitializer`, `HostPipelineBuilder`, senders except `ChatSender` are `internal`.
- `CryBits.Host.csproj` references `LiteNetLib` (`:14`) but no Host source file contains `using LiteNetLib`; transport details stay in `CryBits.Transport`.
- `PacketDispatcher` requires `Session` and `EntityId`; `EntityId` lives in `CryBits.Simulation.Core`, so the network layer's delegate signature leaks a simulation type.
- The offline host duplicates this boundary by calling `dispatcher.Register(...)` manually for AuthService, CharacterService, AckHandler, IntentIngress (`EmbeddedHostRunner.cs:94-118`) — `ContentService` is not registered there.

### 8.1 Outgoing packets → producer → trigger

| Packet (`IServerPacket` union tag) | Producing code | Trigger |
|---|---|---|
| `CreateCharacterPacket` (0) | `AccountSender.CreateCharacter` | login with 0 character slots (`AuthService.cs:90-94`); successful register (`AuthService.cs:139`); `CharacterCreatePacket` under max slots (`CharacterService.cs:131-132`) |
| `CharactersPacket` (1) | `AccountSender.Characters` | login with ≥1 slot (`AuthService.cs:88`); after `CharacterDeletePacket` (`CharacterService.cs:146`) |
| `ConnectPacket` (2) | `AuthSender.Connect` | successful login from editor (`AuthService.cs:79`) or from client with ≥1 slot (`:96`) |
| `AlertPacket` (3) | `AuthSender.Alert` | unknown user, duplicate login, wrong password, editor access denied, name length/duplicate name, delete confirmation, content permission denial |
| `MessagePacket` (4) | `ChatSender.Message`; `ChatSender.SendMessage` via `EventFanout` | world-join welcome (`CharacterService.cs:272`), party/trade notices, `ChatMessageEvent` from `ChatSystem`/`ShopSystem`/`CombatSystem` (`EventFanout.cs:27-32`) |
| `MapsPacket` (5) | `ContentSender.Maps` | editor login (`AuthService.cs:74`); `RequestMapsPacket` (`ContentService.cs:142`) |
| `MapPacket` (6) | `ContentSender.Map` | world join (`CharacterService.cs:245`); `RequestMapPacket` (`ContentService.cs:125,133`); editor `WriteMapsPacket` broadcast (`ContentService.cs:55,61`); `PlayerWarpedEvent` (`EventFanout.cs:44`) |
| `MapRevisionPacket` (7) | `ContentSender.MapRevision` | `PlayerWarpedEvent` (`EventFanout.cs:45`) |
| `PartyPacket` (8) | `PartyService` | accept (`PartyService.cs:85` via broadcast), leave with ≥2 members (`:132`), self-clear on leave (`:113`), remaining member clear on disband (`:122`) |
| `PartyInvitationPacket` (9) | `PartyService.HandleInvite` | `PartyInviteIntent` (`:59`) |
| `JoinGamePacket` (10) | `AccountSender.JoinGame` | end of `CharacterService.Join` (`:271`) |
| `ClassesPacket` (11) | `ContentSender.Classes` | login (both paths), `CharacterCreatePacket`, `WriteClassesPacket` broadcast, `RequestClassesPacket` |
| `NpcsPacket` (12) | `ContentSender.Npcs` | editor login, world join, `WriteNpcsPacket` broadcast, `RequestNpcsPacket` |
| `ItemsPacket` (13) | `ContentSender.Items` | editor login, world join, `WriteItemsPacket` broadcast, `RequestItemsPacket` |
| `JoinPacket` (14) | `AccountSender.Join` | `CharacterService.Join` (`:241`) — carries the player's `EntityId.Value` |
| `ShopsPacket` (15) | `ContentSender.Shops` | editor login, world join, `WriteShopsPacket` broadcast, `RequestShopsPacket` |
| `ShopOpenPacket` (16) | — | **no producer in `src/`**; `ShopSystem.Open` only sets `ShopState` on the entity (`ShopSystem.cs:54-57`) |
| `TradePacket` (17) | `TradeService` | accept (`:48-49`, `State=true`), leave (`:64-65`), commit cleanup (`:147-148`) |
| `TradeInvitationPacket` (18) | `TradeService.HandleInvite` | `TradeInviteIntent` (`:37`) |
| `TradeStatePacket` (19) | `TradeService` | decline (`:54`), offer-state forward (`:119`) |
| `TradeOfferPacket` (20) | `TradeService.HandleOffer` | `TradeOfferIntent` (`:105-106`) |
| `KeyframePacket` (21) | `DeltaEncoder.EncodeKeyframe` | world join only (`CharacterService.cs:262-265`) |
| `ChunkPayload` (22) | `ChunkPayloadBuilder` | world join 5×5 (`CharacterService.cs:250-258`), warp 5×5 (`EventFanout.cs:52-60`), entered interest chunks (`DeltaReplicator.cs:51-52`) |
| `ChunkRevisionPacket` (23) | `DeltaReplicator.SendChunkEviction` | left interest chunks, `Version = -1` (`:53-54,95-100`) |
| `DeltaPacket` (24) | `DeltaReplicator.SendDelta` | dirty map + non-empty delta, `DeliveryChannel.Sequenced` (`:63-70`) |

### 8.2 Every `[PacketHandler]` in `CryBits.Host`

| # | Method | Packet type | First param | Service | File:line |
|---|---|---|---|---|---|
| 1 | `Connect` | `ConnectPacket` (client) | `Session` | `AuthService` | `Services/AuthService.cs:26-27` |
| 2 | `Register` | `RegisterPacket` | `Session` | `AuthService` | `Services/AuthService.cs:100-101` |
| 3 | `CreateCharacter` | `CreateCharacterPacket` (client) | `Session` | `CharacterService` | `Services/CharacterService.cs:41-42` |
| 4 | `CharacterUse` | `CharacterUsePacket` | `Session` | `CharacterService` | `Services/CharacterService.cs:110-111` |
| 5 | `CharacterCreate` | `CharacterCreatePacket` | `Session` | `CharacterService` | `Services/CharacterService.cs:122-123` |
| 6 | `CharacterDelete` | `CharacterDeletePacket` | `Session` | `CharacterService` | `Services/CharacterService.cs:135-136` |
| 7 | `WriteClasses` | `WriteClassesPacket` | `Session` | `ContentService` | `Services/ContentService.cs:22-23` |
| 8 | `WriteMaps` | `WriteMapsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:38-39` |
| 9 | `WriteNpcs` | `WriteNpcsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:65-66` |
| 10 | `WriteItems` | `WriteItemsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:81-82` |
| 11 | `WriteShops` | `WriteShopsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:97-98` |
| 12 | `RequestClasses` | `RequestClassesPacket` | `Session` | `ContentService` | `Services/ContentService.cs:113-114` |
| 13 | `RequestMap` | `RequestMapPacket` | `Session` | `ContentService` | `Services/ContentService.cs:119-120` |
| 14 | `RequestMaps` | `RequestMapsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:139-140` |
| 15 | `RequestNpcs` | `RequestNpcsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:145-146` |
| 16 | `RequestItems` | `RequestItemsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:151-152` |
| 17 | `RequestShops` | `RequestShopsPacket` | `Session` | `ContentService` | `Services/ContentService.cs:157-158` |
| 18 | `Handle` | `AckPacket` | `Session` | `AckHandler` | `Network/Handlers/AckHandler.cs:9-10` |
| 19 | `Handle` | `IntentPacket` | `EntityId` | `IntentIngress` | `Ingress/IntentIngress.cs:20-21` |

19 handlers = 19 members of the `IClientPacket` union, so every client packet type has exactly one handler. `Session`-first: 18 → reachable before entering the world. `EntityId`-first: 1 (`IntentPacket`) → reachable only while a character is in the world.

### 8.3 Service behavior detail

**`AuthService`** (`Services/AuthService.cs`)

- Hashing: `BCrypt.Net.BCrypt.HashPassword` / `Verify` (`:12,54,128`). No pepper, no rehash-on-login.
- `Connect` validates in this order: account exists → no other online session with the same username → assign `session.Account` → verify password → **unconditionally grant `Access.Administrator`** (`:61`). The DB `Access` column is loaded at `:51` and then overwritten, so post-login authorization checks (`AccessLevel < Access.Editor` in `ContentService`) always pass for a successfully authenticated account.
- Editor path is selected by the client-supplied `packet.IsClientAccess` (`:31`); it still requires `AccessLevel >= Editor` (`:67`), which is always true after `:61`.
- Editor payload: `MapsPacket` (with chunks), `ItemsPacket`, `ShopsPacket`, `ClassesPacket`, `NpcsPacket`, `ConnectPacket` (`:74-79`) — no NPC instances, no world entry.
- Client payload: character slots, `ClassesPacket`, `CharactersPacket`, then either `CreateCharacterPacket` or `ConnectPacket` (`:83-97`).
- `Register` validates name/password length against `Config`, rejects duplicates, hashes, inserts, then sends classes + `CreateCharacterPacket` (`:100-140`). It does not create a session `Character`, so registration is followed by character creation.

**`CharacterService`** (`Services/CharacterService.cs`)

- `CreateCharacter`: name length check, global uniqueness via `NameExists`, resolves class from `catalog.Classes.Get(new Guid(packet.ClassId))`, builds a `Character` with class attributes copied, `Hp/Mp = 0` (→ max at spawn), empty inventory/equipment/hotbar arrays, then distributes class starting items: equipment items fill the matching equipment slot once, everything else fills inventory slots 0..n (`:87-102`). Persists, then `Join` directly (`:104-107`).
- `CharacterUse`: index-guarded lookup by `(account, name)`, then `Join` (`:111-120`). No check that the session is not already in the world; a second use spawns a second entity and overwrites `Session.Character` (the first entity stays alive and `_entityMap` is re-pointed).
- `CharacterCreate`: checks `Config.MaxCharacters`, re-sends classes + `CreateCharacterPacket` (`:123-133`).
- `CharacterDelete`: index-guarded, logs, alerts (non-disconnecting), deletes the DB row, removes the in-memory slot, re-sends `CharactersPacket` (`:136-147`). It does not check whether that character is currently in the world.
- `Join` sends, in this exact order: `JoinPacket`, `ItemsPacket`, `NpcsPacket`, `ShopsPacket`, `MapPacket`, 5×5 `ChunkPayload`s, then creates `ObserverState`, sends `KeyframePacket` for every entity on the map and seeds `KnownEntities`, removes `MapLoadingTag`, sends `JoinGamePacket`, then a welcome `MessagePacket` (`:241-272`). All on `ReliableOrdered` (direct `transport.Send`) except the welcome (default `PackageSender` channel).
- `Leave` is the only persistence write path (§7.3) and the only place that tears down session↔entity state (`:149-173`).

**`ContentService`** (`Services/ContentService.cs`)

- Every mutating handler starts with `session.Account!.AccessLevel < Access.Editor` → `Alert` and return (`:25-29,41-45,68-72,84-88,100-104`).
- Mutations replace the whole catalog dictionary from the packet, persist all entries to disk, and push the new dictionary to every *other* session (`:31-35,47-62,74-78,90-94,106-110`).
- `WriteMaps` additionally calls `worldInitializer.Initialize()` (`:49`), which clears `World.MapDefs` and spawns a fresh NPC entity per `MapNpc` for every map — inside the tick thread, mid-tick, while the game is running.
- `RequestMap` in client mode requires a character (`session.Character!.Value`), takes the *entity's* current map (ignoring `packet.Id`), optionally sends the map, and removes `MapLoadingTag` (`:127-136`).
- Reader handlers (`Request*`) have no permission check and serve whatever the session asks (`:113-161`).

**`TradeService`** (`Services/Trade/TradeService.cs`) — authoritative state machine in Host memory, not in `World`.

| Transition | Guard | Side effect | Packets |
|---|---|---|---|
| invite | both online, not self, neither party already trading | `_pendingInvitations[invitee] = inviter` (overwrites any prior invite) | `TradeInvitationPacket` → invitee |
| accept | pending invite exists, both sessions present | new `TradeSession`, both ids mapped, statuses `Waiting` | `TradePacket{State=true}` → both |
| decline | pending invite exists | remove invite | `TradeStatePacket{Declined}` → inviter |
| offer | active trade, `InventoryState` present | `amount = min(amount, inv.Slots[inventorySlot].Amount)`; slot index copied verbatim; rejects duplicate `SlotNum`; `SlotNum == 0` clears the slot; both statuses reset to `Waiting` | `TradeOfferPacket{Own=true}` → self, `{Own=false}` → partner |
| offer state | active trade | sets own status; both `Confirmed` ⇒ commit | `TradeStatePacket` → partner |
| commit | — | builds `TradeCommitItem[]` from both offers and submits `TradeCommitIntent` to the funnel; removes both map entries | `TradePacket{State=false}` → both |
| leave | active trade | removes both, partner notified | `TradePacket{State=false}` → both |

What is authoritative vs client-trusted: the server owns `TradeSession`/`_activeTrades` and computes the commit; the client chooses `slot` (offer position) and `inventorySlot` and `amount`. `slot` and `inventorySlot` are used as array indexes without bounds checks (`TradeService.cs:76,89-93,104,133,138`), so malformed values throw and are swallowed by the tick driver. Item movement itself happens in `InventorySystem` when it consumes `TradeCommitIntent` (`src/CryBits.Simulation/Systems/Inventory/InventorySystem.cs:52-79`), i.e. TradeService only mutates its own dictionaries, never `World` components.

**`PartyService`** (`Services/Party/PartyService.cs`) — same shape, no packets of its own except party ones.

| Transition | Guard | Side effect | Packets |
|---|---|---|---|
| invite | both online, not self, invitee not in a party, invitee has no pending invite, inviter's party not full (`Config.MaxPartyMembers`) | `_pendingInvitations[invitee] = inviter` | `PartyInvitationPacket` → invitee |
| accept | pending invite, both sessions present | creates `PartySession(inviter)` if needed, adds member, `XpShareIntent` per member excluding self, broadcast | `PartyPacket{MemberIds}` → all members; two chat notices |
| decline | pending invite | removes invite | chat to inviter |
| leave | member of a party | removes member; `XpShareIntent(entity, [])`; if 1 member remains, clears its share and disbands the party; otherwise promotes `Members[0]` when leader left and resyncs/broadcasts | `PartyPacket` → leaver and (if applicable) remaining members |
| disconnect | — | drops pending invite, then `HandleLeave` | as leave |

Party state is Host-local (`_activeParties`), except for the derived `XpShareComponent` which is written by `LevelingSystem` when it consumes `XpShareIntent` (`src/CryBits.Simulation/Systems/Progression/LevelingSystem.cs:20`). `BroadcastPartyUpdate` maps member `EntityId`s to their `Session.Character.Value` (network ids) via `sessions.Get(m)?.Character?.Value ?? 0L` (`PartyService.cs:160`).

## 9. Configuration & Tunables

| Setting | Location | Default | Effect |
|---|---|---|---|
| `TicksPerSecond` | `src/CryBits.Simulation/SimulationConstants.cs:5` | 20 | `TickDriver` period = 50 ms; also basis for NPC respawn and item despawn math |
| `Config.Port` | `src/CryBits.Definitions/ServerConfig.cs:11` | 7001 | `transport.Start` bind port (`Server.cs:54`) |
| `Config.GameName` | `ServerConfig.cs:9` | `"CryBits"` | LiteNetLib connection key (`UdpTransport.cs:26`) |
| `Config.MaxPlayers` | `ServerConfig.cs:12` | 15 | connection-request gate (`UdpTransport.cs:25`) |
| `Config.MaxCharacters` | `ServerConfig.cs:13` | 3 | character-create gate (`CharacterService.cs:125`) |
| `Config.MaxPartyMembers` | `ServerConfig.cs:14` | 3 | party invite/accept gates (`PartyService.cs:50,77`) |
| `Config.Min/MaxNameLength` | `ServerConfig.cs:16-17` | 3 / 12 | account and character name validation |
| `Config.Min/MaxPasswordLength` | `ServerConfig.cs:18-19` | 3 / 12 | registration password validation |
| `Config.WelcomeMessage` | `ServerConfig.cs:10` | `"Welcome to CryBits."` | chat message after world join |
| `Config.NumPoints` | `ServerConfig.cs:15` | 3 | not read by Host/Server |
| `AoiRadius` | `src/CryBits.Host/Replication/InterestManager.cs:12` | 2 | declared but unused; effective radius is `ChunkGrid.GetNeighborhood` default 2 |
| `ChunkGrid.ChunkSize` | `src/CryBits.Simulation/Spatial/ChunkGrid.cs:12` | 32 | tiles per chunk; affects interest area (5×5 chunks = 160×160 tiles) |
| DB path | `src/CryBits.Persistence/Directories.cs:10` | `{AppContext.BaseDirectory}/data.db` | SQLite file, WAL mode |
| Content path | `Directories.cs:9` | `{AppContext.BaseDirectory}/Content` | JSON definitions and map chunk files |
| Log file | `src/CryBits.Host/Hosting/LoggingConfiguration.cs:27-29` | `logs/crybits-{yyyy-MM-dd}_{index}.log`, `RollingInterval.Day` | relative to process working directory |
| Log level filters | `LoggingConfiguration.cs:18-19` + `Configuration.GetSection("Logging")` (`Program.cs:64`) | ZLogger prefix `"{local-longdate} [{level}]"` | console + file |
| `settings.json` | referenced in doc comments (`Globals.cs:5`, `ServerConfig.cs:5`) | — | **no loader exists in `src/`**; `Globals.Config` is never assigned, so `ServerConfig` defaults are what the server uses |
| Connection key / max players | `Server.cs:53-54` | from `Config` | — |
| Master-server / heartbeat | none | — | — |

## 10. Extension Points

### 10.1 Add a client packet + handler

1. Add a `[MemoryPackable] partial class` implementing `IClientPacket` in `src/CryBits.Protocol/Packets/Client/`.
2. Add `[MemoryPackUnion(n, typeof(NewPacket))]` on `IClientPacket` with a new unused tag (`src/CryBits.Protocol/Packets/Client/IClientPacket.cs`). Tags are positional: appending is safe, inserting is not.
3. Add an instance method to a handler object (or new class) with `[PacketHandler]` and the signature `void M(Session session, NewPacket packet)` or `void M(EntityId entityId, NewPacket packet)` — exactly two parameters, first must be `Session` or `EntityId` (`PacketDispatcher.cs:60-92`).
4. If the handler lives in a new class, add `services.AddSingleton<object>(sp => sp.GetRequiredService<NewHandler>())` **and** `services.AddSingleton<NewHandler>()` in `src/CryBits.Server/Program.cs`. Omitting the `object` registration compiles but never dispatches.
5. Mirror the registration in `EmbeddedHostRunner` if the offline host must support it (`src/CryBits.Client.Launcher/Offline/EmbeddedHostRunner.cs:94-118`).
6. If the handler needs the world, mutate via `Session.Character`/`WorldHost` properties or submit an intent; note it will run inside `Transport.Poll` (before the pipeline).

### 10.2 Add an intent

1. Define a `[MemoryPackable] partial record` deriving from `Intent(SourceEntityId)` in `src/CryBits.Simulation/Intents/`.
2. Register the tag: `IntentRegistry.Register<NewIntent>(n);` in the top-level statements of `src/CryBits.Server/Program.cs:32-56` (and any other host, e.g. `EmbeddedHostRunner`, which currently registers **no** intent tags — see §11).
3. Consume it in a simulation system via `tick.Intents.All`.
4. If it must be handled before the pipeline (like trade/party), add an `is` branch in `IntentIngress.Handle` (`src/CryBits.Host/Ingress/IntentIngress.cs:32-53`); otherwise it flows through `funnel.Submit`.
5. If the system needs to send a packet, emit a `SimEvent` and handle it in `EventFanout.Fanout` (`src/CryBits.Host/Replication/EventFanout.cs:20-33`).

### 10.3 Add a simulation system

1. Implement `ISimulationSystem`.
2. `pipeline.AddSystem(new X())` in `HostPipelineBuilder.Build` (`src/CryBits.Host/HostPipelineBuilder.cs:19-36`). Order matters: `DeltaReplicator` must stay last, otherwise mutations it should replicate happen after it already cleared `Dirty`.

### 10.4 Add a console command

1. Internal class implementing `IConsoleCommand`, decorated `[Verb("name", HelpText = "…")]`, with `[Value]`/`[Option]` properties and a parameterless constructor.
2. Resolve dependencies from `ServerContext.Host` / `ServerContext.Catalog` / `ServerContext.LoggerFactory` (populated at `Program.cs:136-142`).
3. `CommandDispatcher.Register<NewCommand>()` in the chain at `Program.cs:163-165`.

### 10.5 Add content without code

`seed` writes starter definitions; otherwise place JSON under `Content/{Class,Npc,Item,Shop}` and map files under `Content/Map/` (`ContentRepository.DirectoryFor<T>`, `MapRepository.MapsDirectory`), then restart (or use editor `Write*` packets) since `DataLoader.LoadAll` runs once at startup.

## 11. Cross-Cutting Observations

- **Two composition roots.** `Program.cs:60-131` builds the server graph; `EmbeddedHostRunner.cs:71-128` rebuilds a subset by hand. The offline graph omits `ContentService`, all `ContentSender` writes, `DataLoader`-driven world init ordering (`WorldInitializer` is constructed directly), and registers **no** `IntentRegistry`/`ComponentTypes` calls matching the server (`RegisterComponentTypes` at `:114-118` adds `ComponentTypes.RegisterDefault()` plus `ComponentTypeRegistry.Register<NetworkId>(18)`, but `EmbeddedHostRunner` never calls `IntentRegistry.Register`, so `IntentIngress` cannot resolve any intent tag in the offline host).
- **Dispatch happens inside `Poll()`.** `Transport.Poll()` is called by `WorldHost.Tick` (`WorldHost.cs:51`), and `UdpTransport.Poll` is `_device.PollEvents()` (`UdpTransport.cs:64`). Therefore `Server.OnSessionDataReceived` → `PacketDispatcher.Dispatch` → service code all run on the tick thread *before* the pipeline, not on a separate transport thread.
- **Server logic bypasses the simulation pipeline in four places.** (a) `CharacterService.Join` writes components directly via `PlayerSpawner` and sends packets (`CharacterService.cs:233-272`); (b) `CharacterService.Leave` destroys the entity directly (`:171`) and emits an event into `CurrentTick`; (c) `ContentService.WriteMaps` calls `WorldInitializer.Initialize()` mid-tick (`ContentService.cs:49`); (d) `TradeService`/`PartyService` mutate their own dictionaries on the tick thread and only re-enter the simulation through `TradeCommitIntent`/`XpShareIntent` on the funnel (consumed one tick later, in `InventorySystem`/`LevelingSystem`).
- **One-tick latency for funneled intents.** Intents submitted by handlers during `Poll()` are drained before `Pipeline.Execute()` in the same tick (`WorldHost.cs:53-56`), so there is *no* extra tick of latency for `IntentPacket`s; intents submitted *by systems* (e.g. `PartyService` is not a system, but `XpShareIntent`/`TradeCommitIntent` submitted during `Poll`) are also in the same tick. Intents submitted from a system's `Execute` after the buffer was built would be lost (nothing re-drains).
- **`world.Dirty` is cleared once per tick by the last system** (`DeltaReplicator.cs:32`), including on ticks where only events exist. Mutations performed while not inside `Tick` (e.g. `Server.StopAsync` → `Leave`) mark dirty but the replicator never runs again.
- **Console thread mutates shared state.** `SeedCommand.Execute` clears and rewrites `DefinitionCatalog` dictionaries (`SeedCommand.cs:49-53`) and calls `worldInitializer.Initialize()` (`:299`) — the same `WorldInitializer` singleton would be used by `ContentService` — while the tick loop may be running. `DefineAccessCommand` writes `session.Account.AccessLevel` (`DefineAccessCommand.cs:30`), which only ever downgrades an already-Administrator session.
- **`WorldInitializer.Initialize` is not idempotent for entities.** It clears `World.MapDefs` (`WorldInitializer.cs:10`) but does not delete previously spawned NPC entities, and `NpcSpawner.Spawn` always creates a new entity (`NpcSpawner.cs:22`). Each call (startup, `WriteMaps`, `seed`) adds another NPC entity per `MapNpc`.
- **Duplicate definition of "who gets a packet".** `PackageSender.ToMap` (`PackageSender.cs:35-46`) and `ChatSender.MessageMap` (`ChatSender.cs:21-27`) both resolve map membership by reading `Position` of `Session.Character`; `EventFanout.ReplicatePlayerWarp` iterates `world.MapDefs.Values` to find the map by id (`EventFanout.cs:38-40`) while `CharacterService.Join` uses `host.Maps.TryGetValue` (`CharacterService.cs:236`). Both `world.MapDefs` and `WorldHost.Maps` are the same dictionary.
- **Two representations of dispatch: server vs client.** `src/CryBits.Client.Framework/Network/PacketDispatcher.cs:17-52` implements the same reflection+expression approach for `IServerPacket`; the two are independent copies.
- **Unused members in Host:** `ChatSender.MessageMap`, `MessageGlobal`, `MessagePrivate` (`ChatSender.cs:21-49`); `InterestManager.AoiRadius` (`:12`); `WorldHost.PackageSender` is only read by the offline host (`EmbeddedHostRunner.cs:92`); `WorldHost.FindPlayer` is used only by `ChatSender.MessagePrivate` (`ChatSender.cs:38`), which itself is unused.
- **`ShopOpenPacket` is never produced** (`IServerPacket` tag 16); `ShopSystem.Open` only sets `ShopState` on the entity, which reaches the client as a component in a `DeltaPacket`.
- **`LastAckedTick` doubles as a version watermark**: `DeltaEncoder` compares `world.Entities.GetVersion(...)` (a `World.TickCount` stamp, `World.Entity.cs:49`) against `observer.LastAckedTick`, so an ack that arrives out of order re-sends components; nothing stores deltas to retransmit.
- **No bounds checks on client-supplied indexes** in `TradeService.HandleOffer` (`TradeService.cs:76,89,93,104`) and `CharacterService.CharacterUse/Delete` guard only against the in-memory slot list. Malformed values throw inside `PacketDispatcher.Dispatch`, are caught by `TickDriver` (`TickDriver.cs:18-21`), and abandon the rest of that tick's `PollEvents` batch while `CurrentTick` stays non-null.
- **Access level override after login** (`AuthService.cs:61`) makes every editor gate in `ContentService` pass for any authenticated user; the DB `Access` value is read (`:51`) then discarded.
- **`Config` is never populated** from `settings.json` despite the doc comment (`Globals.cs:5`); all ports/limits are the compiled defaults.
- **Tick loop cancellation**: `TickDriver.MainAsync` awaits `WaitForNextTickAsync(ct)`, so cancellation throws `OperationCanceledException` out of the unreferenced task (`WorldHost.cs:42` discards it); no completion/continuation handles shutdown.
- **`Session` is not removed on failed auth**: `OnSessionDisconnected` is the only remover; failed logins rely on `transport.Disconnect` producing that callback.

## 12. Open Questions

- Is `Globals.Config` intended to be loaded elsewhere (editors write `settings.json` per the comment in `ServerConfig.cs:5`)? No loader exists in `src/`; the answer would be in whatever writes `settings.json` (`src/CryBits.Editors/**` was not read for this document).
- What consumes `ShopOpenPacket` on the client, and which component is intended to produce it? `src/CryBits.Client/Network/Handlers/ShopHandler.cs:12` handles it; no server producer exists.
- How is a client keyframe request supposed to be answered? `SnapshotApplier` calls `replication.RequestKeyframe()` (`src/CryBits.Client/Replication/SnapshotApplier.cs:47`), but `IClientPacket` has no keyframe-request member (`src/CryBits.Protocol/Packets/Client/IClientPacket.cs:5-24`).
- Is the offline host meant to run gameplay intents at all? It registers `IntentIngress` but no intent tags (`EmbeddedHostRunner.cs:108-118`); resolving that would require a shared registration helper.
- Should `CharacterService.Join` reject a session that already has `Character != null`? Nothing prevents double-join; source gives no guard (`CharacterService.cs:230-239`).
