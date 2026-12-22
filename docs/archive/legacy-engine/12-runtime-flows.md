# End-to-End Runtime Flows

## 1. Purpose & Scope

This document traces complete requests through the engine, across process and project boundaries, from user input or network bytes to persisted state and back. It is the integration view: the per-subsystem documents describe *what* each component is; this one describes *the order in which they run and what state passes between them*.

Covered: server boot, client boot, editor boot, authentication, character lifecycle, world entry, the 20 Hz authoritative tick, replication, movement prediction, combat, items, chat, party, trade, shop envelope, map streaming, warp, disconnect/save, and editor content round-trips.

Not covered in depth here: the internal algorithm of each system (see `04-simulation-core.md`, `05-simulation-systems.md`), packet field layouts (see `03-protocol-and-transport.md`), schema details (see `07-persistence-and-data.md`).

## 2. Process Topology

| Process | Project | Hosts | Notes |
|---|---|---|---|
| Dedicated server | `CryBits.Server` | `Host` + `Simulation` + `Persistence` + `Transport` | Authoritative. One `World`, one tick loop. |
| Client launcher | `CryBits.Client.Launcher` | `Client` UI + optional embedded `Host` | Online mode connects to a remote server; offline mode runs `EmbeddedHostRunner` in-process. |
| Editors | `CryBits.Editors` | Avalonia shell + SFML offscreen renderer + `Client.Framework` | Authenticates with `IsClientAccess = true` and edits the server's live content catalog. |

Three project boundaries matter for every flow below:

1. `CryBits.Definitions` and `CryBits.Protocol` are shared by all processes. A definition record or packet type is literally the same type in server and client.
2. `CryBits.Simulation` is referenced by server, client, launcher and `Client.Framework`. The client therefore constructs a real `World` (`src/CryBits.Client/Core/GameSession.cs:63`) but runs **none** of the server's `ISimulationSystem` pipeline.
3. `CryBits.Host` is referenced only by `CryBits.Server` and `CryBits.Client.Launcher`. Clients never see services, sessions, or replication code.

## 3. Boot Sequences

### 3.1 Server boot

Entry: top-level statements in `src/CryBits.Server/Program.cs`.

| # | Step | Location |
|---|---|---|
| 1 | Static intent id registration (`IntentRegistry.Register<...>(1..25)`) executes before any host is built | `Program.cs:32-56` |
| 2 | `Host.CreateDefaultBuilder(args)` | `Program.cs:58` |
| 3 | Logging: configuration section + ZLogger rolling file | `Program.cs:62-66` |
| 4 | `DefinitionCatalog` singleton created empty | `Program.cs:68` |
| 5 | `Directories.Database` directory created; a raw `SqliteConnection` opened; `PRAGMA journal_mode=WAL` | `Program.cs:71-80` |
| 6 | `DataConnection` singleton created from the *connection string* (a second physical connection) | `Program.cs:81-83` |
| 7 | Repositories and `DataLoader` registered | `Program.cs:86-90` |
| 8 | `ITransport` = `UdpTransport` | `Program.cs:92` |
| 9 | `World`, `EntityRegistry` (aliased), `SessionManager`, `TickPipeline`, `PackageSender`, `WorldHost`, `IntentFunnel` (aliased from host), `WorldInitializer` | `Program.cs:94-101` |
| 10 | `PacketDispatcher`, senders, services, replication, `AckHandler`, `IntentIngress` | `Program.cs:103-120` |
| 11 | The same handler instances are re-registered as `object` so `IEnumerable<object> packetHandlers` sees them | `Program.cs:124-128` |
| 12 | `Server` added as hosted service | `Program.cs:130` |
| 13 | `ServerContext` statics populated (logger factory, host, catalog) for console commands | `Program.cs:136-142` |
| 14 | Ctrl+C / process exit / unobserved task hooks | `Program.cs:144-161` |
| 15 | `CommandDispatcher` registers `DefineAccessCommand`, `SeedCommand`; background console thread starts | `Program.cs:163-168` |
| 16 | `app.RunAsync` → `Server.StartAsync` | `Program.cs:170` |

`Server.StartAsync` (`src/CryBits.Server/Server.cs:28-71`) then performs the stateful boot in this exact order:

1. `Directories.Create()` (`Server.cs:42`)
2. `SchemaBootstrap.EnsureCreated(dataConnection)` (`Server.cs:45`)
3. `ComponentTypes.RegisterDefault()` (`Server.cs:49`) — must run before any packet is serialized, because it populates `ComponentTypeRegistry` with ids 1–16, 19–21.
4. `dataLoader.LoadAll()` (`Server.cs:50`) — fills `DefinitionCatalog` from persistence.
5. `worldInitializer.Initialize()` (`Server.cs:51`) — copies catalog maps into `World.MapDefs` and spawns every NPC listed on every map via `NpcSpawner.Spawn` (`src/CryBits.Host/Core/WorldInitializer.cs:11-16`).
6. `transport.Start(port, gameName, maxPlayers)` (`Server.cs:54`) from `Globals.Config`.
7. Reflection registration of `[PacketHandler]` methods into `PacketDispatcher` (`Server.cs:57-58`).
8. Transport events wired: `OnConnected`, `OnDisconnected`, `OnDataReceived` (`Server.cs:61-63`).
9. `host.StartTickLoop(_cts.Token)` (`Server.cs:68`) — fire-and-forget `TickDriver.MainAsync`.

Consequences worth recording: the world is populated with NPCs *before* the socket opens, and the tick loop starts *after* the transport is listening, so a client can connect before the first tick runs.

### 3.2 Client boot

`LauncherApp` constructs the SFML `RenderWindow` and the shared `SpriteBatch`/`Connection`, then `new Game(spriteBatch, connection)` (`src/CryBits.Client.Launcher/LauncherApp.cs:50` as documented in `08-client-runtime.md`).

`Game`'s constructor (`src/CryBits.Client/Game.cs:32-55`) does, in order:

1. Create `UiContext(window.Size.X, window.Size.Y, window)` — this owns the Iguina `UISystem` and the `RenderTexture` target.
2. Create `InputManager(_uiContext.UISystem, window)` and hook `LostFocus`/`GainedFocus`.
3. `RegisterIntentTypes()` — the client duplicates the server's 25 `IntentRegistry` registrations (`Game.cs:118-145`).
4. Build `MenuScreen`.
5. Register `AuthHandler`, `AccountHandler`, `ContentHandler` into the client `PacketDispatcher`.
6. `_audioManager.LoadSounds()`.
7. `_menuScreen.Open()`.

A `GameSession` is created only when the server sends `JoinPacket` (see 7). The frame loop is variable-timestep and owned by the launcher; `Game.Update(dt)` runs `_inputManager.BeginFrame()`, `_uiContext.Update(dt)`, then `_activeSession?.Scheduler.Update(world, dt)` (`Game.cs:57-62`). `Game.Render(window)` either presents the session `RenderPipeline` or renders the menu UI (`Game.cs:64-87`).

### 3.3 Editors boot

Documented in `10-editors.md`. Relevant integration fact: the editor never runs a `World`. It connects to a live server, requests content, and edits the catalog it receives. Its renderer is SFML used offscreen into a `RenderTexture`, blitted to an Avalonia `WriteableBitmap`.

### 3.4 Offline/embedded boot

`EmbeddedHostRunner` composes `Host` + `Simulation` + `Persistence` inside the launcher process, using the same `HostPipelineBuilder` and `WorldHost` as the dedicated server. Differences from the dedicated server are enumerated in `11-client-framework-and-launcher.md`; the important one for flows is that the transport is `LoopbackTransport` rather than UDP, so packets are delivered by in-process call rather than serialized over a socket (see `03-protocol-and-transport.md`).

## 4. Flow: Account Registration

```
RegisterView → AuthSender.Register            client
  → RegisterPacket (reliable)                 wire
  → UdpTransport.OnDataReceived               server
  → Server.OnSessionDataReceived              Server.cs:106
  → PacketDispatcher.Dispatch                 PacketDispatcher.cs:43
  → AuthService.Register                      AuthService.cs:101
```

`AuthService.Register` (`src/CryBits.Host/Services/AuthService.cs:101-140`):

1. Validates username length against `Globals.Config.MinNameLength/MaxNameLength` (`:106`).
2. Validates password length (`:114`).
3. Rejects duplicate names via `AccountRepository.Find` (`:122`).
4. Builds `Account` with `BCrypt.HashPassword` (`:128`).
5. Persists an `AccountModel` (`:130-135`).
6. Sends `ClassesPacket` then `CreateCharacterPacket` (`:138-139`).

Notable: registration logs the user in by assigning `session.Account` but does **not** mark the session authenticated anywhere else; `Access` is persisted as `(byte)session.Account.AccessLevel`, which at that point is the default `Access` value.

## 5. Flow: Login / Authentication

```
LoginView → AuthSender.Connect
  → ConnectPacket { Username, Password, IsClientAccess = false }
  → AuthService.Connect                          AuthService.cs:26
```

`AuthService.Connect` (`AuthService.cs:26-98`):

1. Trim username; load `AccountModel` (`:33`). Unknown → `AlertPacket`.
2. Reject if another session already has this username (`:40-45`).
3. Construct `Account` from the record **before** verifying the password (`:47-52`).
4. `BCrypt.Verify`; failure → `AlertPacket` (`:54-59`).
5. `session.Account.AccessLevel = Access.Administrator` unconditionally (`:61`).
6. If `IsClientAccess` (editor path): require `>= Access.Editor` (`:67`), set `session.InEditor = true`, push Maps(+chunks)/Items/Shops/Classes/Npcs, then `AuthSender.Connect` (`:73-79`).
7. Otherwise: load character slots, push `ClassesPacket`, `CharactersPacket`; if zero characters, push `CreateCharacterPacket` instead of `ConnectPacket` (`:83-96`).

Client side: `AuthHandler.Connect` clears `catalog.Classes` and shows character selection (`src/CryBits.Client/Network/Handlers/AuthHandler.cs:17-22`); `AuthHandler.Alert` opens an Iguina message box (`:11-15`); `AccountHandler.Characters` repopulates the select screen (`AccountHandler.cs:22-35`).

Boundary fact: `AuthService` writes `session.Account` on a failed password check and leaves it assigned. Any later handler that only checks `session.Account != null` treats a failed login as authenticated.

## 6. Flow: Character Creation

```
CreateCharacterView → AccountSender.CreateCharacter(name, isMale, classId, textureNum)
  → CreateCharacterPacket { Name, ClassId (string), Gender, TextureNum }
  → CharacterService.CreateCharacter                CharacterService.cs:42
```

1. Name length validated against `Config` (`CharacterService.cs:46`).
2. `CharacterRepository.NameExists` (`:55`).
3. Class resolved by `new Guid(packet.ClassId)` (`:61`).
4. A `Character` record is built with class defaults: cloned attributes, spawn map/position/direction, `Hp = 0`, `Mp = 0`, fixed-size inventory/equipment/hotbar arrays sized from `Globals.MaxInventory`, `Equipment.Count`, `Globals.MaxHotbar` (`:64-85`).
5. Starting items are distributed: equipment goes to `Equipment[item.EquipType]`; everything else fills inventory slots in order (`:87-102`).
6. `characterRepository.Save` (`:104`).
7. `Join(session, data)` is called immediately — creating a character enters the world in the same request (`:107`).

`CharacterService.CharacterCreate` (`:123-133`) and `CharacterDelete` (`:136-147`) are the other two entry points; delete persists first, then mutates `session.Account.Characters` and re-sends the list. Deletion does not call `Leave`, so it is only valid from the selection screen.

## 7. Flow: Character Select → Join World

```
SelectCharacterView → AccountSender.CharacterUse(index)
  → CharacterUsePacket
  → CharacterService.CharacterUse                     CharacterService.cs:111
  → CharacterRepository.Find(account, name)
  → CharacterService.Join                             CharacterService.cs:230
```

`Join` (`CharacterService.cs:230-273`) is the single most consequential server path:

1. `PlayerSpawner.Spawn(world, data)` creates the entity and all its components (`:233`).
2. Guard: entity alive and its `Position.MapId` resolvable in `host.Maps` (`:234-236`).
3. `Sessions.Register(entityId, session)` and `session.Character = entityId` (`:238-239`) — this is what makes the entity addressable by `PackageSender.ToPlayer(EntityId, ...)` and by `[PacketHandler]` methods taking `EntityId`.
4. `AccountSender.Join(session, entityId)` → client receives `JoinPacket` and calls `Game.StartSession` (`AccountHandler.cs:10-14`), constructing the `GameSession`, its `World`, view models, render pipeline and scheduler.
5. `ContentSender.Items/Npcs/Shops` then `ContentSender.Map(session, mapDef)` (`:242-245`).
6. Initial area-of-interest: for each chunk in `ChunkGrid.GetNeighborhood(center)` build and send a `ChunkPayload` labelled `ReliableOrdered` (`:247-258`) — which is delivered by LiteNetLib as *reliable, unordered*; see 8.3.
7. `session.ReplicationState = new ObserverState()` (`:260`).
8. Keyframe of every entity on the map (`:262-265`); every keyframe entity id is added to `ObserverState.KnownEntities` (`:267-268`).
9. `Remove<MapLoadingTag>` (`:270`), `AccountSender.JoinGame` (`:271`) → client `AccountHandler.JoinGame` calls `Game.OpenSessionScreen` (`AccountHandler.cs:37-41`), which unbinds the menu and opens the game screen.
10. Welcome chat message (`:272`).

Client ordering fact: `JoinPacket` arrives before `MapPacket`/chunks, but `GameSession` construction happens synchronously inside the `JoinPacket` handler, so the `MapHandler` registered by that new session is available for the subsequent map packets only if the dispatcher already resolved them in order on the same thread. Ordering itself is not guaranteed by the labels used here: chunk and map packets are labelled `ReliableOrdered`, which LiteNetLib delivers as *reliable unordered*, while deltas are labelled `Sequenced` and delivered as *reliable ordered* (see 8.3). Packet order therefore depends on send order on the server plus per-peer queueing, not on the channel semantics the names imply.

## 8. Flow: Steady-State Server Tick

`TickDriver.MainAsync` (`src/CryBits.Host/Scheduling/TickDriver.cs:10-22`) awaits a `PeriodicTimer` at `1000 / SimulationConstants.TicksPerSecond` = 50 ms, calls `host.Tick()`, and swallows any exception into a log line. A tick that throws midway leaves `CurrentTick` non-null (`WorldHost.Tick` has no `try/finally`) and skips the remainder of the pipeline.

`WorldHost.Tick()` (`src/CryBits.Host/Core/WorldHost.cs:45-59`):

```
TickCount++
tick = new Tick(TickNumber, new IntentBuffer, new EventBuffer)
CurrentTick = tick
Transport.Poll()                    // LiteNetLib receive: may dispatch packets on THIS thread
IntentFunnel.Drain() → tick.Intents // intents queued by handlers since last tick
Pipeline.Execute(Simulation, tick)
CurrentTick = null
```

Pipeline order is fixed by `HostPipelineBuilder.Build` (`src/CryBits.Host/HostPipelineBuilder.cs:17-37`):

| # | System | Consumes | Produces |
|---|---|---|---|
| 1 | `VitalsRegenSystem` | tick | `Vitals` writes |
| 2 | `NpcBrainSystem` | tick | `NpcState`, movement intents |
| 3 | `PathFollowSystem` | tick | `Position` moves |
| 4 | `MovementSystem` | tick | `Position` moves |
| 5 | `CombatSystem` | `AttackIntent` | `AttackHit`, `CombatAttackEvent`, `NpcDiedEvent` |
| 6 | `AggroSystem` | events | `NpcState` |
| 7 | `LevelingSystem` | `NpcDiedEvent`, `AddPointIntent` | `LevelComponent`, `XpAwardedEvent` |
| 8 | `DeathSystem` | `NpcDiedEvent` | `LootDroppedEvent`, entity destruction |
| 9 | `EquipmentSystem` | intents | `EquipmentState`, `AttributesComponent` |
| 10 | `InventorySystem` | intents | `InventoryState`, `GroundItem` |
| 11 | `GroundItemSystem` | tick | despawn |
| 12 | `HotbarSystem` | intents | `HotbarState` |
| 13 | `ShopSystem` | intents | `InventoryState`, `ShopState` |
| 14 | `ChatSystem` | `ChatMessageIntent` | `ChatMessageEvent` |
| 15 | `NpcRespawnSystem` | `NpcDiedEvent` | new NPC entity |
| 16 | `DeltaReplicator` | `World.Dirty` + `tick.Events` | outbound packets; clears dirty set |

`DeltaReplicator.Execute` (`src/CryBits.Host/Replication/DeltaReplicator.cs:21-33`) is the only writer-to-wire stage. Early-outs: no dirty tracking → return; neither dirty entities nor events → return. It replicates first, fans out events second, then `world.Dirty.Clear()`.

### 8.1 Delta replication inside the tick

`Replicate(tickNumber)` (`DeltaReplicator.cs:35-61`):

1. `CollectDirtyMaps()` — for each dirty entity, look up its `Position` and collect distinct map ids (`:73-83`). Entities without `Position` contribute no map.
2. For each playing session with a character:
   - Skip if the observer's map is not dirty (`:45`).
   - `interestManager.Update(observerId)` computes chunk `Entered`/`Left` around `AoiRadius = 2` (`src/CryBits.Host/Replication/InterestManager.cs:12-31`).
   - Entered chunks → `ChunkPayload` labelled `ReliableOrdered`; left chunks → `ChunkRevisionPacket { Version = -1 }` labelled `ReliableOrdered` (`:51-54`, `:85-100`).
   - `GetObservableEntities` = all entities in subscribed chunks (`InterestManager.cs:38-43`).
   - `deltaEncoder.EncodeDelta(...)` → serialize as `IServerPacket` → send labelled `Sequenced` (`:63-71`).

`DeltaEncoder.EncodeDelta` (`src/CryBits.Host/Replication/DeltaEncoder.cs:12-70`) is a per-observer, tick-versioned diff:

- `BaselineTick = observer.LastAckedTick`.
- For each visible entity: `KnownEntities.Add(id)` returns whether it is new → `Added` vs `Changed`.
- Components are included if the entity is new, or if `EntityRegistry.GetVersion(entityId, type) > observer.LastAckedTick` (`:42`).
- Removed components are included when `GetRemovalVersion(type) > LastAckedTick` (`:50-56`).
- Entities previously known but no longer visible become `RemovedEntities` (`:62-67`).
- Returns `null` when nothing changed (`:69`).

Consequences visible in the code: versions are tick stamps written by `World.Set`/`Remove`; a component mutated in place (no `Set`) is never versioned and never replicated. Entity destruction does not write per-component removal versions from the real tick — `EntityRegistry.Destroy` records removal version `0` (`src/CryBits.Simulation/Core/EntityRegistry.cs:37-52`), and the entity is reported through `RemovedEntities` instead.

### 8.2 Event fan-out

`EventFanout.Fanout` (`src/CryBits.Host/Replication/EventFanout.cs:20-34`) currently handles only two event kinds:

- `PlayerWarpedEvent` with `NeedsMapData` → send `MapPacket`, `MapRevisionPacket`, and the neighbourhood chunk payloads (`:36-65`).
- `ChatMessageEvent` → `ChatSender.SendMessage` to the recipient session (`:27-32`).

All other events (`CombatAttackEvent`, `NpcDiedEvent`, `LootDroppedEvent`, `XpAwardedEvent`, `ItemGivenEvent`, `ItemTakenEvent`, `NpcAttackedEvent`, `PlayerDiedEvent`, `PlayerStartedMovingEvent`, `InventorySwappedEvent`, `ItemEquippedEvent`, `ItemUsedEvent`, `PlayerDisconnectedEvent`) are emitted into `tick.Events` but are not consumed by `EventFanout`. Where their effects reach the client, it is indirectly through component deltas.

### 8.3 Effective delivery-channel mapping

`DeliveryChannel` is declared independently in `src/CryBits.Transport/DeliveryChannel.cs:3-9` and converted by a raw cast: `peer.Send(data, (DeliveryMethod)delivery)` (`src/CryBits.Transport/Udp/UdpTransport.cs:69`, `src/CryBits.Client.Framework/Network/Transport/UdpClientTransport.cs:64`). The two enums do not share ordinal meaning. Verified against the pinned `LiteNetLib 2.1.4` package (`ReliableUnordered = 0, Sequenced = 1, ReliableOrdered = 2, ReliableSequenced = 3, Unreliable = 4`):

| Label used in code | Value | Becomes | Effective delivery |
|---|---|---|---|
| `ReliableOrdered` | 0 | `ReliableUnordered` | reliable, **unordered** |
| `ReliableUnordered` | 1 | `Sequenced` | **unreliable**, sequenced |
| `Sequenced` | 2 | `ReliableOrdered` | **reliable, ordered** |
| `ReliableSequenced` | 3 | `ReliableSequenced` | reliable, sequenced |

Practical consequence for every flow in this document: chunks and maps labelled `ReliableOrdered` are reliable but may be reordered relative to each other; intents and deltas labelled `Sequenced` are actually reliable and ordered; the `ReliableUnordered` requests used by the editors are actually unreliable. The loopback transports ignore the channel entirely (`LoopbackTransport.cs:44-47`). Full analysis: `03-protocol-and-transport.md` §5.6.

## 9. Flow: Snapshot / Delta → Client Apply

Client receive path: `Connection` polls LiteNetLib, `PacketDispatcher` reflects `[PacketHandler]`, `ReplicationHandler` routes `KeyframePacket` and `DeltaPacket` to `SnapshotApplier` (`src/CryBits.Client/Network/Handlers/ReplicationHandler.cs:9-13`).

`SnapshotApplier.Apply(DeltaPacket)` (`src/CryBits.Client/Replication/SnapshotApplier.cs:45-87`):

1. If `packet.BaselineTick > replication.LastAppliedServerTick`, call `replication.RequestKeyframe()` and **return without applying** (`:47-51`).
2. Advance `LastAppliedServerTick` to the max of current and `packet.TickNumber` (`:53`).
3. Per `EntityDelta`: if unknown and `Action == Added`, spawn locally from the component blobs (`:59-64`); otherwise apply component blobs by `ComponentTypeRegistry.Type(tag)` + `MemoryPackSerializer.Deserialize` (`:89-100`); apply `RemovedTags` via `world.Remove(localId, type)` (`:69-74`).
4. Destroy local entities listed in `RemovedEntities` (`:78-86`).

`Apply(KeyframePacket)` (`:20-43`) spawns unknown entities, applies components, advances the tick, then `PruneStaleEntities` destroys any local entity on the same map whose `NetworkId` was not in the keyframe (`:191-208`).

Identity bridging: server `EntityId.Value` (`long`) is carried in packet fields; the client stores `Dictionary<long, EntityId>` in `ReplicationState` (`src/CryBits.Client/Replication/ReplicationState.cs:11-17`) and writes a client-only `NetworkId` component on spawned entities.

`ReplicationState.RequestKeyframe()` only sets `LastAppliedServerTick = 0`; it sends no packet (`ReplicationState.cs:21-24`). Since the client never tells the server to send a keyframe, a baseline mismatch cannot self-heal from the client side; the next delta will again satisfy `BaselineTick > 0`.

Ack path: `AckSystem` calls `AckSender.SendAck()` every `0.2 s` (`src/CryBits.Client/Systems/Network/AckSystem.cs:8-17`); `AckSender` sends `AckPacket { LastReceivedTick = replication.LastAppliedServerTick }` (`src/CryBits.Client/Network/Senders/AckSender.cs:9-13`); server `AckHandler` updates `ObserverState.LastAckedTick`, which becomes the next delta's `BaselineTick`.

## 10. Flow: Movement (client prediction, server authority)

```
MovementInputSystem.Update                     client, throttled 30 ms
  → IntentSender.Send(new MoveIntent(default, direction, walk|run))
     → IntentPacket { IntentTag = 1, Data = MemoryPack(intent) } on Sequenced
  → local prediction: world.Set(MovementComponent with new tile + offset)
  → MovementSystem.Update: integrates pixels, writes TransformComponent
```

Client side (`src/CryBits.Client/Systems/Movement/MovementInputSystem.cs`):

1. Throttle accumulator `0.030 s` (`:22-33`).
2. Only when `MovementComponent.MovementState == Stopped` (`:41`).
3. Shift selects `Moving` (run), otherwise `Walking` (`:52-54`).
4. Intent is sent **before** any validation (`:56`).
5. Local tile-blocking check against `ChunkGrid.IsTileBlocked(map, nextX, nextY)` and `FindAt<CollidableTag>` (`:71-82`). On block, only `Direction` is updated (`:74`, `:80`).
6. Otherwise a new `MovementComponent` is written with the destination tile and a `±Grid` pixel offset, immediately (`:86-95`).

`MovementSystem` (`src/CryBits.Client/Systems/Movement/MovementSystem.cs:12-55`) integrates `SpeedPixelsPerSecond * dt` and clamps at the target, then writes `TransformComponent`. For non-local entities it first re-bases `MovementComponent` onto the replicated `Position` (`:20-43`); for the local player this re-base is skipped, so replicated corrections never overwrite predicted position.

Server side (`src/CryBits.Host/Ingress/IntentIngress.cs:20-59`): the intent is deserialized by tag, and any intent that is not trade/party is re-submitted with `SourceEntityId = entityId` (`:53`). The client therefore sends `default` as the source and the server stamps the authoritative identity. `MovementSystem` in Simulation validates and applies the tile move during the next tick; the resulting `Position` change marks the entity dirty through the `WorldEvents` subscription installed in the `World` constructor, which is what makes it replicate.

Latency envelope: input is throttled to 30 ms, tick is 50 ms, delta send is immediate at the replicator, ack is 200 ms. The client renders predicted motion at frame rate with no reconciliation, rewind, or rollback.

## 11. Flow: Combat Attack

```
AttackSystem.Update                            client, 30 ms throttle
  requires LControl held, AttackComponent cooldown expired,
  and neither the "Trade" nor "Shop" Iguina panel visible
  → world.Set(AttackComponent(AttackSpeed / 1000f))     local cooldown
  → IntentSender.Send(new AttackIntent(default, null))
```

Client references: `src/CryBits.Client/Systems/Combat/AttackSystem.cs:24-42`.

Server: `CombatSystem` (pipeline index 5) consumes `AttackIntent`, resolves target from facing/position, applies damage, and emits `CombatAttackEvent` / `NpcDiedEvent`. `AggroSystem` then reacts to events, `LevelingSystem` awards XP, `DeathSystem` drops loot and destroys the NPC.

Client feedback arrives as component deltas (`Vitals`, `AttackHit`, `Position`) plus, for the visual hit effect, `AttackHitSystem` reading `AttackHit` on the client world (`src/CryBits.Client/Systems/Combat/AttackHitSystem.cs`). `CombatAttackEvent` itself is not fanned out.

Note that the client-side `AttackComponent` cooldown (`AttackSpeed`) and the server-side `AttackCooldown` (`SimulationConstants.AttackSpeedTicks = 15`) are independent tunables with independent sources.

## 12. Flow: Loot, Pickup, Drop

- NPC death → `DeathSystem` emits `LootDroppedEvent` and creates `GroundItem` entities with `GroundItemTag`; they replicate as normal entities because the components are dirty.
- Despawn is tick-based: `SimulationConstants.GroundItemDespawnTicks = TicksPerSecond * 300` (5 min), enforced by `GroundItemSystem` in the pipeline.
- Pickup: `ItemPickupSystem` on Space release, 250 ms cooldown, verifies a `GroundItem` exists on the player's *predicted* tile and that an inventory slot is empty, then sends `CollectItemIntent` (`src/CryBits.Client/Systems/Player/ItemPickupSystem.cs:22-54`).
- Server: `InventorySystem` (pipeline 10) consumes `CollectItemIntent`/`DropItemIntent` and mutates `InventoryState` / spawns-destroys `GroundItem`.
- Client inventory UI sees the result through the `InventoryState` delta, not through a "you picked up" packet.

## 13. Flow: Chat

```
Chat view → ChatCommandDispatcher → (command or plain message)
  → IntentSender.Send(new ChatMessageIntent(default, text, Message.Global|Map|Private|Local, addressee))
  → ChatSystem                                   pipeline 14
     validates text is printable ASCII (32..126)
     formats "{name}: {text}"
     emits one ChatMessageEvent per recipient
  → EventFanout.Fanout → ChatSender.SendMessage → ChatPacket
  → client ChatHandler → Chat view append
```

Server logic: `src/CryBits.Simulation/Systems/Chat/ChatSystem.cs:12-70`. `Message.Global` iterates every `PlayerTag` entity; `Message.Map` filters by `Position.MapId`; `Message.Private` resolves the addressee through `World.FindPlayer` and emits both a "To" and a "From" event; `Message.Local` echoes to the sender only.

## 14. Flow: Party

Party state lives **outside** the simulation, in `CryBits.Host.Services.Party.PartyService` (`src/CryBits.Host/Services/Party/PartyService.cs`). The simulation only receives an `XpShareIntent` that writes `XpShareComponent` on members.

```
PartyInviteCommand → PartyInviteIntent
  → IntentIngress special-cases it (IntentIngress.cs:44-51) → PartyService.HandleInvite
     → PartyInvitationPacket to invitee
invitee accepts → PartyAcceptIntent → PartyService.HandleAccept
     → creates PartySession, adds member
     → SyncPartyToSimulation: one XpShareIntent per member (recipients = others)
     → BroadcastPartyUpdate: PartyPacket { MemberIds } to each member
```

Invariants enforced in `HandleInvite`: invitee exists and is not self, neither side already in a party, no pending invitation, party not at `Config.MaxPartyMembers`. `HandleLeave` removes the member, clears `XpShareComponent` via intent, disbands when `Members.Count <= 1`, promotes `Members[0]` when the leader leaves, and re-syncs + rebroadcasts otherwise. `HandleDisconnect` clears pending invitation then delegates to `HandleLeave`.

Because party membership is a service-local `List<PartySession>`, it is lost on server restart and is not visible to the simulation except through `XpShareComponent`.

## 15. Flow: Trade

Trade is also service-local (`src/CryBits.Host/Services/Trade/TradeService.cs`), with a commit that is handed back to the simulation as an intent.

```
TradeInviteCommand → TradeInviteIntent → TradeService.HandleInvite
   guards: invitee exists, not self, both sessions exist, neither in an active trade
   → TradeInvitationPacket
accept → TradeAcceptIntent → HandleAccept
   → new TradeSession(entityA, entityB); both indexed in _activeTrades
   → TradePacket { State = true } to both
offer  → TradeOfferIntent → HandleOffer
   → amount clamped to inventory slot amount
   → duplicate inventory slot rejected
   → both sides' status reset to Waiting
   → TradeOfferPacket { Own } to each side
state  → TradeOfferStateIntent → HandleOfferState
   → partner receives TradeStatePacket
   → when both Confirmed → CommitTrade
commit → CommitTrade builds TradeCommitIntent(entityA, entityB, itemsA, itemsB)
   → funnel.Submit(...)                 applied by InventorySystem next tick
   → trade session removed; TradePacket { State = false } to both
```

Client side, `SlotGrid` drag/drop produces the offer intents; `TradeViewModel` and the trade views render `TradePacket`/`TradeOfferPacket`/`TradeStatePacket`.

Consequence: offers are *cloned arrays* held in the service, but the item ids sent to the client are read live from `InventoryState` at offer time (`TradeService.cs:103-106`). Between offer and commit the inventory is only protected by convention; `CommitTrade` re-reads `inv.Slots[s.SlotNum].ItemId` and passes slot indices to the simulation, which re-resolves them.

## 16. Flow: Shop (envelope)

`ShopBuyIntent`, `ShopSellIntent`, `ShopCloseIntent` are consumed by `ShopSystem` (pipeline index 13). Opening a shop is not an intent: it is driven by NPC interaction and produces `ShopOpenPacket`/`ShopClosePacket` from the `Host.Network.Senders` layer. Client presentation is `ShopViewModel` + `ShopView` (see `09-client-ui.md`); the authoritative price/stock rules are in `ShopSystem` (see `05-simulation-systems.md`).

## 17. Flow: Map Streaming and Warping

Initial entry: `CharacterService.Join` sends the full `MapPacket` plus neighbourhood `ChunkPayload`s (section 7).

In-tick streaming: `InterestManager.Update` diffs chunk neighbourhoods at `AoiRadius = 2`; entered chunks are built by `ChunkPayloadBuilder.Build` from `World.MapDefs[mapId].Chunks` and sent labelled `ReliableOrdered`; left chunks produce a `ChunkRevisionPacket` with `Version = -1` (`ChunkPayloadBuilder.cs:10-30`, `DeltaReplicator.cs:85-100`). Effective delivery for these is reliable-unordered (8.3), so a chunk arriving before the `MapPacket` that introduces the map is discarded by `MapHandler.ChunkPayload` (`MapHandler.cs:82-83`).

Client application:

- `MapRevisionPacket` → destroy other players on the old map, load the map locally from `MapRepository.LoadMap`, set `world.CurrentMap`, switch music, request the map from the server (`src/CryBits.Client/Network/Handlers/MapHandler.cs:23-46`).
- `MapPacket` → preserve already-received chunks for the same map id, set `CurrentMap`, persist the map to the local content store, reset weather/fog spawners, switch music (`:48-70`).
- `ChunkRevisionPacket` with negative version → remove the chunk from the local map (`:72-78`).
- `ChunkPayload` → deserialize `TileData[,]`, merge into the chunk preserving overrides (`:79-102`).

Warp: server-side movement into a warp tile emits `PlayerWarpedEvent(..., NeedsMapData)`; `EventFanout.ReplicatePlayerWarp` sends `MapPacket`, `MapRevisionPacket` and initial chunks for the new position (`EventFanout.cs:36-65`).

## 18. Flow: Disconnect and Save

Server `OnSessionDisconnected` (`src/CryBits.Server/Server.cs:95-104`) resolves the session, calls `CharacterService.Leave(characterId)` if a character exists, then removes the session.

`CharacterService.Leave` (`CharacterService.cs:149-173`):

1. Resolve session via `SessionManager.Get(entityId)`; abort if no account.
2. If the entity is alive, `WriteCharacterSave` reads `Position`, `PlayerAppearance`, `LevelComponent`, `AttributesComponent`, `Vitals`, `InventoryState`, `EquipmentState`, `HotbarState` and writes a full `Character` row (`:175-228`). If **any** of the eight components is missing, the save silently returns without writing (`:186-187`).
3. `session.ReplicationState = null`; `interestManager.RemoveObserver(entityId)` (`:163-164`).
4. Emit `PlayerDisconnectedEvent` into `CurrentTick` if a tick is in progress (`:166-167`).
5. `partyService.HandleDisconnect`, `Sessions.Unregister`, `World.Destroy`, `session.Character = null` (`:169-172`).

`Server.StopAsync` iterates playing sessions and calls `Leave` for each (`Server.cs:73-87`), then cancels the tick loop and stops the transport.

Save cadence overall: character create, character leave/disconnect, server shutdown. There is no periodic autosave and no save on trade/inventory mutation.

## 19. Flow: Editor Content Round-Trip

```
Editors login (IsClientAccess = true)
  → AuthService.Connect: session.InEditor = true
  → ContentSender.Maps(..., includeChunks: true), Items, Shops, Classes, Npcs
  → editors' ContentHandler swaps catalog dictionaries
edit
  → Write*Packet (whole dictionary)
  → ContentService.Write* : requires Access.Editor, persists via ContentRepository/MapRepository,
    rebroadcasts MapPacket/... to other sessions
```

Consequences: the editor is a thin remote client over the same catalog the server is running; there is no staging, diffing, validation pass, or version check. A write updates the live `DefinitionCatalog` objects for every connected player. Chunk edits bump `MapChunk.Version`; attribute/zone edits do not (see `10-editors.md`).

## 20. Cross-Flow Invariants

Facts that hold across all flows and matter when restructuring:

1. **Single writer thread for the simulation.** All `World` mutation happens inside `WorldHost.Tick` on the tick-driver thread, except: services that mutate `World` directly from the transport callback thread (`TradeService`, `PartyService` read; `CharacterService.Join` spawns from a packet handler), and the client, which runs its own `World` on the render thread.
2. **Identity is a monotonic `long` with no generations.** `EntityRegistry._nextId` never reuses ids within a process (`EntityRegistry.cs:17-22`); client-local ids are unrelated to server ids, bridged only by `NetworkId` + `ReplicationState`.
3. **Change detection is reference equality.** `World.Set` compares `Equals(oldValue, component)` (`World.Entity.cs:56-61`); in-place mutation of a component never marks dirty and never replicates.
4. **Ordering between systems is implicit**, defined solely by the `AddSystem` call order in `HostPipelineBuilder`. There are no phase boundaries and no declared read/write sets.
5. **Three separate representations of a map** exist at runtime: `Definitions.Map` (catalog, server-authoritative), `World.MapDefs` (server, copy of catalog), and the client's `world.CurrentMap` (loaded from the client `MapRepository`, merged with `ChunkPayload`s). `WorldExtensions.CurrentMap` stores exactly one map by clearing `MapDefs` on assignment (`src/CryBits.Client/Core/WorldExtensions.cs:8-20`).
6. **Two packet dispatchers and two connection stacks** exist, one in `Host.Network` and one in `Client.Framework.Network`, with different registration and lifetime semantics.
7. **Two intent id registries** are populated independently at startup (`Server/Program.cs:32-56`, `Client/Game.cs:118-145`). Adding an intent requires editing both.
8. **Two component id registries are possible**: `ComponentTypes.RegisterDefault` (server, ids 1–16, 19–21) and the client's registration of `NetworkId` (tag 18). Registration order determines whether a tag resolves.
9. **Acks are the only client→server flow-control signal**, at 0.2 s, carrying a single `LastAppliedServerTick`.

## 21. Timing Reference

| Quantity | Value | Source |
|---|---|---|
| Server tick | 50 ms (20 Hz) | `SimulationConstants.TicksPerSecond = 20`, `TickDriver.cs:12` |
| Client frame | variable, VSync-capped | `08-client-runtime.md` §6 |
| Movement/attack input throttle | 30 ms | `MovementInputSystem.cs:22`, `AttackSystem.cs:21` |
| Item pickup cooldown | 250 ms | `ItemPickupSystem.cs:19` |
| Ack interval | 200 ms | `AckSystem.cs:8` |
| Attack cooldown (server) | 15 ticks = 750 ms | `SimulationConstants.AttackSpeedTicks` |
| Regen interval | 100 ticks = 5 s | `SimulationConstants.RegenIntervalTicks` |
| Ground item despawn | 6000 ticks = 5 min | `SimulationConstants.GroundItemDespawnTicks` |
| AOI radius | 2 chunks | `InterestManager.cs:12` |
| Chunk size | 32×32 tiles | `ChunkGrid` / `MapChunk` (see `04-simulation-core.md`) |

## 22. Open Questions

- Whether `IntentIngress` can observe a partially-constructed `Session.Character` during `Join`. Dispatch is synchronous inside `WorldHost.Tick()`'s `Transport.Poll()` (`UdpTransport.Poll` is `PollEvents()`), so a handler cannot interleave with another handler; the question is only whether a *second* packet in the same poll batch is dispatched after `Join` has completed registration. It is, because `Join` runs to completion inside the first handler.
- Whether `WorldHost.CurrentTick` being non-null outside a tick is reachable in practice, since `Tick()` has no `finally`. A thrown system leaves it set until the next successful tick, and any code reading `CurrentTick` in that window (e.g. `CharacterService.Leave` emitting `PlayerDisconnectedEvent`) attaches the event to a dead tick's buffer.
- Which process owns `Content/` and `Data/` when the launcher runs the embedded host, given that server and client `Directories` both anchor at `AppContext.BaseDirectory` — see `07-persistence-and-data.md` §7.1.
