# Restructure Readiness

## 1. Purpose

This document is the bridge between "how the engine works" (documents `00`–`12`) and "how to change its structure". It does not recommend a target architecture. It states:

- which behaviours are load-bearing and must survive a restructure,
- which seams already exist and can be cut along,
- where the same concept is implemented more than once,
- what each common restructure goal forces you to touch,
- which decisions must be made before work starts,
- where behaviour is emergent enough that a refactor can silently change gameplay.

Everything here is derived from the subsystem documents and cited source.

## 2. Load-bearing invariants

These are not style preferences. Violating them changes observable behaviour or breaks the build.

### 2.1 Simulation invariants

| # | Invariant | Evidence | If broken |
|---|---|---|---|
| S1 | All `World` mutation during a tick happens on the tick thread, sequentially, in pipeline order | `WorldHost.Tick` (`Host/Core/WorldHost.cs:45-59`) | Tearing, lost updates, spatial grid divergence |
| S2 | Components are keyed by their concrete runtime `Type`; one instance per (entity, type) | `EntityRegistry._components` (`Core/EntityRegistry.cs:7`) | Tag lookups, replication, and `Get<T>` all fail |
| S3 | Only `World.Set`/`Remove`/`Destroy` bump versions and mark dirty | `World.Entity.cs:40-84` | Silent non-replication (already happens via in-place mutation) |
| S4 | The spatial grid is maintained exclusively by three `WorldEvents` subscriptions created in the `World` constructor | `Core/World.cs:26-34` | `InterestManager` and pathfinding see stale occupancy |
| S5 | `EntityId` is a monotonic `long` with no reuse and no generation counter | `Core/EntityRegistry.cs:17-22` | Old ids still resolve to `false` from `IsAlive`; nothing detects staleness |
| S6 | Pipeline order is a single `List` built once at DI time | `Host/HostPipelineBuilder.cs:17-37` | Gameplay sequencing changes; there is no declaration to rely on |
| S7 | Component ids and intent ids are process-global registries populated at startup | `Simulation/ComponentTypes.cs`, `Server/Program.cs:32-56`, `Client/Game.cs:118-145` | Serialized blobs resolve to the wrong type, or are dropped |
| S8 | `DeltaReplicator` runs last and clears `World.Dirty` | `Host/Replication/DeltaReplicator.cs:21-33` | Unreplicated changes, or double-sent deltas |

### 2.2 Network and identity invariants

| # | Invariant | Evidence |
|---|---|---|
| N1 | Client-local `EntityId` and server `EntityId` are unrelated namespaces; the only bridge is `NetworkId` + `ReplicationState._entityById` | `Client/Replication/SnapshotApplier.cs:123-160`, `ReplicationState.cs:11-17` |
| N2 | Delta baselines are the client's last acknowledged tick, carried by `AckPacket` every 200 ms | `AckSender.cs:9-13`, `DeltaEncoder.cs:18,42,50` |
| N3 | Map content and replication use different channel labels, but neither label means what it says: `ReliableOrdered` (value 0) is cast to LiteNetLib's `ReliableUnordered`, and `Sequenced` (value 2) is cast to `ReliableOrdered` | `DeliveryChannel.cs:3-9`, `UdpTransport.cs:69`, `DeltaReplicator.cs:70`, `IntentSender.cs:19` |
| N4 | Entity spawn requires *all* of the components the spawner helper expects; `SnapshotApplier.Spawn*` bails out silently if a required one is missing | `SnapshotApplier.cs:121,168,182` |
| N5 | Interest is chunk-based with a fixed radius of 2; a client only receives entities in subscribed chunks | `InterestManager.cs:12,38-43` |

### 2.3 Persistence invariants

| # | Invariant | Evidence |
|---|---|---|
| P1 | Characters are written as a whole record assembled from exactly eight components; if any is missing the save is skipped silently | `CharacterService.cs:186-187` |
| P2 | Content definitions are files keyed by `Guid`, one directory per type name | `ContentRepository` (see `07-persistence-and-data.md` §7.3) |
| P3 | Maps persist as a manifest plus dense per-chunk MemoryPack arrays; chunk `Version` increments on tile writes only | `MapRepository`, `EditorMapsWindow` (see `10-editors.md` §6) |
| P4 | Schema is created with `CheckExistence` only; there is no migration path | `SchemaBootstrap.cs:11-12` |

## 3. Seams that already exist

A restructure can cut along these without inventing abstractions:

| Seam | Interface / boundary | Quality |
|---|---|---|
| Transport | `ITransport`, `IClientTransport`, `LoopbackTransport` | Clean; only two implementations, no SFML/MonoGame coupling |
| Serialization | `PacketSerializer`, `ComponentTypeRegistry`, `IntentRegistry` | Centralised but static and global |
| Simulation systems | `ISimulationSystem` | Clean signature, but no metadata (no phase, no read/write declaration) |
| Hosting | `IHostedService` (`Server`), `Host.CreateDefaultBuilder` | Standard .NET hosting; composition is one method |
| Replication | `DeltaEncoder` / `DeltaReplicator` / `EventFanout` / `InterestManager` | Separated; `DeltaEncoder` is pure over `World` |
| Client rendering | `IRenderer`, `RenderPipeline` | Thin, ordered list — the easiest place to swap SFML for MonoGame |
| Content store | `ContentRepository`, `MapRepository` | Interface-free but single-purpose classes |
| UI layout | `LayoutBuilder` + DTOs | Data-driven; the only Iguina-free part of the UI |
| Editors | Avalonia + `SfmlRenderBlit` | The Avalonia/SFML boundary is one file |

## 4. Duplication and parallel implementations

| Concept | Implementation A | Implementation B | Divergence to know about |
|---|---|---|---|
| Packet dispatch | `Host/Network/PacketDispatcher.cs` (`Session` or `EntityId` first param, expression trees) | `Client.Framework/Network/PacketDispatcher.cs` (registration by instance, unregister per session) | Different lifetime and parameter conventions |
| Connection | `Host` + `UdpTransport` (server) | `Client.Framework/Network/Connection.cs` + `UdpClientTransport.cs` | Client owns reconnect/polling; server owns peer lifecycle |
| Directories | `Persistence/Directories.cs` (server data, content, DB) | `Client.Framework/Constants/Directories.cs` (client content, tiles, UI) | Both root at `AppContext.BaseDirectory`; disjoint path sets; client writes content through the Persistence class |
| Intent registry | `Server/Program.cs:32-56` | `Client/Game.cs:118-145` | Two hard-coded lists that must stay in sync; 25 entries each |
| Character mapping | `CharacterService.CreateCharacter` (definition → `Character` → components) | `CharacterService.WriteCharacterSave` (components → `Character`) | Two hand-written field maps over the same 12-field record |
| Map representation | `Definitions.Map` (catalog) | `World.MapDefs` (server runtime) and client `World.CurrentMap` | Three copies; client stores exactly one map |
| Movement timing | Server: tick-based `MovementSystem` | Client: `MovementComponent` pixel offsets + `MovementSystem` integration | Different units and different authority rules |
| Simulation step | Server: `TickPipeline` at 20 Hz | Client: `SystemScheduler` at frame rate | Same `World` type, disjoint system sets |
| Component tags | `Simulation/ComponentTypes.RegisterDefault` | Client registers `NetworkId` (18) elsewhere | 17 unassigned, 22+ free; registration order matters |

## 5. Change-impact matrix

For each restructure goal, the files that *must* be touched, in dependency order.

### 5.1 Split or re-layer projects

1. Every `.csproj` under `src/` (11 files) and `CryBits.slnx`.
2. `Directory.Build.props` / `Directory.Packages.props` if package ownership moves.
3. Namespace migration across all 410 `.cs` files if project names change.
4. Output paths: three projects currently collide in `Build/Client and Editors/` (`Client`, `Editors`, `Client.Launcher`).
5. Blocking edges to break first, in order of leverage:
   - `Simulation → Protocol` (would require moving `ComponentTypeRegistry`/`IntentRegistry` or the `[MemoryPackable]` blobs out of `Protocol`).
   - `Client → Persistence` (only consumer: `MapRepository` at `GameSession.cs:106`).
   - `Client.Framework → Persistence` (transitively forces linq2db on `Editors`).
   - `Client.Launcher → Host` (only needed for offline mode; isolates if `EmbeddedHostRunner` moves).

### 5.2 Replace the ECS storage

1. `Core/EntityRegistry.cs` — the whole store.
2. `Core/World.Entity.cs` — `Set`/`Get`/`Has`/`Remove`/`Destroy` surface (public API of the simulation).
3. `Core/WorldEvents.cs` — observation model (component subscribers, tag filters).
4. `Core/World.cs` — spatial-grid subscriptions in the constructor.
5. `Host/Replication/DeltaEncoder.cs` — `GetAllComponents`, `GetVersion`, `GetRemovals`, `KnownEntities`.
6. `Client/Replication/SnapshotApplier.cs` — reverse mapping by tag.
7. All 21 components in `Simulation/Components` if change semantics change (mutable class → immutable struct changes every system).
8. All 16 systems (they read/write components directly).

### 5.3 Change the wire protocol

1. `Protocol/Packets/**` — 20+ packet files.
2. `Protocol/Serialization/*` — tag registries.
3. `Simulation/Intents/**` and `Simulation/Events/**` if intent/event ids move.
4. `Host/Ingress/IntentIngress.cs`, `Host/Network/PacketDispatcher.cs`, every `[PacketHandler]` in Host and Client.
5. `Client/Network/**` (handlers + senders), `Client/Replication/SnapshotApplier.cs`.
6. Both intent registration lists.
7. `ComponentTypes.cs` and every `[MemoryPackable]` type that crosses the wire.

### 5.4 Replace the rendering stack (SFML → MonoGame)

1. `Client/Rendering/**` — `SpriteBatch` (116 lines) is the SFML wrapper every renderer talks to; `IRenderer` and `RenderPipeline` are already abstract.
2. `Client/UI/UiContext.cs` + Iguina driver wiring — Iguina rendering is SFML-specific (`Iguina.Drivers.Sfml`).
3. `Client.Framework/Assets/*` — texture/font loading.
4. `Client.Framework/Audio/AudioManager.cs` — SFML audio.
5. `Client/Input/*` — `SFML.Window` keyboard/mouse enums are used directly by systems (`MovementInputSystem.cs:10`, `AttackSystem.cs:9`, `ItemPickupSystem.cs:9`).
6. `Editors/Graphics/**` + `Editors/Utils/SfmlRenderBlit.cs` + `Editors/Iguina/*`.
7. `CryBits.Client`, `CryBits.Editors`, `CryBits.Client.Framework`, `CryBits.Client.Launcher` package references.

### 5.5 Make the server multi-threaded or multi-zone

1. `WorldHost` owns exactly one `World`, one `TickPipeline`, one transport.
2. `SessionManager` is a flat list plus an entity map — no zone/instance index.
3. `InterestManager` caches `world.SpatialGrid` at construction (`InterestManager.cs:10`), which `World.Clear()` replaces.
4. `TradeService` / `PartyService` keep cross-player state in process-local dictionaries, keyed by `EntityId` — not portable across zones.
5. `CharacterService.Join/Leave` mutate `World` directly from packet handlers (`CharacterService.cs:230-273`, `149-173`).
6. `ServerContext` statics (`ServerContext.Host`, `.Catalog`, `.LoggerFactory`) assume one server per process.

### 5.6 Change content/data formats

1. `Definitions/**` — every definition type carries MemoryPack attributes and is also JSON-persisted; format changes affect both.
2. `Persistence/Serialization/JsonConfig.cs` + `JsonConverters.cs`.
3. `Persistence/Repositories/ContentRepository.cs` and `MapRepository.cs`.
4. `Editors/Forms/**` — every editor binds directly to definition types.
5. `Host/DataLoader.cs` and `Host/Services/ContentService.cs`.
6. `Client/Replication/SnapshotApplier.cs` and `MapHandler.cs` for map/chunk shape changes.

## 6. Decisions required before restructuring

Each is a fork with concrete consequences. Listed in the order they constrain everything else.

| # | Decision | Options as the code stands | Consequence |
|---|---|---|---|
| D1 | Does the client keep running a `World`? | (a) keep shared component types + local mirror, (b) introduce a separate presentation model, (c) client-predicted full simulation | (a) is today's model; (b) duplicates every component; (c) requires reconciliation that does not exist |
| D2 | Is the simulation library allowed to depend on the wire format? | (a) keep `Simulation → Protocol`, (b) move tags/serialization contracts into a neutral layer | (b) touches `ComponentTypes`, every `[MemoryPackable]`, `DeltaEncoder`, `SnapshotApplier` |
| D3 | Authority boundary for movement | (a) keep server-authoritative + client prediction without rollback, (b) add input sequence + reconciliation | (b) changes `MoveIntent`, `Position` history, `SnapshotApplier`, `MovementSystem` on both sides |
| D4 | Where do cross-player domain services live? | (a) Host dictionaries (today), (b) simulation systems with components | (b) requires components for party/trade and persistence for them; today they vanish on restart |
| D5 | Is `EntityId` reused / generated? | (a) monotonic per process (today), (b) generational handles, (c) server-assigned stable ids persisted | (b)/(c) change replication, client mapping, and every spawner |
| D6 | Fixed-timestep client or interpolation-only client? | (a) variable (today), (b) fixed accumulator + interpolation | (b) changes every client system's timing contract (`Update(World, float dt)`) |
| D7 | Single-world server vs zone/instance sharding | (a) single `World` (today), (b) per-zone `World` + router | (b) changes `SessionManager`, `InterestManager`, `ServerContext`, all services |
| D8 | Editors: remote mutation of live catalog vs staged content pipeline | (a) live (today), (b) staging + validation + reload | (b) changes `ContentService`, `ContentRepository`, all editor save paths, server reload path |
| D9 | UI framework ownership | (a) Iguina everywhere (today), (b) Iguina for game, native Avalonia for editors, (c) replace with engine-native UI | (b)/(c) changes `LayoutBuilder`, all 25 views, editors' preview, `Layout.json` |
| D10 | Where does configuration come from? | (a) `Globals.Config` static defaults (today; `settings.json` is not loaded), (b) options binding | (b) touches every `Config.*` read, boot order, and the editors |

## 7. Where behaviour is emergent (highest regression risk)

These are places where correctness is a side effect of ordering, timing, or global state rather than an explicit contract. A structural change is most likely to alter behaviour here.

| Area | Why it is fragile | Where |
|---|---|---|
| Same-tick vs next-tick effects | A system placed after its producer sees the effect this tick; before, next tick. Four documented one-tick delays already exist (shop settlement, hotbar use, equipment from inventory, aggro) | `HostPipelineBuilder.cs:17-37`, `05-simulation-systems.md` §6 |
| Dirty vs changed | `Dirty.Mark` is unconditional on `Set`; `Changed` requires `!Equals(old, new)`. Collection members compare by reference | `World.Entity.cs:49-61` |
| Removal replication for destroyed entities | `EntityRegistry.Destroy` stamps removal version `0`, so component-removal deltas never fire; clients learn via `RemovedEntities` | `EntityRegistry.cs:37-52` |
| Spatial grid consistency | Maintained by constructor subscriptions; `world.Entities.Set` is public and bypasses them; `World.Clear()` replaces the grid instance while `InterestManager` holds the old one | `World.cs:26-34,55-59`, `InterestManager.cs:10` |
| Client-side prediction | Local moves are applied and sent with no rollback; replicated `Position` is deliberately ignored for the local player | `MovementInputSystem.cs:56`, `MovementSystem.cs:20-43` |
| Keyframe recovery | `RequestKeyframe()` only zeroes a local counter and sends nothing; a baseline mismatch cannot self-heal | `ReplicationState.cs:21-24`, `SnapshotApplier.cs:47-51` |
| Map streaming interleaving | Chunks and map packets are labelled `ReliableOrdered` but delivered reliable-*unordered* (D-invariant N3), while deltas are labelled `Sequenced` and delivered reliable-ordered; the client discards chunks that arrive before the map exists | `MapHandler.cs:79-102`, `12-runtime-flows.md` §8.3 |
| Save completeness | `WriteCharacterSave` silently skips if any of eight components is absent | `CharacterService.cs:186-187` |
| Shutdown ordering | `StopAsync` saves characters *before* cancelling the tick loop | `Server.cs:73-87` |
| Console concurrency | `SeedCommand` mutates catalog, `World.MapDefs`, and spawns NPCs while ticks run | `Server/Commands/SeedCommand.cs` (see `06-host-and-server.md` §5.7) |
| Editor version bumps | Tile writes bump `MapChunk.Version`; attribute and zone writes do not, so clients do not re-stream | `10-editors.md` §6 |
| Auth access level | `AccessLevel` is overwritten to `Administrator` on every successful login | `AuthService.cs:61` |

## 8. Verification capability that does not exist

A restructure of this size has no safety net today. What is absent, and the smallest thing that would substitute:

| Missing | Consequence for a restructure | Minimum viable substitute |
|---|---|---|
| Test project | No regression signal for gameplay or serialization | xUnit project referencing `Simulation` + `Protocol`; headless `World` driver |
| Deterministic simulation harness | Tick outcomes cannot be compared before/after | A scripted intent list + `World` snapshot hash per tick |
| Packet round-trip tests | Registry or `MemoryPack` changes fail silently at runtime | Round-trip every `IPacket`, `Intent`, component |
| Golden map/content fixtures | Content format changes are unverifiable | A tiny fixture catalog + one map with one chunk |
| Protocol/version negotiation | Server and client drift is undetectable at connect time | Version field in the connect handshake |
| CI test step | `dotnet build` is the only gate | `dotnet test` in the existing workflow |
| Multi-client integration harness | Replication/interest regressions only appear in play | `LoopbackTransport` already supports in-process pairs — usable for a two-session test |

`LoopbackTransport`/`LoopbackPair` (`src/CryBits.Transport/Transports/`) is the single most useful existing asset for building that harness.

## 9. Reading order for a restructure agent

1. `00-overview.md` — mental model and document map.
2. `01-build-and-project-graph.md` — what compiles against what.
3. `12-runtime-flows.md` — the behaviours that must keep working.
4. `04-simulation-core.md` + `05-simulation-systems.md` — the core that every other layer assumes.
5. `06-host-and-server.md` + `07-persistence-and-data.md` — server composition and durability.
6. `08-client-runtime.md` + `09-client-ui.md` + `11-client-framework-and-launcher.md` — the client surface.
7. `02-foundations-definitions.md` + `03-protocol-and-transport.md` — the shared contracts.
8. `10-editors.md` — the tooling surface, which is the most mechanically coupled to a rendering swap.
9. This document — before writing any plan.

## 10. Restructure checklist

Ordered so that each step is verifiable before the next depends on it.

1. Add a build+test CI gate and a headless simulation harness (no behaviour change).
2. Freeze the current wire format by adding a protocol version to the connect handshake and round-trip tests for every packet, intent, and component tag.
3. Decide D2 and D10, because they determine which projects can move.
4. Cut `Client → Persistence` and `Client.Framework → Persistence` (small, isolated), then `Client.Launcher → Host` if offline mode is extracted.
5. Decide D1/D3/D6 together — client simulation model is one decision, not three.
6. Decide D4/D7 together — cross-player state and world partitioning.
7. Only then change ECS storage or pipeline orchestration.
8. Rendering replacement (SFML → MonoGame) can proceed in parallel with 1–4 because its seam (`IRenderer`/`RenderPipeline`/`SfmlRenderBlit`) is isolated, but it must not be mixed with ECS or protocol changes in the same step.
9. Editors last: they consume both the content format and the rendering stack.
