# CryBits — Architecture Overview

> Scope: the whole repository at the time of writing (`src/`, 11 projects, 410 C# files, ~21k lines).
> Purpose: give a reader who has never seen the code a correct mental model of *what the engine is*, *how the pieces are wired*, and *where to look* before restructuring.
> Detail lives in the numbered subsystem documents in this folder. This document is the map; those are the terrain.

## 1. What the engine is

CryBits is a complete 2D ORPG (online role-playing game) engine: an authoritative game server, a thick desktop client, and a connected toolset of content editors, plus a launcher that can also run the server in-process for offline play.

| Characteristic | Current reality |
|---|---|
| Language / runtime | C# 14 on `net11.0` (SDK pinned to `11.0.100-rc.2.26504.105`, prerelease) |
| Server model | Single-process, single-threaded authoritative simulation at 20 Hz |
| Simulation model | Type-keyed sparse component store ("ECS-like"), 16-stage linear pipeline |
| Networking | LiteNetLib UDP; MemoryPack binary packets; per-observer delta replication + chunk streaming |
| Persistence | SQLite via linq2db (accounts, characters) + JSON files (content definitions) + binary chunk files (maps) |
| Client rendering | SFML 3, immediate-mode UI via Iguina 1.1.8 |
| Editors | Avalonia 12 + Dock + Nox PropertyGrid; SFML used offscreen as a rasteriser blitted into Avalonia bitmaps |
| Distribution | Server executable, "Client and Editors" launcher, editors executable |

The codebase is **mid-migration**: it currently uses SFML for all rendering/audio/windowing and LiteNetLib for networking, while a MonoGame migration is in progress outside this repository state (see `.opencode/skills/monogame-*`). Nothing in `src/` references MonoGame yet. Any restructuring plan must account for that migration being an active, parallel constraint.

## 2. The four runnable processes

```
┌───────────────────────┐        UDP (LiteNetLib)        ┌──────────────────────┐
│  CryBits.Server       │ ◄──────────────────────────► │  CryBits.Client      │
│  Host + Simulation    │                               │  (hosted by Launcher)│
│  Persistence          │                               └──────────────────────┘
└──────────┬────────────┘                                         ▲
           │ UDP                                                  │ in-process
           ▼                                                      │ (offline)
┌───────────────────────┐                               ┌──────────┴───────────┐
│  CryBits.Editors      │                               │ Client.Launcher      │
│  Avalonia + SFML      │                               │  EmbeddedHostRunner  │
└───────────────────────┘                               └──────────────────────┘
```

- **Server** — authoritative. Owns the `World`, the 20 Hz `TickDriver`, all sessions, all persistence.
- **Client.Launcher** — process entry point; creates the window, then either connects to a remote server or starts `EmbeddedHostRunner` (the same `Host` composition in-process).
- **Editors** — a separate Avalonia application that logs in to a live server as an editor and mutates the server's content catalog remotely.

There is no headless client, no test host, and no simulation-only harness. The client and the server share the simulation *library* but not the simulation *pipeline*.

## 3. Project graph

Actual `ProjectReference` edges (from the `.csproj` files, not the solution's `BuildDependency` hints):

```
Definitions ◄── Protocol ◄── Simulation ◄── Host ◄── Server
     ▲            ▲             ▲            ▲
     │            │             │            │
     ├── Persistence            │            │
     │        ▲                 │            │
     │        │                 │            │
     ├── Transport              │            │
     │                        Client.Framework
     │                            ▲     ▲
     │                            │     │
     └──────────── Client ────────┘     │
                    ▲                   │
                    │                   │
              Client.Launcher ──────────┘
                    │
                    └──► Host, Persistence, Simulation

Editors ──► Definitions, Protocol, Transport, Client.Framework
```

| Project | Kind | References | Role |
|---|---|---|---|
| `CryBits.Definitions` | lib | — | Content model (items, maps, NPCs…), catalog, globals/config |
| `CryBits.Protocol` | lib | Definitions | Packets, serialization, component/intent tag registries |
| `CryBits.Transport` | lib | — | `ITransport` abstraction, UDP and loopback implementations |
| `CryBits.Persistence` | lib | Definitions | SQLite schema, repositories, JSON content store, map store |
| `CryBits.Simulation` | lib | Definitions, Protocol | ECS `World`, components, intents, events, systems, spatial index, formulas |
| `CryBits.Host` | lib | Definitions, Protocol, Transport, Simulation, Persistence | Sessions, packet dispatch, services, replication, tick driver |
| `CryBits.Server` | exe | Host, Definitions, Protocol, Transport | Composition root + console |
| `CryBits.Client.Framework` | lib | Definitions, Protocol, Transport, Persistence | Shared client/editor infrastructure: assets, audio, connection, layout, tiles |
| `CryBits.Client` | lib | Definitions, Protocol, Transport, Client.Framework, Persistence, Simulation | Game loop, client world mirror, rendering, UI |
| `CryBits.Client.Launcher` | exe | Client, Client.Framework, Host, Persistence, Simulation, Protocol, Transport, Definitions | Window/loop owner; online or offline |
| `CryBits.Editors` | exe | Definitions, Protocol, Transport, Client.Framework | Content editors |

Structural facts embedded in this graph:

1. `Simulation` references `Protocol`. The simulation therefore depends on the wire format: component type tags and `MemoryPack` serialization live in `Protocol`, and `ComponentTypes.RegisterDefault()` in `Simulation` populates a `Protocol` static registry.
2. `Client.Framework` references `Persistence`, so every consumer of client infrastructure (including `Editors`) transitively links linq2db and the SQLite bundle.
3. `Client` references `Persistence` directly and constructs `MapRepository` at runtime (`src/CryBits.Client/Core/GameSession.cs:106`), i.e. the client writes to the same persistence assembly as the server.
4. `Transport` has zero project references; `Definitions` and `Transport` are the only leaves.
5. There is no test project anywhere in the repository.

Full detail, including MSBuild settings and output-folder collisions: `01-build-and-project-graph.md`.

## 4. The runtime data path

One request, end to end, in the common case:

```
input / UI
  → IntentSender (client)                     MemoryPack over LiteNetLib, channel Sequenced
  → UdpTransport                              CryBits.Transport
  → Server.OnSessionDataReceived              CryBits.Server
  → PacketDispatcher (reflection, [PacketHandler])
  → IntentIngress → IntentFunnel (lock-free-ish queue)
  → WorldHost.Tick()  (50 ms)
       Transport.Poll
       funnel drain → Tick.Intents
       16 systems (VitalsRegen … NpcRespawn)
       DeltaReplicator
  → DeltaEncoder per observer (tick-versioned diff, AOI chunk diff)
  → PacketSender → UdpTransport
  → client PacketDispatcher → SnapshotApplier
  → client World (own EntityRegistry) → systems → renderers
```

Two properties define this path:

- **Server authority is simulated, not enforced.** The server owns `Position`, combat, inventory; the client predicts local movement and never reconciles (see `08-client-runtime.md` §6 and `12-runtime-flows.md` §10).
- **Change detection is version-stamped by tick.** Only writes that go through `World.Set`/`Remove` bump a component version; in-place mutation of a component object is invisible to replication.

## 5. The simulation model in one page

| Concept | Where | What it is |
|---|---|---|
| `World` | `src/CryBits.Simulation/Core/World.cs` | Partial class owning the catalog, map defs, spatial grid, entity registry, event bus, dirty set, tick counter |
| `EntityId` | `Core/EntityId.cs` | `readonly record struct` wrapping a `long`; monotonically allocated per process, never reused |
| `EntityRegistry` | `Core/EntityRegistry.cs` | `Dictionary<Type, Dictionary<EntityId, object>>` for components, plus per-type version and removal-version maps |
| Component | `Components/*.cs` | Mutable `class` records (or classes) with `[MemoryPackable]`; no interfaces, no base type, no archetypes |
| `WorldEvents` | `Core/WorldEvents.cs` | Synchronous, type-keyed observer bus fired from `Set`/`Remove`; also implements spatial-grid maintenance |
| `Tick` | `Core/Tick.cs` | Per-tick `IntentBuffer` + `EventBuffer` |
| `ISimulationSystem` | `Systems/ISimulationSystem.cs` | `Execute(World, Tick)`; no phases, no read/write declaration |
| `TickPipeline` | `Core/TickPipeline.cs` | Ordered `List<ISimulationSystem>` executed front to back |
| `CommandBuffer` | `Core/CommandBuffer.cs` | Deferred `Action<World>` list, flushed manually; `Create()` is immediate |

Component ids are a process-global registry in `Protocol` (`ComponentTypeRegistry`), populated by `Simulation.ComponentTypes.RegisterDefault()` (1–16, 19–21), by the launcher for `NetworkId` (18), with 17 and 22+ unassigned. Intent ids are a second process-global registry (`IntentRegistry`), populated twice — once in `Server/Program.cs:32-56` and again in `Client/Game.cs:118-145`.

Deep detail: `04-simulation-core.md`.

## 6. The gameplay layer

Sixteen systems, in this order: `VitalsRegen`, `NpcBrain`, `PathFollow`, `Movement`, `Combat`, `Aggro`, `Leveling`, `Death`, `Equipment`, `Inventory`, `GroundItem`, `Hotbar`, `Shop`, `Chat`, `NpcRespawn`, `DeltaReplicator`. The order is defined once, in `src/CryBits.Host/HostPipelineBuilder.cs:17-37`, and is the *only* statement of gameplay sequencing in the engine.

Notable distribution of responsibility:

| Domain | Lives in |
|---|---|
| Movement, combat, XP, death, loot, regen, inventory, equipment, hotbar, shop, chat, NPC brains, respawn | `CryBits.Simulation/Systems` |
| Trade, party, authentication, character lifecycle, content CRUD | `CryBits.Host/Services` |
| Replication and interest management | `CryBits.Host/Replication` |
| Party/trade state | Host memory dictionaries (`PartyService._activeParties`, `TradeService._activeTrades`) |

Absent domains (verified by absence): quests, guilds, banks, crafting, skills, status effects, ranged/AoE combat, PvP, loot rights, item durability, party/trade persistence. Detail: `05-simulation-systems.md` §11.

## 7. Persistence in one page

| Data | Medium | Format |
|---|---|---|
| Accounts | SQLite `accounts` | columns: `Username` (PK), `PasswordHash`, `Access` |
| Characters | SQLite `characters` | composite PK `(Account, Name)`, plus a `Data` JSON blob |
| Content definitions | files `Content/<TypeName>/<guid>.json` | camelCase JSON, numeric enums, `$type` where polymorphic |
| Maps | `Content/Map/<guid>/manifest.json` + `chunks/{x}_{y}.chunk` | dense MemoryPack `TileData[,]` per 32×32 chunk |
| Client UI layout | `Data/UI/Layout.json` (expected; absent from repo) | polymorphic DTOs, pixel units |
| Tiles (client/editor) | `Data/Tiles/{n}.json` | local only |
| Options | client options file | local only |

Schema creation is `linq2db` `CheckExistence` only — there is no migration mechanism, no version table, and no `ALTER` path. Character saves happen only on create, leave, disconnect, and shutdown. Detail: `07-persistence-and-data.md`.

## 8. The client in one page

The client is not a thin renderer. It constructs a full `World` with `enableDirtyTracking: false` (`GameSession.cs:63`), re-uses the server's component **types**, and maintains a `Link` between server ids and client-local `EntityId`s via a client-only `NetworkId` component and `ReplicationState`.

Three layers:

1. **Networking** — `Client.Framework.Network.Connection` owns the LiteNetLib peer and a reflection `PacketDispatcher` distinct from the server's. Handlers registered per session (`GameSession`), plus auth/menu handlers per `Game` (`Game.cs:49-51`).
2. **Client systems** — 14 systems in `SystemScheduler`, variable timestep: fade, fog, weather (sim + spawn), lightning, movement input, item pickup, movement integration, camera, ack, character animation, attack hit, attack, damage decay.
3. **Presentation** — `RenderPipeline` (tilemap, ground sprites, entities, then health bars/weather/fog), Iguina UI in `UiContext`, game/menu screens with 25 views and 7 view models.

Rendering and UI are SFML + Iguina today. The rendering layer is thin and already structured behind `IRenderer`; the UI layer is not (it is Iguina-specific throughout). Detail: `08-client-runtime.md`, `09-client-ui.md`.

## 9. The editors in one page

Avalonia shell (`EditorShell`, Dock layout) hosting editor windows for Maps, Classes, Items, NPCs, Shops, Tiles, UI Layout, UI Theme, and Login. The map canvas is drawn by SFML into an offscreen `RenderTexture`, copied to an `Image`, and row-copied into an Avalonia `WriteableBitmap`. A 33 ms `DispatcherTimer` drives render + blit; a background thread polls the network and advances weather/fog.

All content editing is remote: the editor authenticates with `IsClientAccess = true`, receives the full catalog, edits it, and pushes whole dictionaries back. Detail: `10-editors.md`.

## 10. Cross-cutting facts that constrain any restructuring

1. **Two "worlds" per client connection.** Server `World` and client `World` share types but not state; reconciliation is one-way (server → client) with no rollback.
2. **Global mutable statics.** `IntentRegistry`, `ComponentTypeRegistry`, `Globals.Config`, `Definitions.Directories`, `Client.Framework.Constants.Directories`, `ServerContext`, `Game._catalog`. Process-global registration determines correctness and ordering.
3. **Ordering is implicit everywhere.** Pipeline order, DI registration order, `IntentRegistry` registration order, `PacketHandler` discovery order (dictionary, not ordered), `ISimulationSystem` list order. None of it is asserted or tested.
4. **Duplication across process boundaries.** Two packet dispatchers, two connection stacks, two `Directories` classes, two intent registries, duplicated `IntentRegistry` registration lists, duplicated `Character` save/load mapping in two places (`CharacterService.CreateCharacter` and `WriteCharacterSave`).
5. **Ticket-based identity with no generations.** `EntityId` values are never reused, but nothing detects a stale id reference after `Destroy`; `World.Set` silently ignores dead entities.
6. **The client and server disagree on time.** Server is fixed 20 Hz; client is variable frame-rate with no accumulator; all client systems take `dt` except several weather/animation paths.
7. **Heavy third-party coupling in leaf-ish layers.** `Client.Framework` (used by the editors) pulls linq2db/SQLite; `Simulation` pulls `Protocol` and MemoryPack; `Protocol` pulls definitions with MemoryPack attributes.
8. **No automated verification.** No test project, no CI test step, no golden data, no protocol versioning. See `01-build-and-project-graph.md`.

## 11. Document map

| Document | Covers | Read it when |
|---|---|---|
| `01-build-and-project-graph.md` | Projects, real reference graph, packages, MSBuild, CI, output layout, launch matrix | Planning a solution/folder restructure |
| `02-foundations-definitions.md` | Content model, `Definition`, catalog, config, all definition types and fields | Changing the data model or content schema |
| `03-protocol-and-transport.md` | Packets, serialization mechanism, tag registries, `ITransport`, UDP/loopback | Changing networking or wire format |
| `04-simulation-core.md` | ECS storage, `World`, events, ticks, intents, `ChunkGrid`, `Pathfinder`, spawners, formulas | Touching simulation foundations |
| `05-simulation-systems.md` | All 16 systems, per-system algorithms, ordering matrix, rules inventory, tunables | Changing gameplay rules |
| `06-host-and-server.md` | DI composition, startup, tick loop, sessions, dispatch, replication, services, console | Changing server composition or services |
| `07-persistence-and-data.md` | SQLite schema, repositories, JSON content, map files, on-disk layout | Changing storage or save cadence |
| `08-client-runtime.md` | Client loop, mirror world, scheduler, snapshot apply, movement prediction, rendering, input/audio | Changing client simulation or rendering |
| `09-client-ui.md` | Iguina model, screens, `LayoutBuilder`, all views/VMs, `SlotGrid`, data binding | Changing UI architecture |
| `10-editors.md` | Avalonia shell, SFML blit interop, every editor window, map editor, layout editor, content RPC | Changing tools |
| `11-client-framework-and-launcher.md` | Shared client infra, assets, connection, options, launcher modes, `EmbeddedHostRunner` | Changing client infrastructure or process topology |
| `12-runtime-flows.md` | End-to-end sequences: boot, auth, join, tick, replication, movement, combat, party, trade, warp, save | Tracing any behaviour across projects |
| `13-restructure-readiness.md` | Invariants, seams, migration-relevant coupling, and the ordered list of decisions a restructure must make | Before planning the actual restructuring |

## 12. Glossary

| Term | Meaning |
|---|---|
| **Definition** | A content template (item, NPC, class, shop, map) persisted as JSON and loaded into `DefinitionCatalog`. Identified by `Guid`. |
| **Catalog** | `DefinitionCatalog` — in-memory dictionaries of all definitions, loaded at server boot and mutated live by editors. |
| **Entity / EntityId** | A simulation unit and its `long` handle. No name, no type; identity comes from components (`PlayerTag`, `NpcTag`, …). |
| **Component** | A mutable class instance keyed by its runtime `Type`. One instance per (entity, type). |
| **Tag** | A marker component with no data (`PlayerTag`, `NpcTag`, `GroundItemTag`, `CollidableTag`, `MapLoadingTag`). |
| **Tick** | One simulation step: `TickNumber`, queued `Intents`, emitted `Events`. 20 per second. |
| **Intent** | A client-originated, validated-on-server command (`MoveIntent`, `AttackIntent`, `ShopBuyIntent`…). Abstract record with `SourceEntityId`. |
| **SimEvent** | A server-internal fact emitted by a system during a tick (`NpcDiedEvent`, `LootDroppedEvent`…). Consumed by later systems and by `EventFanout`. |
| **Chunk** | A 32×32 tile region of a map; unit of spatial indexing, interest management, and map streaming. |
| **AOI / interest** | The set of chunks a player observes; radius 2 chunks (`InterestManager.AoiRadius`). |
| **Delta / Keyframe** | Per-observer incremental replication packet / full snapshot. Baseline is the client's last acknowledged tick. |
| **Session** | A connected transport peer plus its account and active character (`Host/Core/Session.cs`). |
| **Observer state** | Per-session replication bookkeeping: last acked tick, known entity ids. |
| **Editor session** | A session with `InEditor = true`, receiving and writing catalog content. |
| **Offline / embedded host** | Server composition running inside the launcher process over a loopback transport. |
