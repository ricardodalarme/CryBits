# CryBits Target Architecture Specification

> **Basis:** `docs/architecture/README.md` and documents `00`–`13` only. No `src/` inspection was performed.
> **Status:** target-state architecture, not a migration plan. No phased rollout, effort estimates, or backwards-compatibility constraints are assumed.
> **Citation style:** `[03 §5.6]` means `docs/architecture/03-protocol-and-transport.md`, section 5.6.

---

## 0. Executive Verdict

CryBits is a functioning ORPG whose architecture is held together by **accidental ordering, global mutable state, and duplicated contracts**. The engine does not have a weak implementation of a good design; it has a good game trapped inside a design where:

- the simulation depends on the wire format `[04 §2]`;
- the client depends on the server’s database layer `[01 §5.4]`;
- the launcher reaches into server internals through `InternalsVisibleTo` and a hand-copied composition root `[06 §11]`;
- gameplay sequencing exists only as the insertion order of a `List<ISimulationSystem>` `[04 §6.2]`;
- change detection is an `object.Equals` call that behaves differently for scalars and collections `[04 §5.1]`;
- the spatial index is maintained by constructor-installed event subscriptions that any caller can bypass `[04 §5.3]`;
- a lost snapshot can permanently desynchronize a client because keyframe recovery does not exist `[03 §6.6]`, `[08 §6.4]`;
- editors mutate the live server catalog with no staging, validation, or revisioning `[10 §6.4]`, `[12 §19]`;
- there is no test project, no deterministic harness, no protocol version negotiation, and no CI gate beyond compilation `[01 §11]`, `[13 §8]`.

The target architecture replaces this with six hard boundaries:

1. **A deterministic, zone-partitioned simulation kernel** that knows nothing about networking, persistence, rendering, or editors.
2. **A schema-first contract layer** that generates components, commands, events, snapshots, and serializers at compile time.
3. **A server runtime** that owns sessions, replication, interest management, durability, and content activation, with no world mutation from network callbacks.
4. **A client presentation replica and prediction engine** that shares only the deterministic movement kernel with the server, never the server ECS or gameplay systems.
5. **An immutable, validated, revisioned content pipeline** with a real content service, staged publishing, and atomic activation.
6. **A single UI stack (Avalonia) and a single game rendering stack (MonoGame)**, connected through a renderer-agnostic presentation/draw-list seam and a proper editor canvas backend.

The rest of this document specifies that target in detail.

---

# 1. Brutal Architectural Critique of the Current Engine

## 1.1 The dependency graph is the architecture, and the architecture is wrong

The project graph is a DAG, but a DAG is not a layering. The current edges encode policy accidents as compile-time dependencies.

| Defect                                                        | Evidence                             | Structural consequence                                                                                                                                                                                                                                                                                   |
| ------------------------------------------------------------- | ------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Simulation → Protocol`                                       | `[01 §5.4]`, `[04 §2]`               | The domain simulation cannot compile, run, or be tested without the wire assembly. `ComponentTypes.RegisterDefault()` in Simulation populates a static registry in Protocol `[04 §7.2]`. Every component is `[MemoryPackable]`, so the wire ABI is embedded in the domain model.                         |
| `Client → Persistence`                                        | `[01 §5.4]`, `[07 §2]`               | The game client constructs `MapRepository` and writes map files `[07 §6.4]`, `[08 §7.4]`. A presentation client has a compile-time dependency on the server’s data layer.                                                                                                                                |
| `Client.Framework → Persistence`                              | `[01 §5.4]`, `[11 §11]`              | Every editor transitively links linq2db, `Microsoft.Data.Sqlite`, and SQLite native assets because two JSON helper methods live in the persistence assembly `[07 §11.1]`.                                                                                                                                |
| `Client.Launcher → Host`                                      | `[01 §5.4]`, `[06 §11]`, `[11 §6.6]` | The offline mode rebuilds the server composition by hand, reaches internal `PacketDispatcher`, `WorldHost`, `HostPipelineBuilder`, and services via `InternalsVisibleTo`, and has already diverged: no `ContentService`, no WAL, no `Leave` on disconnect, no intent registry `[06 §11]`.                |
| Three executables share one output folder                     | `[01 §4.4]`, `[01 §7.3]`             | `CryBits.Client`, `CryBits.Client.Launcher`, and `CryBits.Editors` all write to `Build/Client and Editors/net11.0/`. The editor folder contains `Host`, `Simulation`, `Persistence`, and SQLite because a library in the same folder references them.                                                    |
| `Server → Persistence` and `Server → Simulation` are implicit | `[01 §5.4]`                          | The server compiles against assemblies it does not declare. Removing a Host reference silently breaks the server.                                                                                                                                                                                        |
| `Definitions` is a dumping ground                             | `[02 §7.1]`, `[02 §8]`               | The same assembly carries the domain model, MemoryPack attributes, JSON attributes, server configuration, slot constants, screen constants, `Character`, tile attributes, and chat colors. It is simultaneously the domain layer, the wire schema, the disk schema, and the global configuration object. |
| No ports and adapters                                         | `[06 §5.8]`, `[07 §8]`               | Services bind to concrete repositories, concrete `WorldHost`, concrete transport, and concrete `DefinitionCatalog`. There is no seam for a test store, a deterministic harness, or an alternative transport.                                                                                             |
| No automated verification                                     | `[01 §11]`, `[13 §8]`                | No test project, no analyzers, no `TreatWarningsAsErrors`, no lock-file enforcement, no protocol round-trip tests, no golden content. The build is the only quality gate.                                                                                                                                |

**Root cause:** the project graph was allowed to express “what code needs what” instead of “what policy is allowed to know what.” That is why serialization format, database technology, and process topology leak into gameplay and UI code.

## 1.2 The state model is not an ECS and cannot enforce its own invariants

`World` is a god object: it owns the catalog, map definitions, spatial grid, entity registry, event bus, dirty set, tick counter, and spawner `[04 §5.1]`. `EntityRegistry` is public and writable from outside `World` `[04 §8.2]`. Components are mutable reference records, many containing arrays or lists `[04 §7.1]`.

The consequences are not theoretical:

| Defect                                                                   | Evidence                  | Failure mode                                                                                                                                                                                          |
| ------------------------------------------------------------------------ | ------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Only `World.Set`/`Remove` mark dirty, but `World.Entities.Set` is public | `[04 §5.3]`, `[13 S3]`    | A direct registry write updates a component but never raises events or marks dirty; the spatial grid, replication, and UI all silently miss it.                                                       |
| Change detection uses `Equals(old, new)`                                 | `[04 §5.1]`               | Scalars compare by value; arrays and lists compare by reference. Replacing an identical inventory array marks the entity dirty and raises `Changed`; mutating a shared array in place raises nothing. |
| `Dirty.Mark` is unconditional, `Changed` is conditional                  | `[04 §11]`, `[13 §7]`     | “Dirty” and “changed” are two different, undocumented semantics.                                                                                                                                      |
| Spatial grid is maintained by three constructor subscriptions            | `[04 §5.3]`, `[13 S4]`    | Any bypass leaves stale occupancy. `World.Clear()` replaces the grid, but `InterestManager` cached the old grid reference `[06 §5.7]`.                                                                |
| `EntityId` is a monotonic `long` with no generation                      | `[04 §5.2]`, `[13 S5]`    | Stale IDs are indistinguishable from dead IDs; `default(EntityId)` is a failure sentinel because `0` is never allocated `[04 §11]`.                                                                   |
| Component versions are tick stamps, removals use `0` on destroy          | `[04 §5.2]`, `[04 §11]`   | Destroyed entities never produce per-component removal deltas; removal bookkeeping grows without bound.                                                                                               |
| `PathFollow` is neither `[MemoryPackable]` nor registered                | `[04 §7.2]`, `[05 §5.8]`  | The only server-only component is also the only one with a different storage/lifecycle model.                                                                                                         |
| `ChunkGrid` is one global grid across all maps                           | `[04 §6.5]`               | Every consumer must re-filter by `Position.MapId`; queries cannot be map-scoped; a single grid instance is replaced by `Clear()`.                                                                     |
| `FindPlayer` is a linear scan                                            | `[04 §11]`                | Private chat and services are O(entities).                                                                                                                                                            |
| Pathfinder ignores `CollidableTag` entities                              | `[04 §6.6]`, `[05 §11.4]` | A produced path can be unwalkable; the mover silently drops steps.                                                                                                                                    |
| `Random.Shared` is the only RNG                                          | `[05 §11.4]`              | The same inputs do not produce the same outputs; replay, rollback, and deterministic tests are impossible.                                                                                            |
| No wall-clock time, but also no integer time model                       | `[05 §11.4]`              | Timers are ad hoc private `_lastTick` fields; systems cannot be composed or tested independently.                                                                                                     |

**Root cause:** the engine calls a type-keyed sparse dictionary an ECS, but it lacks the properties that make an ECS useful: dense storage, structural change tracking, deterministic query order, immutable component semantics, and a single mutation gateway. It is a bag of objects with a version stamp.

## 1.3 The tick pipeline is the de facto game design document

The only statement of gameplay sequencing is `HostPipelineBuilder.Build` `[04 §6.2]`. There are no phases, no declared reads/writes, no dependency graph, no enable/disable, and no assertions. Same-tick versus next-tick behavior is emergent.

The documented consequences:

- Shop settlement is one tick late because `ShopSystem` (13) emits `ItemTakenEvent`/`ItemGivenEvent` consumed by `InventorySystem` (10) `[04 §6.4]`, `[05 §6.15]`.
- Hotbar item use is one tick late because `HotbarSystem` (12) emits `ItemUsedEvent` after `EquipmentSystem` (9) and `InventorySystem` (10) `[05 §6.14]`.
- Potion XP and potion death are one tick late because `InventorySystem` (10) emits `XpAwardedEvent`/`PlayerDiedEvent` consumed by `LevelingSystem` (7) and `DeathSystem` (8) `[04 §6.4]`.
- Aggro is one tick late because `AggroSystem` (6) writes `NpcState.TargetId` read by `NpcBrainSystem` (2) `[05 §6.8]`.
- `AttackCooldown` is named as a countdown but stores the last-attack tick `[04 §11]`.
- `MapLoadingTag` is set by `DeathSystem` but cleared only in the Host `[05 §6.10]`.
- `WorldInitializer.Initialize()` is non-idempotent for entities; each editor map write spawns another NPC per `MapNpc` `[06 §11]`.

The event buffer also has two iteration styles: `DeathSystem` snapshots the count, while `EquipmentSystem` and `InventorySystem` use `foreach` and emit into the same buffer `[04 §11]`. One is append-safe; the other is a latent enumerator invalidation.

**Root cause:** ordering is implicit and therefore unverifiable. A system’s position relative to another is the only contract, and that position is a single list in a Host class. Reordering two systems silently changes gameplay and cannot be caught by the compiler or a test.

## 1.4 Gameplay domains are split across the simulation and the Host

The engine has two different notions of “where game state lives”:

- Movement, combat, XP, death, loot, regen, inventory, equipment, hotbar, shop, chat, NPC brains, and respawn live in `CryBits.Simulation` `[00 §6]`.
- Trade, party, authentication, character lifecycle, and content CRUD live in `CryBits.Host/Services` `[00 §6]`, `[06 §5.8]`.
- Party and trade state live in Host memory dictionaries keyed by `EntityId`, outside the ECS, outside persistence, and outside the tick pipeline `[05 §11.3]`, `[06 §7.2]`.

This produces:

- `XpShareComponent` and `XpShareIntent` as a bridge from the Host party service into the simulation `[05 §6.9]`.
- Recursive party XP splitting because every member carries an `XpShareComponent` whose recipients also carry one `[05 §6.9]`.
- `TradeCommitIntent`, an untagged intent submitted directly to the funnel, as the only bridge from trade to inventory `[05 §7.3]`.
- A trade offer window where the inventory is protected only by convention; between offer and commit, the items can be moved or dropped `[12 §15]`.
- No party or trade survival across crash/restart `[07 §7.7]`.
- Cross-zone party/trade impossible because the dictionaries are keyed by process-local entity IDs `[06 §5.8]`.

**Root cause:** “service” was used as a synonym for “stateful gameplay domain,” and the simulation was treated as a library of entity mutations rather than the owner of the game’s state machine.

## 1.5 Networking is a set of accidental contracts

The protocol layer is small, but every important contract is implicit or broken:

| Defect                                                                                               | Evidence                            | Consequence                                                                                                                                                                                      |
| ---------------------------------------------------------------------------------------------------- | ----------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `DeliveryChannel` ordinals do not match LiteNetLib’s `DeliveryMethod`                                | `[03 §5.6]`, `[13 N3]`              | Traffic labeled `ReliableOrdered` travels reliable-unordered; labeled `Sequenced` travels reliable-ordered; labeled `ReliableUnordered` travels unreliable-sequenced.                            |
| No protocol version, schema hash, or feature negotiation                                             | `[03 §5.3]`, `[13 §8]`              | Client and server built from different commits fail at runtime in arbitrary ways.                                                                                                                |
| Union tags are compile-time constants and append-only by convention                                  | `[03 §5.3]`                         | Inserting or renumbering a packet silently changes the ABI.                                                                                                                                      |
| Intent and component registries are static, process-global, and populated by hand in multiple places | `[03 §5.4]`, `[03 §5.5]`, `[13 S7]` | Two hard-coded lists of 25 intents must stay in sync; tag 17 is unused, tag 18 is client-only, and registration order determines correctness.                                                    |
| Keyframe recovery does not exist                                                                     | `[08 §6.4]`, `[03 §6.6]`            | `RequestKeyframe()` only sets a local counter and sends nothing. A baseline mismatch permanently desynchronizes the client.                                                                      |
| Delta baselines are the client’s last acked tick with no history                                     | `[06 §6.6]`                         | A stale ack widens the resend set but cannot recover a dropped snapshot; `KnownEntities` is mutated at encode time, so the server believes the client knows entities it may never have received. |
| Entity spawn requires all components the client spawner expects                                      | `[03 §6.6]`, `[13 N4]`              | Missing a component silently aborts the spawn; subsequent changes for that server entity are discarded forever.                                                                                  |
| Chunk/map ordering is not guaranteed                                                                 | `[03 §5.6]`, `[12 §7]`              | Chunks can arrive before the map manifest and are discarded.                                                                                                                                     |
| Explicit disconnect suppresses `OnDisconnected`                                                      | `[03 §11]`                          | The server must manually compensate; session lifecycle is not event-complete.                                                                                                                    |
| Client `PacketDispatcher` is static and process-global                                               | `[03 §6.3]`, `[11 §11]`             | One session can unregister another session’s handler; duplicate registration silently overwrites.                                                                                                |
| Movement prediction has no reconciliation                                                            | `[08 §6.4]`, `[12 §10]`             | The client predicts, sends intent before validation, and then ignores the authoritative `Position` for the local player.                                                                         |
| No input sequencing, no RTT/jitter/loss budget, no snapshot interpolation                            | `[08 §6.5]`                         | The client is a display for a one-way stream plus a local fantasy.                                                                                                                               |

**Root cause:** the wire protocol was treated as an implementation detail of MemoryPack rather than as a versioned, generated, tested contract. Delivery semantics were inferred from enum names instead of specified. Client prediction was added as a presentation trick, not as a reconciliation protocol.

## 1.6 Persistence is a side effect, not a durability boundary

The storage layer is synchronous, unversioned, and embedded in the tick thread:

- Schema creation is `CheckExistence` only; there is no migration table, no `ALTER` path, no schema hash `[07 §5.2]`, `[13 P4]`.
- The entire character is a JSON blob in `characters.Data`, declared `NVarChar(255)` but holding multi-kilobyte JSON `[07 §7.2]`.
- There are no transactions, no batching, and no serialization around the shared `DataConnection` `[07 §11.6–11.8]`.
- Repository calls run on the tick thread because packet handlers run inside `Transport.Poll()` inside `WorldHost.Tick()` `[07 §6.2]`, `[07 §11.7]`.
- Characters save only on create, leave, and shutdown; there is no autosave `[07 §11.4]`.
- Save silently skips if any of eight components is missing `[07 §11]`, `[13 P1]`.
- Shutdown saves characters before cancelling the tick loop `[06 §6.5]`, `[13 §7]`.
- The offline host uses a different DB path, no WAL, and a different composition `[07 §11.24]`, `[11 §6.6]`.
- Content `SaveAll` never deletes removed definitions; map `SaveAllMaps` deletes stale map directories but `SaveMap` does not prune stale chunk files `[07 §11.11–11.13]`.
- Attribute and zone edits do not bump `MapChunk.Version`, so clients do not re-stream changed chunks `[10 §11.6]`.
- The client writes received maps into the same `Content/Map` layout as the server `[07 §7.5]`, `[08 §7.4]`.

**Root cause:** persistence was implemented as “call a repository when a handler happens to need it,” not as a durability boundary with snapshots, transactions, migrations, and a writer that is isolated from the simulation clock.

## 1.7 Rendering, UI, and editors are coupled through third-party types and duplicated logic

The client’s rendering seam (`IRenderer`, `RenderPipeline`) is good in principle `[13 §3]`, but the actual surface leaks SFML types everywhere:

- `SpriteBatch.Draw` takes SFML `Texture`, `Color`, and exposes `RenderWindow` `[08 §8]`.
- `SpriteComponent` stores an SFML `Texture` and `Color`; it cannot be serialized or shared `[08 §7.3]`.
- `CameraManager` exposes `System.Drawing.Rectangle` `[08 §8]`.
- `ChatCommandDispatcher` and `IChatCommand` take `SFML.Graphics.Color` `[09 §8.3]`.
- `AudioManager` exposes SFML `Sound` and `Music` `[11 §8.1]`.

The UI is worse:

- Every view resolves widgets by hardcoded string names from a JSON registry; a rename throws `KeyNotFoundException`, a retype throws `InvalidCastException` `[09 §11]`.
- Dynamic content is pushed from a per-frame `PostDraw` multicast; Chat creates `Paragraph` entities inside the draw callback `[09 §11]`.
- View models are never disposed; subscriptions survive `World.Clear()` `[09 §11]`.
- View models subscribe to `OnChanged` only, so a component added and never changed never reaches the UI `[09 §11]`.
- Two `OptionsView` classes duplicate the same persistence logic `[09 §11]`.
- Weather movement is frame-rate dependent; fog and lightning are drawn in world space and can be off-screen `[08 §11]`.
- The UI layout file is absent from the repository, and the runtime treats a missing file as an empty screen `[09 §11]`.

The editors duplicate the client’s map rendering and weather simulation, then bridge SFML to Avalonia by reading the framebuffer back to CPU and `Marshal.Copy`-ing it into a `WriteableBitmap` twice per frame per canvas `[10 §6.3]`. They also contain dead or non-functional paths: `Tile.List` is never populated, zone authoring cannot create `SpawnTile`, `AttributesPane.Catalog` is never assigned, layer edits are UI-only, and the theme preview never reloads `UISystem` `[10 §11.3]`.

**Root cause:** there is no renderer-agnostic presentation model. Rendering, UI, editor, and gameplay state are the same objects. The editor is a second game client with a different renderer and a different concurrency model, not a tool built on shared documents and services.

## 1.8 What the current architecture actually optimizes for

It optimizes for **locality of editing**: a developer can add a packet by editing a union interface and a handler method; add a system by inserting a line in a list; add a field by appending to a record. That is a real virtue, but it is purchased with:

- no compile-time contract validation,
- no determinism,
- no testability,
- no versioning,
- no process isolation,
- no content validation,
- no failure recovery.

The target architecture must preserve the *ease of adding a gameplay rule* while making the *contracts* explicit, generated, and enforced.

---

# 2. Core Architectural Decisions

## 2.1 The ten required decisions

| #       | Fork                                      | Decision                                                                                                                                                                                                                                                                                                                                                          | Why this is the strongest model for a 2D ORPG                                                                                                                                                                                                                                                          |
| ------- | ----------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| **D1**  | Does the client keep running a `World`?   | **No server ECS on the client.** The client runs a `ReplicaWorld` (presentation state) plus a `PredictedPlayerState`. The only simulation logic shared with the server is a pure deterministic **movement kernel**.                                                                                                                                               | Full client-side ECS duplicates gameplay and inevitably diverges. A presentation replica keeps the client thin, eliminates component-type coupling, and lets prediction be scoped to the one thing that must feel instant: local movement. Remote entities interpolate instead of simulating.          |
| **D2**  | May simulation depend on the wire format? | **No.** `CryBits.Simulation` depends only on `Core`, `Content`, and `Simulation.Contracts`. Wire types are generated into `CryBits.Protocol` from the same schema files, but there is no project reference.                                                                                                                                                       | The simulation becomes headless, testable, replayable, and independent of transport. Serialization changes stop rippling into gameplay.                                                                                                                                                                |
| **D3**  | Movement authority                        | **Server-authoritative with client prediction, input sequence numbers, authoritative correction, and replay of unacknowledged inputs.** No full rollback of the world.                                                                                                                                                                                            | This is the only model that gives responsive movement and a server that cannot be teleported by a modified client. Full rollback is unnecessary for a tile-based ORPG; local reconciliation is sufficient and far simpler.                                                                             |
| **D4**  | Where do party and trade live?            | **In the simulation’s `WorldCoordinator` as first-class domain aggregates**, driven by commands/events in the tick. Party membership is durable; trade sessions are ephemeral and use explicit item reservations.                                                                                                                                                 | Cross-player state must be deterministic, testable, cross-zone capable, and durable where it matters. Host dictionaries cannot provide any of those. Reservations remove the “items can vanish between offer and commit” failure.                                                                      |
| **D5**  | Entity identity                           | **Three identities:** `EntityKey` (128-bit UUIDv7, stable, persisted and cross-zone), `EntityHandle` (32-bit index + 32-bit generation, process-local ECS handle), `WireEntityId` (32-bit per-session alias for replication and client commands).                                                                                                                 | A pure monotonic `long` cannot detect stale references or survive a process boundary. A pure UUID is too large and slow for ECS hot paths. A pure generational handle is not stable enough for persistence, trade, or cross-zone references. The triad gives each layer exactly the identity it needs. |
| **D6**  | Client timestep                           | **30 Hz fixed authoritative tick; 30 Hz fixed client prediction; render-frame interpolation.**                                                                                                                                                                                                                                                                    | Variable-dt simulation makes gameplay frame-rate dependent and non-reproducible. Fixed-step prediction plus interpolation is the standard correct model for an authoritative online game. 30 Hz is a better responsiveness/CPU tradeoff than 20 Hz for combat and movement, while remaining cheap.     |
| **D7**  | Single world vs zones                     | **One logical world, partitioned into independent `Zone` shards.** A zone owns one or more maps, its own ECS, spatial index, RNG streams, and system schedule. Zones tick sequentially per shard and can run in parallel across shards. Cross-zone state is handled by a deterministic `WorldCoordinator`. Process-level sharding is supported behind `IZoneBus`. | A single global `World` makes every query global, every reset global, and every scale-out impossible. Zone sharding gives cache locality, deterministic per-zone execution, and a clean path to multiple processes without forcing distributed transactions into normal gameplay.                      |
| **D8**  | Editors: live mutation vs staging         | **Staged, immutable content revisions.** Editors work in a `ContentWorkspace` against a base revision, validate continuously, publish a candidate bundle, and promote it to live. The server never accepts content writes from a game session; it atomically swaps a `ContentSnapshot` at a tick boundary.                                                        | Live mutation of the running catalog is the single most dangerous tooling decision in the engine. Immutable revisions give validation, rollback, audit, multi-user conflict detection, and crash safety.                                                                                               |
| **D9**  | UI framework ownership                    | **Avalonia for all UI**: client menus/HUD and editors. **MonoGame only owns the game viewport and audio.** No Iguina, no SFML.                                                                                                                                                                                                                                    | One UI stack removes the client/editor split, gives compiled bindings, real accessibility, text input/IME, DPI/resizing, and a mature editor surface. MonoGame remains a focused 2D viewport renderer.                                                                                                 |
| **D10** | Configuration source                      | **Typed options bound from configuration providers**, validated at startup, injected as `IOptions<T>`/`IOptionsSnapshot<T>`. No static `Globals.Config`. Content tunables live in the content revision.                                                                                                                                                           | Static mutable configuration is invisible to tests and impossible to vary per host. Typed options make configuration explicit, validatable, and environment-specific.                                                                                                                                  |

## 2.2 Additional decisions the current documents force

| #       | Fork                       | Decision                                                                                                                                                                                          | Rationale                                                                                                                                                                                                                                         |
| ------- | -------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **D11** | Time and math model        | **Integer-only simulation.** World positions are integer sub-tile units (1/1024 tile); durations are tick counts; formulas are integer/rational. No `float`/`double` in authoritative simulation. | Cross-platform determinism, exact replay, no drift, no platform-dependent rounding. Floats are allowed only in client presentation/interpolation.                                                                                                 |
| **D12** | RNG model                  | **Named deterministic streams** derived from `(WorldSeed, ZoneId, Tick, StreamId)` using a fixed algorithm (xoshiro256** or PCG). No `Random.Shared`.                                             | Replays and tests must reproduce loot, AI, and spawn decisions exactly. Stream separation prevents one system’s RNG consumption from changing another’s results.                                                                                  |
| **D13** | ECS implementation         | **Custom sparse-set ECS with bitset signatures, immutable struct components, generational handles, explicit write scopes, and deterministic ascending-index query order.** No third-party ECS.    | The engine needs stable IDs, deterministic iteration, generated serialization metadata, and a mutation gateway that cannot be bypassed. Third-party ECSs optimize for different tradeoffs and would become a new architectural lock-in.           |
| **D14** | Transport                  | **QUIC (`System.Net.Quic`) with explicit logical channels**, plus a deterministic loopback transport and an optional LiteNetLib adapter behind the same interface. No raw enum casts.             | QUIC provides TLS 1.3, congestion control, multiplexed reliable streams, and unreliable datagrams without inventing a reliability layer. The channel semantics become explicit instead of accidental.                                             |
| **D15** | Serialization              | **Schema-first generated binary serialization.** No MemoryPack, no reflection-based packet dispatch, no attributes on domain types.                                                               | Generated readers/writers eliminate tag drift, support field-level evolution, produce allocation-aware code, and keep domain types clean.                                                                                                         |
| **D16** | Persistence                | **EF Core with PostgreSQL for dedicated servers and SQLite for offline/embedded**, versioned migrations, JSONB character snapshots, an outbox/journal, and a background persistence worker.       | The current linq2db + `CheckExistence` stack cannot evolve. EF Core provides migrations and concurrency; PostgreSQL provides durability and operational maturity; SQLite keeps offline mode first-class without a second hand-written data layer. |
| **D17** | Content and asset identity | **Stable `ContentId` (UUIDv7) and `AssetId` (UUIDv7)**, plus content hashes. No texture indices, no `Guid.Empty` sentinels, no filenames as identity.                                             | Indices and empty GUIDs are the source of silent content corruption. Stable IDs allow validation, refactoring, deduplication, patching, and cross-revision references.                                                                            |
| **D18** | Code generation            | **Roslyn incremental generators** for components, commands, events, snapshots, protocol messages, serializers, validators, and system manifests.                                                  | The engine has too many mechanically synchronized registries. Generation makes the schema the single source of truth and turns drift into a compile error.                                                                                        |
| **D19** | Composition and visibility | **No product `InternalsVisibleTo`.** Composition roots may reference all layers; libraries may not. Architecture tests enforce the DAG.                                                           | `InternalsVisibleTo` between `Host` and `Client.Launcher` is why the offline composition diverged. Composition is a top-level concern, not an assembly-level friendship.                                                                          |
| **D20** | Verification               | **Deterministic harness, replay, golden snapshots, loopback multi-client tests, fault injection, and architecture/protocol/content gates are part of the engine, not an afterthought.**           | An authoritative multiplayer engine without deterministic verification cannot be safely changed. The harness is production code because it defines the simulation’s contract.                                                                     |

## 2.3 Why this combination is coherent

The decisions reinforce one another:

- Integer time and RNG make the zone simulation deterministic.
- Deterministic zones make the harness and replay possible.
- Replay makes protocol and replication changes verifiable.
- Schema generation makes the wire format and component storage evolve together.
- Immutable content makes server hot-swap and client patching safe.
- The client replica removes the need for the client to compile the server ECS.
- Avalonia removes the UI/editor rendering split.
- QUIC removes the custom reliability and channel-semantics bugs.

The result is not “a cleaner version of the current engine.” It is a different architecture with explicit trust boundaries.

---

# 3. Target Technology, Package, and Tooling Stack

| Layer                   | Target choice                                                                                                                    | Replaces                                                                                  | Why                                                                                                                  |
| ----------------------- | -------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------- |
| **Runtime**             | .NET 11 (GA), C# 14, 64-bit, tiered JIT. Server and content service run on Linux; client and editors on Windows/macOS/Linux.     | .NET 11 RC pin `[01 §9.2]`                                                                | Stable SDK, no prerelease packages, predictable support.                                                             |
| **Simulation**          | Custom sparse-set ECS in `CryBits.Simulation`                                                                                    | `EntityRegistry` type-keyed dictionaries `[04 §5.2]`                                      | Deterministic order, immutable structs, generated metadata, explicit dirty tracking, no bypass.                      |
| **Math/time**           | `CryBits.Core` integer world units, tick time, fixed rational formulas                                                           | `short`/`int` ad hoc math, `Random.Shared`, wall-clock client dt `[05 §7.5]`, `[08 §6.1]` | Determinism and replay.                                                                                              |
| **Wire schema**         | Custom `.cbs` schema + Roslyn generator in `CryBits.Protocol`                                                                    | MemoryPack union tags and static registries `[03 §5.3–5.5]`                               | Compile-time message IDs, field evolution, no reflection, no hand-maintained registries.                             |
| **Serialization**       | Generated `Span<byte>` readers/writers using `System.Buffers.Binary`, `ArrayPool<byte>`, `IBufferWriter<byte>`                   | MemoryPack `[03 §5.3]`                                                                    | Predictable allocation, versioned fields, explicit endianness, testable byte layout.                                 |
| **Transport**           | `System.Net.Quic` (MsQuic) + `System.IO.Pipelines`; `LoopbackTransport` for tests/offline                                        | LiteNetLib 2.1.4 and enum cast `[03 §5.6]`                                                | TLS 1.3, congestion control, multiplexed streams, unreliable datagrams, no custom reliability bugs.                  |
| **Content authoring**   | JSON with `$schema` + stable IDs; `System.Text.Json` source generation                                                           | `JsonConfig`/`JsonConverters`, MemoryPack chunks `[07 §5.9]`, `[07 §7.4]`                 | Human-readable, diffable, validatable; no serialization attributes on domain types.                                  |
| **Content format**      | Custom deterministic binary bundle (`ContentBundle`) with Zstd-compressed chunks and Merkle hashes                               | Dense `MemoryPack` `TileData[,]` `[07 §7.4]`                                              | Compact, content-addressed, patchable, integrity-checked, versioned.                                                 |
| **Content pipeline**    | `CryBits.Content.Compiler` + `Content.Service` gRPC + `Content.Workspace`                                                        | `ContentService` live dictionary replacement `[06 §5.8]`                                  | Validation, staging, revisions, rollback, audit.                                                                     |
| **Content tooling RPC** | gRPC + Protobuf (`Grpc.AspNetCore`, `Grpc.Net.Client`, `Grpc.Tools`)                                                             | Game packets used as editor RPC `[10 §8.1]`                                               | Tooling traffic is not gameplay traffic; streaming validation/upload and typed contracts are worth a separate stack. |
| **Persistence**         | EF Core 11 + Npgsql (PostgreSQL 17) for server; EF Core SQLite for offline                                                       | linq2db 6.5 + Microsoft.Data.Sqlite `[07 §2]`                                             | Migrations, concurrency tokens, JSONB, provider flexibility, testability.                                            |
| **Migrations**          | EF Core migrations per provider; startup advisory lock; explicit `migrate` command                                               | `TableOptions.CheckExistence` `[07 §5.2]`                                                 | Schema evolution is mandatory and auditable.                                                                         |
| **Rendering**           | MonoGame DesktopGL (latest stable) for the game viewport                                                                         | SFML 3 `[00 §1]`, `[08 §6.7]`                                                             | Mature 2D renderer, shaders, render targets, cross-platform, active MonoGame migration target.                       |
| **Editor canvas**       | Avalonia + SkiaSharp custom draw operations                                                                                      | SFML offscreen + CPU blit `[10 §6.3]`                                                     | GPU-accelerated, no readback, same UI process, no native window interop.                                             |
| **Game UI**             | Avalonia 12 with compiled bindings, `CommunityToolkit.Mvvm`                                                                      | Iguina 1.1.8 + `Iguina.Drivers.Sfml` `[09 §2]`                                            | One UI stack, real layout/text/accessibility/DPI, shared with editors.                                               |
| **Editor UI**           | Avalonia 12 + Dock.Avalonia + one property grid (`Nox.Avalonia.PropertyGrid`)                                                    | Avalonia + two property-grid packages + SFML `[10 §2]`                                    | One property system, no duplicate visual stacks.                                                                     |
| **Audio**               | MonoGame `SoundEffect`/`SoundEffectInstance` pools + `MediaPlayer`/`DynamicSoundEffectInstance`, behind `CryBits.Audio`          | SFML.Audio `[11 §5.2]`                                                                    | Same platform as rendering, no second native audio stack.                                                            |
| **Fonts**               | Avalonia native text for UI; baked bitmap/SDF atlases generated by `Content.Compiler` (SkiaSharp + HarfBuzzSharp) for world text | SFML `Font`/`Text`, Georgia TTF at runtime `[08 §6.7]`, `[11 §6.1]`                       | Deterministic assets, no runtime file dependency, proper shaping for localization.                                   |
| **Code generation**     | Roslyn 4.x incremental generators (`CryBits.CodeGen`)                                                                            | Handwritten tag registries, reflection dispatchers `[03 §6.1–6.3]`                        | Compile-time correctness, no startup ordering, no reflection.                                                        |
| **DI/hosting**          | `Microsoft.Extensions.Hosting`, `Microsoft.Extensions.DependencyInjection`, typed options                                        | Static `ServerContext`, `Globals.Config` `[06 §11]`                                       | Explicit composition, testability, environment-specific configuration.                                               |
| **Logging**             | `Microsoft.Extensions.Logging` + OpenTelemetry (OTLP) + console/file provider                                                    | ZLogger + static `ServerContext.LoggerFactory` `[06 §4.3]`                                | Structured logs correlated with traces; no static logger access.                                                     |
| **Password hashing**    | Argon2id (`Konscious.Security.Cryptography` or `Isopoh.Cryptography.Argon2`) with rehash-on-login                                | BCrypt.Net-Next `[07 §5.3]`                                                               | Stronger memory-hard hashing, explicit parameters, upgrade path.                                                     |
| **Compression**         | Zstd (`ZstdSharp.Port`) for content bundles; no per-snapshot compression                                                         | No compression `[07 §7.4]`                                                                | Content is the large payload; snapshots are small and latency-sensitive.                                             |
| **Testing**             | xUnit v3, FsCheck, Verify, Testcontainers, BenchmarkDotNet, Avalonia.Headless                                                    | No tests `[01 §11]`                                                                       | Unit, property-based, golden, integration, UI, and performance coverage.                                             |
| **Architecture tests**  | `NetArchTest.Rules` + custom Roslyn analyzer                                                                                     | None                                                                                      | Enforce the project DAG and forbid forbidden namespaces at build time.                                               |
| **Analyzers**           | `Microsoft.CodeAnalysis.NetAnalyzers`, `Meziantou.Analyzer`, `PublicApiAnalyzers`, `Roslynator`                                  | None `[01 §11]`                                                                           | Warnings as errors, API surface discipline, style consistency.                                                       |
| **CLI**                 | `Spectre.Console.Cli` for content/admin CLIs                                                                                     | `CommandLineParser` + static `ServerContext` `[06 §4.9]`                                  | Testable commands with dependency injection.                                                                         |
| **Build**               | `Directory.Build.props`, `Directory.Packages.props`, lock files, `RestoreLockedMode`, deterministic builds                       | `Build/` output collision, unlocked restore `[01 §4.4]`, `[01 §11]`                       | Reproducible, isolated, auditable builds.                                                                            |

### 3.1 What is explicitly kept

- C# and .NET as the implementation platform.
- MonoGame as the rendering/audio platform for the game client (the migration target already anticipated).
- Avalonia for the editors, promoted to the client UI as well.
- `Microsoft.Extensions.Hosting`/DI as the composition model.
- CommunityToolkit.Mvvm for UI view models.
- Dock.Avalonia for editor docking.
- The core ORPG domain scope: maps, chunks, movement, combat, vitals, AI, inventory, equipment, hotbar, shops, party, trade, chat, persistence, live/staged editors.

### 3.2 What is explicitly replaced or eliminated

- **MemoryPack** — replaced by generated binary contracts.
- **LiteNetLib** — replaced by QUIC (optional adapter retained behind `ITransport` for hostile networks).
- **linq2db + Microsoft.Data.Sqlite as the only store** — replaced by EF Core + PostgreSQL, with SQLite for offline.
- **SFML** — eliminated.
- **Iguina and Iguina.Drivers.Sfml** — eliminated.
- **`CryBits.Client.Framework`** — dissolved into `Content`, `Client.Runtime`, `UI`, `Rendering`, `Audio`, `Input`, and `Net`.
- **`CryBits.Client.Launcher` as a server-aware executable** — replaced by clean client/offline composition roots.
- **`Globals.Config`, `ServerContext`, static registries, static asset caches, static packet dispatcher** — eliminated.
- **`InternalsVisibleTo` between product assemblies** — eliminated.
- **The `Build/` shared output tree** — replaced by `artifacts/` per-project outputs.
- **`EntityRegistry`** — replaced by the ECS.
- **`DefinitionCatalog` mutable dictionaries** — replaced by immutable `ContentSnapshot`.

---

# 4. Target Solution Structure, Project Graph, and Folder Organization

## 4.1 Production project list

The solution is organized into seven layers. A project may reference only projects in its own layer or lower layers, as specified.

### Layer 0 — Foundation

| Project                  | Kind | Responsibility                                                                                                                                                                                              | Direct references |
| ------------------------ | ---- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------- |
| `CryBits.Core`           | lib  | Primitives: `EntityKey`, `EntityHandle`, `ContentId`, `AssetId`, tick/time types, integer world units, deterministic RNG, sparse-set primitives, bitsets, `Result<T>`, diagnostics, hashing, fixed strings. | none              |
| `CryBits.Content`        | lib  | Immutable content model: definitions, maps, chunks, tile attributes, asset references, game rules, catalogs, localization keys, validation contracts. No serialization library, no file I/O.                | `Core`            |
| `CryBits.Content.Format` | lib  | Versioned binary content bundle format, chunk codecs, section tables, Merkle hashes, generated readers/writers.                                                                                             | `Core`, `Content` |
| `CryBits.Protocol`       | lib  | Generated wire messages, message IDs, framing, handshake, schema hash, serializers, dispatch table. No `Content`, no `Simulation`.                                                                          | `Core`            |
| `CryBits.Net`            | lib  | `ITransport`, `ISessionChannel`, QUIC implementation, loopback implementation, connection metrics, backpressure primitives.                                                                                 | `Core`            |

### Layer 1 — Content tooling

| Project                             | Kind | Responsibility                                                                                                                     | Direct references                                                                                                          |
| ----------------------------------- | ---- | ---------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------- |
| `CryBits.Content.Compiler`          | lib  | Loads authored JSON, validates, compiles assets (atlases, font atlases), builds deterministic `ContentBundle`s, emits diagnostics. | `Core`, `Content`, `Content.Format`                                                                                        |
| `CryBits.Content.Workspace`         | lib  | Editable document graph, undo/redo, diff/patch, validation runner, publish candidate, conflict detection.                          | `Core`, `Content`, `Content.Format`, `Content.Compiler`                                                                    |
| `CryBits.Content.Store`             | lib  | Revision storage: filesystem/object-store bundles, PostgreSQL metadata, retention, integrity verification.                         | `Core`, `Content`, `Content.Format`                                                                                        |
| `CryBits.Content.Service.Contracts` | lib  | Protobuf/gRPC contracts for workspaces, validation, asset upload, publish, promote, watch.                                         | generated Protobuf only                                                                                                    |
| `CryBits.Content.Client`            | lib  | gRPC client, workspace sync, asset upload, revision watch.                                                                         | `Core`, `Content`, `Content.Workspace`, `Content.Service.Contracts`                                                        |
| `CryBits.Content.Service`           | exe  | gRPC content service: auth, workspaces, validation, revisions, publish/promote, store.                                             | `Core`, `Content`, `Content.Format`, `Content.Compiler`, `Content.Workspace`, `Content.Store`, `Content.Service.Contracts` |
| `CryBits.Content.Cli`               | exe  | Build/validate/publish content and assets from CI or a terminal.                                                                   | `Core`, `Content`, `Content.Compiler`, `Content.Format`, `Content.Store`                                                   |

### Layer 2 — Simulation

| Project                        | Kind | Responsibility                                                                                                                                                                   | Direct references                                                              |
| ------------------------------ | ---- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------ |
| `CryBits.Simulation.Contracts` | lib  | Commands, events, component schema descriptors, snapshot DTOs, social aggregate contracts, deterministic IDs. No ECS implementation.                                             | `Core`, `Content`                                                              |
| `CryBits.Simulation.Movement`  | lib  | Pure deterministic movement kernel: tile collision, sub-tile integration, path legality, speed budgets, warp rules. Shared by server and client prediction.                      | `Core`, `Content`, `Simulation.Contracts`                                      |
| `CryBits.Simulation`           | lib  | ECS, `ZoneState`, `WorldCoordinator`, systems, spatial index, scheduler, domain aggregates, snapshot extraction, determinism. No `Protocol`, `Net`, `Persistence`, or rendering. | `Core`, `Content`, `Simulation.Contracts`, `Simulation.Movement`               |
| `CryBits.Simulation.Harness`   | lib  | Headless world runner, scenario DSL, replay, state hashing, invariant checks, fakes.                                                                                             | `Core`, `Content`, `Simulation.Contracts`, `Simulation.Movement`, `Simulation` |

### Layer 3 — Persistence

| Project                                   | Kind | Responsibility                                                                                                                                                  | Direct references                |
| ----------------------------------------- | ---- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------- |
| `CryBits.Persistence`                     | lib  | Store interfaces, durable models (account, character snapshot, party, content revision, outbox), unit-of-work contracts, migration contracts. No EF Core types. | `Core`, `Content`                |
| `CryBits.Persistence.EntityFrameworkCore` | lib  | EF Core `DbContext`, mappings, migrations, PostgreSQL/SQLite providers, concurrency, transactional outbox, repositories.                                        | `Core`, `Content`, `Persistence` |

### Layer 4 — Server

| Project                      | Kind | Responsibility                                                                                                                                                       | Direct references                                                                                          |
| ---------------------------- | ---- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------- |
| `CryBits.Server`             | lib  | Server runtime: session actors, auth, character lifecycle, zone hosts, ingress, replication, interest management, content agent, persistence worker, admin services. | `Core`, `Content`, `Content.Store`, `Protocol`, `Net`, `Simulation.Contracts`, `Simulation`, `Persistence` |
| `CryBits.Server.Composition` | lib  | Builds the dedicated or embedded server graph from typed options; wires transport, store, content agent, persistence provider.                                       | all server-layer projects + `Persistence.EntityFrameworkCore`                                              |
| `CryBits.Server.Host`        | exe  | Dedicated server process: configuration, health/metrics, admin CLI, graceful shutdown.                                                                               | `Server.Composition`                                                                                       |

### Layer 5 — Client presentation and platform

| Project                      | Kind | Responsibility                                                                                                                                                | Direct references                                                                                                                                                |
| ---------------------------- | ---- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `CryBits.Presentation`       | lib  | Immutable view state: replica entity views, interpolation samples, camera, HUD state, draw-list contracts. No rendering API.                                  | `Core`, `Content`                                                                                                                                                |
| `CryBits.Client.Runtime`     | lib  | Connection/session state machine, replica world, snapshot decode, prediction/reconciliation, content cache, input command generation, audio/UI event streams. | `Core`, `Content`, `Content.Format`, `Protocol`, `Net`, `Simulation.Contracts`, `Simulation.Movement`, `Presentation`, `Audio`, `Input`                          |
| `CryBits.Rendering`          | lib  | Renderer-agnostic scene and draw-list construction, map scene caching, sprite/text batches, camera projection, layer ordering.                                | `Core`, `Content`, `Presentation`                                                                                                                                |
| `CryBits.Rendering.MonoGame` | lib  | MonoGame backend: texture upload, `SpriteBatch`, shaders, render targets, baked font atlas rendering.                                                         | `Core`, `Content`, `Presentation`, `Rendering`, MonoGame                                                                                                         |
| `CryBits.Rendering.Skia`     | lib  | SkiaSharp backend for editor canvases and previews.                                                                                                           | `Core`, `Content`, `Presentation`, `Rendering`, SkiaSharp                                                                                                        |
| `CryBits.Audio`              | lib  | Audio abstractions, sound banks, mixer categories, music state, event-to-sound routing.                                                                       | `Core`, `Content`                                                                                                                                                |
| `CryBits.Audio.MonoGame`     | lib  | MonoGame audio implementation.                                                                                                                                | `Core`, `Content`, `Audio`, MonoGame                                                                                                                             |
| `CryBits.Input`              | lib  | Action maps, input state, device abstractions, binding serialization.                                                                                         | `Core`                                                                                                                                                           |
| `CryBits.UI`                 | lib  | Avalonia shared UI: theming, HUD layout document, slot grid, item icon, tooltip, common controls. No game logic.                                              | `Core`, `Content`, Avalonia                                                                                                                                      |
| `CryBits.Client.UI`          | lib  | Game screens, menus, HUD composition, view models, chat, inventory/party/trade/shop views.                                                                    | `Core`, `Content`, `Client.Runtime`, `Presentation`, `UI`, Avalonia                                                                                              |
| `CryBits.Client.Composition` | lib  | Builds the online client graph from typed options.                                                                                                            | `Core`, `Content`, `Protocol`, `Net`, `Client.Runtime`, `Client.UI`, `UI`, `Presentation`, `Rendering`, `Rendering.MonoGame`, `Audio`, `Audio.MonoGame`, `Input` |
| `CryBits.Client.Host`        | exe  | Online client process: Avalonia app, MonoGame viewport, frame loop.                                                                                           | `Client.Composition`                                                                                                                                             |
| `CryBits.Offline.Host`       | exe  | Offline client process: identical client stack plus embedded `Server.Composition` over `LoopbackTransport`.                                                   | `Client.Composition`, `Server.Composition`                                                                                                                       |

### Layer 6 — Editors

| Project           | Kind | Responsibility                                                                                                                       | Direct references                                                                                                                                                   |
| ----------------- | ---- | ------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `CryBits.Editors` | exe  | Avalonia editor shell: maps, definitions, tilesets/assets, game rules, HUD layout, theme, localization, validation, publish/promote. | `Core`, `Content`, `Content.Format`, `Content.Workspace`, `Content.Client`, `Content.Compiler`, `UI`, `Rendering`, `Rendering.Skia`, `Simulation.Harness`, Avalonia |

### Layer 7 — Verification and tooling

| Project                      | Kind  | Responsibility                                                                                    |
| ---------------------------- | ----- | ------------------------------------------------------------------------------------------------- |
| `CryBits.Testing`            | lib   | Shared fakes, fixtures, deterministic transport decorators, content fixtures, state-hash helpers. |
| `CryBits.Tests.Unit`         | test  | ECS, movement, combat, inventory, content validation, protocol codecs.                            |
| `CryBits.Tests.Integration`  | test  | Server + loopback multi-client, persistence (Testcontainers PostgreSQL), content service.         |
| `CryBits.Tests.Determinism`  | test  | Replay hashes, scenario determinism across OSes, RNG stream isolation.                            |
| `CryBits.Tests.Architecture` | test  | Project DAG and forbidden-namespace rules.                                                        |
| `CryBits.Tests.Ui`           | test  | Avalonia.Headless UI, editor screenshots, HUD layout.                                             |
| `CryBits.Benchmarks`         | bench | ECS queries, snapshot encoding, map scene build, content compile, tick budget.                    |

## 4.2 Strict dependency DAG

```mermaid
graph TD
  Core[CryBits.Core]

  Content[CryBits.Content] --> Core
  ContentFormat[CryBits.Content.Format] --> Core
  ContentFormat --> Content
  ContentCompiler[CryBits.Content.Compiler] --> Core
  ContentCompiler --> Content
  ContentCompiler --> ContentFormat
  ContentWorkspace[CryBits.Content.Workspace] --> Core
  ContentWorkspace --> Content
  ContentWorkspace --> ContentFormat
  ContentWorkspace --> ContentCompiler
  ContentStore[CryBits.Content.Store] --> Core
  ContentStore --> Content
  ContentStore --> ContentFormat
  ContentServiceContracts[CryBits.Content.Service.Contracts]
  ContentClient[CryBits.Content.Client] --> Core
  ContentClient --> Content
  ContentClient --> ContentWorkspace
  ContentClient --> ContentServiceContracts
  ContentService[CryBits.Content.Service] --> Core
  ContentService --> Content
  ContentService --> ContentFormat
  ContentService --> ContentCompiler
  ContentService --> ContentWorkspace
  ContentService --> ContentStore
  ContentService --> ContentServiceContracts
  ContentCli[CryBits.Content.Cli] --> Core
  ContentCli --> Content
  ContentCli --> ContentFormat
  ContentCli --> ContentCompiler
  ContentCli --> ContentStore

  Protocol[CryBits.Protocol] --> Core
  Net[CryBits.Net] --> Core

  SimContracts[CryBits.Simulation.Contracts] --> Core
  SimContracts --> Content
  SimMovement[CryBits.Simulation.Movement] --> Core
  SimMovement --> Content
  SimMovement --> SimContracts
  Simulation[CryBits.Simulation] --> Core
  Simulation --> Content
  Simulation --> SimContracts
  Simulation --> SimMovement
  SimHarness[CryBits.Simulation.Harness] --> Core
  SimHarness --> Content
  SimHarness --> SimContracts
  SimHarness --> SimMovement
  SimHarness --> Simulation

  Persistence[CryBits.Persistence] --> Core
  Persistence --> Content
  PersistenceEF[CryBits.Persistence.EntityFrameworkCore] --> Core
  PersistenceEF --> Content
  PersistenceEF --> Persistence

  Server[CryBits.Server] --> Core
  Server --> Content
  Server --> ContentStore
  Server --> Protocol
  Server --> Net
  Server --> SimContracts
  Server --> Simulation
  Server --> Persistence
  ServerComposition[CryBits.Server.Composition] --> Core
  ServerComposition --> Content
  ServerComposition --> ContentStore
  ServerComposition --> Protocol
  ServerComposition --> Net
  ServerComposition --> Simulation
  ServerComposition --> Persistence
  ServerComposition --> PersistenceEF
  ServerComposition --> Server
  ServerHost[CryBits.Server.Host] --> ServerComposition

  Presentation[CryBits.Presentation] --> Core
  Presentation --> Content
  ClientRuntime[CryBits.Client.Runtime] --> Core
  ClientRuntime --> Content
  ClientRuntime --> ContentFormat
  ClientRuntime --> Protocol
  ClientRuntime --> Net
  ClientRuntime --> SimContracts
  ClientRuntime --> SimMovement
  ClientRuntime --> Presentation
  ClientRuntime --> Audio
  ClientRuntime --> Input
  Rendering[CryBits.Rendering] --> Core
  Rendering --> Content
  Rendering --> Presentation
  RenderingMonoGame[CryBits.Rendering.MonoGame] --> Core
  RenderingMonoGame --> Content
  RenderingMonoGame --> Presentation
  RenderingMonoGame --> Rendering
  RenderingSkia[CryBits.Rendering.Skia] --> Core
  RenderingSkia --> Content
  RenderingSkia --> Presentation
  RenderingSkia --> Rendering
  Audio[CryBits.Audio] --> Core
  Audio --> Content
  AudioMonoGame[CryBits.Audio.MonoGame] --> Core
  AudioMonoGame --> Content
  AudioMonoGame --> Audio
  Input[CryBits.Input] --> Core
  UI[CryBits.UI] --> Core
  UI --> Content
  ClientUI[CryBits.Client.UI] --> Core
  ClientUI --> Content
  ClientUI --> ClientRuntime
  ClientUI --> Presentation
  ClientUI --> UI
  ClientComposition[CryBits.Client.Composition] --> Core
  ClientComposition --> Content
  ClientComposition --> Protocol
  ClientComposition --> Net
  ClientComposition --> ClientRuntime
  ClientComposition --> ClientUI
  ClientComposition --> UI
  ClientComposition --> Presentation
  ClientComposition --> Rendering
  ClientComposition --> RenderingMonoGame
  ClientComposition --> Audio
  ClientComposition --> AudioMonoGame
  ClientComposition --> Input
  ClientHost[CryBits.Client.Host] --> ClientComposition
  OfflineHost[CryBits.Offline.Host] --> ClientComposition
  OfflineHost --> ServerComposition

  Editors[CryBits.Editors] --> Core
  Editors --> Content
  Editors --> ContentFormat
  Editors --> ContentWorkspace
  Editors --> ContentClient
  Editors --> ContentCompiler
  Editors --> UI
  Editors --> Rendering
  Editors --> RenderingSkia
  Editors --> SimHarness
```

### 4.3 Enforced rules

1. **No product project may reference a project above it in the layer list.** The only exceptions are composition roots (`Server.Composition`, `Client.Composition`, `Client.Host`, `Offline.Host`) which may reference the layers they compose.
2. **`CryBits.Content` has no serialization attributes, no file I/O, no JSON, no database, no logging.** It is a pure model.
3. **`CryBits.Simulation` has no dependency on `Protocol`, `Net`, `Persistence`, `Rendering`, `UI`, or `Content.Format`.** It receives `ContentSnapshot` objects and emits commands/events/snapshots.
4. **`CryBits.Client.Runtime` has no dependency on `CryBits.Simulation`**, only `Simulation.Contracts` and `Simulation.Movement`. It does not construct an ECS.
5. **`CryBits.Editors` has no dependency on `CryBits.Server`, `CryBits.Protocol`, `CryBits.Net`, `CryBits.Simulation`, or `CryBits.Persistence`.** It talks to `Content.Service` over gRPC and uses `Simulation.Harness` only for isolated previews.
6. **No `InternalsVisibleTo` between production assemblies.** Tests may use `InternalsVisibleTo`, generated centrally in test-only props.
7. **The dependency rules are executable tests** in `CryBits.Tests.Architecture`; a violating edge fails CI.

## 4.4 Build output and isolation

Replace `Build/` with a single `artifacts/` root, never shared between projects:

```text
artifacts/
├── bin/
│   └── <ProjectName>/<Configuration>/<TargetFramework>/
├── obj/
│   └── <ProjectName>/<Configuration>/<TargetFramework>/
├── publish/
│   ├── server/<rid>/
│   ├── client/<rid>/
│   ├── offline/<rid>/
│   └── editors/<rid>/
├── content/
│   ├── bundles/<contentRevision>.cbz
│   └── assets/<sha256>/
└── tests/
```

`Directory.Build.props` (target shape):

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest</AnalysisLevel>
    <EnableNETAnalyzers>true</EnableNETAnalyzers>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <Deterministic>true</Deterministic>
    <ContinuousIntegrationBuild Condition="'$(CI)' == 'true'">true</ContinuousIntegrationBuild>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
    <RestoreLockedMode Condition="'$(CI)' == 'true'">true</RestoreLockedMode>
    <BaseOutputPath>$(MSBuildThisFileDirectory)artifacts/bin/$(MSBuildProjectName)/</BaseOutputPath>
    <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)artifacts/obj/$(MSBuildProjectName)/</BaseIntermediateOutputPath>
    <AppendTargetFrameworkToOutputPath>true</AppendTargetFrameworkToOutputPath>
    <AppendRuntimeIdentifierToOutputPath>true</AppendRuntimeIdentifierToOutputPath>
    <IsPackable>false</IsPackable>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
  </PropertyGroup>
</Project>
```

Rules:

- No project sets `OutputPath` to another project’s folder.
- No library project produces an apphost.
- Each executable publishes its own closure; the editor publication contains no server, no client runtime, no SQLite unless the content service client needs it.
- Content and assets are not copied by MSBuild into assembly folders; they are addressed by `ContentId`/`AssetId` and loaded from a content store or cache.
- `Directory.Packages.props` owns all versions; `packages.lock.json` files are committed and CI uses locked mode.
- The solution is `CryBits.slnx` with folders `src/`, `tests/`, `tools/`, `content/`, `assets/`, `docs/`.
- The SDK is pinned in `global.json` to a **GA** .NET 11 SDK, not an RC.

## 4.5 Internal folder and namespace hierarchy

Namespace convention: `CryBits.<ProjectOrArea>.<Feature>`. Folder names mirror namespaces. The following is the complete top-level structure for each production project.

### `CryBits.Core`

```text
Core/
├── Ids/                 CryBits.Core.Ids
├── Math/                CryBits.Core.Math
├── Time/                CryBits.Core.Time
├── Collections/         CryBits.Core.Collections
├── Determinism/         CryBits.Core.Determinism
├── Results/             CryBits.Core.Results
└── Diagnostics/         CryBits.Core.Diagnostics
```

### `CryBits.Content`

```text
Content/
├── Definitions/         CryBits.Content.Definitions
├── Maps/                CryBits.Content.Maps
├── Assets/              CryBits.Content.Assets
├── Rules/               CryBits.Content.Rules
├── Catalogs/            CryBits.Content.Catalogs
├── Validation/          CryBits.Content.Validation
└── Localization/        CryBits.Content.Localization
```

### `CryBits.Content.Format`

```text
Format/
├── Bundles/             CryBits.Content.Format.Bundles
├── Chunks/              CryBits.Content.Format.Chunks
├── Serialization/       CryBits.Content.Format.Serialization
├── Hashing/             CryBits.Content.Format.Hashing
└── Versioning/          CryBits.Content.Format.Versioning
```

### `CryBits.Content.Compiler`

```text
Compiler/
├── Authoring/           CryBits.Content.Compiler.Authoring
├── Assets/              CryBits.Content.Compiler.Assets
├── Maps/                CryBits.Content.Compiler.Maps
├── Validation/          CryBits.Content.Compiler.Validation
├── Bundles/             CryBits.Content.Compiler.Bundles
└── Diagnostics/         CryBits.Content.Compiler.Diagnostics
```

### `CryBits.Content.Workspace`

```text
Workspace/
├── Documents/           CryBits.Content.Workspace.Documents
├── Editing/             CryBits.Content.Workspace.Editing
├── Diffs/               CryBits.Content.Workspace.Diffs
├── Validation/          CryBits.Content.Workspace.Validation
└── Publishing/          CryBits.Content.Workspace.Publishing
```

### `CryBits.Content.Store`

```text
Store/
├── Abstractions/        CryBits.Content.Store.Abstractions
├── FileSystem/          CryBits.Content.Store.FileSystem
├── Postgres/            CryBits.Content.Store.Postgres
└── Integrity/           CryBits.Content.Store.Integrity
```

### `CryBits.Protocol`

```text
Protocol/
├── Messages/            CryBits.Protocol.Messages
├── Framing/             CryBits.Protocol.Framing
├── Handshake/           CryBits.Protocol.Handshake
├── Serialization/       CryBits.Protocol.Serialization
├── Dispatch/            CryBits.Protocol.Dispatch
├── Versioning/          CryBits.Protocol.Versioning
└── Errors/              CryBits.Protocol.Errors
```

### `CryBits.Net`

```text
Net/
├── Abstractions/        CryBits.Net.Abstractions
├── Quic/                CryBits.Net.Quic
├── Loopback/            CryBits.Net.Loopback
├── Channels/            CryBits.Net.Channels
└── Diagnostics/         CryBits.Net.Diagnostics
```

### `CryBits.Simulation.Contracts`

```text
Simulation.Contracts/
├── Commands/            CryBits.Simulation.Contracts.Commands
├── Events/              CryBits.Simulation.Contracts.Events
├── Components/          CryBits.Simulation.Contracts.Components
├── Snapshots/           CryBits.Simulation.Contracts.Snapshots
└── Social/              CryBits.Simulation.Contracts.Social
```

### `CryBits.Simulation.Movement`

```text
Simulation.Movement/
├── Collision/           CryBits.Simulation.Movement.Collision
├── Paths/               CryBits.Simulation.Movement.Paths
└── Steps/               CryBits.Simulation.Movement.Steps
```

### `CryBits.Simulation`

```text
Simulation/
├── Ecs/                 CryBits.Simulation.Ecs
├── World/               CryBits.Simulation.World
├── Zones/               CryBits.Simulation.Zones
├── Scheduling/          CryBits.Simulation.Scheduling
├── Systems/             CryBits.Simulation.Systems
│   ├── Movement/        CryBits.Simulation.Systems.Movement
│   ├── Combat/          CryBits.Simulation.Systems.Combat
│   ├── Inventory/       CryBits.Simulation.Systems.Inventory
│   ├── Social/          CryBits.Simulation.Systems.Social
│   ├── Ai/              CryBits.Simulation.Systems.Ai
│   ├── Spawning/        CryBits.Simulation.Systems.Spawning
│   ├── Progression/     CryBits.Simulation.Systems.Progression
│   ├── Shops/           CryBits.Simulation.Systems.Shops
│   └── Chat/            CryBits.Simulation.Systems.Chat
├── Domain/              CryBits.Simulation.Domain
├── Snapshots/           CryBits.Simulation.Snapshots
├── Determinism/         CryBits.Simulation.Determinism
└── Content/             CryBits.Simulation.Content
```

### `CryBits.Simulation.Harness`

```text
Harness/
├── Scenarios/           CryBits.Simulation.Harness.Scenarios
├── Replay/              CryBits.Simulation.Harness.Replay
├── Invariants/          CryBits.Simulation.Harness.Invariants
└── Fakes/               CryBits.Simulation.Harness.Fakes
```

### `CryBits.Persistence`

```text
Persistence/
├── Models/              CryBits.Persistence.Models
├── Repositories/        CryBits.Persistence.Repositories
├── Outbox/              CryBits.Persistence.Outbox
├── Transactions/        CryBits.Persistence.Transactions
├── Migrations/          CryBits.Persistence.Migrations
└── Options/             CryBits.Persistence.Options
```

### `CryBits.Persistence.EntityFrameworkCore`

```text
EntityFrameworkCore/
├── Context/             CryBits.Persistence.EntityFrameworkCore.Context
├── Configurations/      CryBits.Persistence.EntityFrameworkCore.Configurations
├── Migrations/          CryBits.Persistence.EntityFrameworkCore.Migrations
├── Providers/           CryBits.Persistence.EntityFrameworkCore.Providers
└── Repositories/        CryBits.Persistence.EntityFrameworkCore.Repositories
```

### `CryBits.Server`

```text
Server/
├── Sessions/            CryBits.Server.Sessions
├── Auth/                CryBits.Server.Auth
├── Characters/          CryBits.Server.Characters
├── Zones/               CryBits.Server.Zones
├── Ingress/             CryBits.Server.Ingress
├── Replication/         CryBits.Server.Replication
├── Interest/            CryBits.Server.Interest
├── Persistence/         CryBits.Server.Persistence
├── Content/             CryBits.Server.Content
├── Admin/               CryBits.Server.Admin
└── Observability/       CryBits.Server.Observability
```

### `CryBits.Server.Composition`

```text
Server.Composition/
├── Options/             CryBits.Server.Composition.Options
├── Modules/             CryBits.Server.Composition.Modules
└── Builders/            CryBits.Server.Composition.Builders
```

### `CryBits.Server.Host`

```text
Server.Host/
├── Commands/            CryBits.Server.Host.Commands
└── Configuration/       CryBits.Server.Host.Configuration
```

### `CryBits.Presentation`

```text
Presentation/
├── Views/               CryBits.Presentation.Views
├── Interpolation/       CryBits.Presentation.Interpolation
├── Camera/              CryBits.Presentation.Camera
└── Hud/                 CryBits.Presentation.Hud
```

### `CryBits.Client.Runtime`

```text
Client.Runtime/
├── Connection/          CryBits.Client.Runtime.Connection
├── Replication/         CryBits.Client.Runtime.Replication
├── Prediction/          CryBits.Client.Runtime.Prediction
├── Content/             CryBits.Client.Runtime.Content
├── Input/               CryBits.Client.Runtime.Input
├── Presentation/        CryBits.Client.Runtime.Presentation
├── Audio/               CryBits.Client.Runtime.Audio
└── Diagnostics/         CryBits.Client.Runtime.Diagnostics
```

### `CryBits.Rendering`

```text
Rendering/
├── DrawLists/           CryBits.Rendering.DrawLists
├── Scenes/              CryBits.Rendering.Scenes
├── Sprites/             CryBits.Rendering.Sprites
├── Text/                CryBits.Rendering.Text
└── Map/                 CryBits.Rendering.Map
```

### `CryBits.Rendering.MonoGame`

```text
Rendering.MonoGame/
├── Graphics/            CryBits.Rendering.MonoGame.Graphics
├── Text/                CryBits.Rendering.MonoGame.Text
└── Viewport/            CryBits.Rendering.MonoGame.Viewport
```

### `CryBits.Rendering.Skia`

```text
Rendering.Skia/
├── Canvas/              CryBits.Rendering.Skia.Canvas
├── Map/                 CryBits.Rendering.Skia.Map
└── Text/                CryBits.Rendering.Skia.Text
```

### `CryBits.Audio`

```text
Audio/
├── Mixing/              CryBits.Audio.Mixing
├── Banks/               CryBits.Audio.Banks
└── Music/               CryBits.Audio.Music
```

### `CryBits.Audio.MonoGame`

```text
Audio.MonoGame/          CryBits.Audio.MonoGame
```

### `CryBits.Input`

```text
Input/
├── Actions/             CryBits.Input.Actions
├── Devices/             CryBits.Input.Devices
└── Bindings/            CryBits.Input.Bindings
```

### `CryBits.UI`

```text
UI/
├── Controls/            CryBits.UI.Controls
├── Theming/             CryBits.UI.Theming
├── Hud/                 CryBits.UI.Hud
├── Documents/           CryBits.UI.Documents
└── Converters/          CryBits.UI.Converters
```

### `CryBits.Client.UI`

```text
Client.UI/
├── Screens/             CryBits.Client.UI.Screens
│   ├── Menu/            CryBits.Client.UI.Screens.Menu
│   └── Game/            CryBits.Client.UI.Screens.Game
├── ViewModels/          CryBits.Client.UI.ViewModels
├── Views/               CryBits.Client.UI.Views
└── Hud/                 CryBits.Client.UI.Hud
```

### `CryBits.Client.Composition`

```text
Client.Composition/
├── Options/             CryBits.Client.Composition.Options
├── Modules/             CryBits.Client.Composition.Modules
└── Builders/            CryBits.Client.Composition.Builders
```

### `CryBits.Editors`

```text
Editors/
├── Shell/               CryBits.Editors.Shell
├── Modules/
│   ├── Maps/            CryBits.Editors.Modules.Maps
│   ├── Definitions/     CryBits.Editors.Modules.Definitions
│   ├── Tilesets/        CryBits.Editors.Modules.Tilesets
│   ├── UiLayout/        CryBits.Editors.Modules.UiLayout
│   ├── Theme/           CryBits.Editors.Modules.Theme
│   ├── Validation/      CryBits.Editors.Modules.Validation
│   └── Publish/         CryBits.Editors.Modules.Publish
├── Rendering/           CryBits.Editors.Rendering
├── Services/            CryBits.Editors.Services
└── ViewModels/          CryBits.Editors.ViewModels
```

---

# 5. Deep-Dive Subsystem Designs

## 5.1 Foundations, Content Definitions, and Asset Pipeline

### 5.1.1 Type and identity model

All persistent content identities are explicit, typed, and stable:

```csharp
public readonly record struct ContentId<T>(Guid Value);
public readonly record struct AssetId(Guid Value);
public readonly record struct LocalizationKey(string Value);
```

- `ContentId<T>` is a phantom-typed identifier: `ContentId<ItemDefinition>` cannot be passed where `ContentId<MapDefinition>` is expected.
- IDs are UUIDv7 generated at creation, never derived from names or file paths.
- Absence is `Optional<ContentId<T>>` or `null` for optional references, never `Guid.Empty`.
- Assets have a stable `AssetId` plus a `ContentHash` (SHA-256) used for integrity and deduplication.
- No `short Texture` indices, no `Item.Texture` index, no `TileData.Texture` index, no `FogConfig.Texture` index. Those are replaced by `AssetId`/`SpriteId` references.

Example definition:

```csharp
public sealed record ItemDefinition : Definition<ItemDefinition>
{
    public required LocalizationKey Name { get; init; }
    public required AssetId Icon { get; init; }
    public ItemKind Kind { get; init; }
    public bool Stackable { get; init; }
    public int MaxStack { get; init; } = 1;
    public EquipmentSlot? EquipSlot { get; init; }
    public ContentId<ClassDefinition>? RequiredClass { get; init; }
    public ImmutableArray<AttributeModifier> Modifiers { get; init; } = [];
    public ImmutableArray<PotionEffect> PotionEffects { get; init; } = [];
}
```

Rules:

- Definitions are immutable `sealed record` types with `init` properties and `ImmutableArray<T>` collections.
- No serialization attributes, no `[JsonIgnore]`, no `[MemoryPackable]`, no database attributes.
- Every definition has a stable `ContentId<T>`, a display name localization key, and a schema version.
- References are typed IDs, never raw `Guid` or strings.
- Content is validated at load; invalid content cannot become a `ContentSnapshot`.

### 5.1.2 Content categories

| Category     | Examples                                                                                     | Notes                                                  |
| ------------ | -------------------------------------------------------------------------------------------- | ------------------------------------------------------ |
| Definitions  | Classes, items, NPCs, shops, tilesets                                                        | Immutable templates.                                   |
| Maps         | Map metadata, chunks, tile layers, tile attributes, spawn points, NPC placements, warp graph | Chunked and content-hashed.                            |
| Game rules   | Combat, vitals, regeneration, XP, loot, party XP, shop rules                                 | Immutable tunables and formula parameters.             |
| Assets       | Textures, sprite sheets, animations, fonts, audio banks, UI atlases                          | Stable `AssetId` + content hash.                       |
| Localization | Strings keyed by `LocalizationKey`                                                           | Per-locale tables; missing keys are validation errors. |
| UI documents | HUD layout, theme tokens, shared UI definitions                                              | Typed documents, versioned with content.               |

### 5.1.3 Map model

A map is not a dense `TileData[,]` per 32×32 chunk with a 19-byte-per-tile MemoryPack blob. It is a structured, layered, content-addressed document:

```text
MapDefinition
├── MapId, ZoneId, Bounds, DisplayNameKey
├── Environment (music AssetId, ambient light, weather profile, fog profile)
├── ChunkIndex: ChunkCoord -> ChunkHash
├── SpawnPoints, NpcPlacements, WarpEdges
└── Revision / ContentHash

MapChunk
├── Coord, Revision, ContentHash
├── GroundLayer: TileLayer
├── FringeLayer: TileLayer
├── CollisionMask: bitset
├── TileAttributes: sparse table keyed by local tile index
└── Overrides: weather/fog/lighting (optional)
```

`TileLayer` is structure-of-arrays:

```csharp
public readonly struct TileLayer
{
    public readonly ushort[] AssetIndex;   // dense array index into the map's asset palette
    public readonly byte[] SourceX;
    public readonly byte[] SourceY;
    public readonly TileFlags[] Flags;     // autotile, flip, rotation, layer, etc.
}
```

- Empty chunks are absent, not dense arrays of zeros.
- Tile attributes are sparse; only authored tiles carry payloads.
- The compiler may choose RLE or zstd; the runtime always sees decoded SoA arrays.
- Chunk coordinates are the only spatial key; `MapChunk.X/Y` duplication is removed.
- The disk format and the wire/content format use the same schema generation, but the runtime content model is immutable and independent.

### 5.1.4 Content bundle format

```text
ContentBundle (.cbz)
├── Header
│   ├── Magic, FormatVersion, SchemaHash
│   ├── ContentRevision (UUIDv7)
│   ├── CreatedAt, ParentRevision
│   └── Flags
├── AssetManifest
│   ├── AssetId, Kind, ContentHash, Dimensions, Pivot, AtlasPage
│   └── Audio/Animation metadata
├── DefinitionTables
│   ├── Classes, Items, Npcs, Shops, Tilesets
│   └── Each table: schema version, count, sorted by ContentId
├── Maps
│   ├── Map metadata table
│   ├── Chunk index (coord, hash, offset, compressed size)
│   └── Compressed chunk payloads
├── GameRules
├── Localization
├── UiDocuments
└── Integrity
    ├── Section hashes
    └── Merkle root
```

Properties:

- Deterministic: compiling the same source twice produces byte-identical bundles.
- Content-addressed: every asset and chunk has a hash; clients fetch only missing pieces.
- Versioned: `FormatVersion` and `SchemaHash`; the runtime rejects incompatible bundles with a structured error.
- Immutable: a bundle is never modified after publication; a new revision is a new bundle.
- Auditable: parent revision, author, validation report, and promotion history live in the content service database.

### 5.1.5 Validation

Validation runs in the editor continuously and in the compiler as a gate. It is not a set of ad-hoc checks in UI code.

| Validation class | Examples                                                                                                                                                                  |
| ---------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Schema           | Required fields, types, ranges, enum values, string lengths.                                                                                                              |
| Identity         | Unique IDs, no duplicate names where names are unique, no orphaned IDs.                                                                                                   |
| Reference        | Every `ContentId<T>` resolves; every `AssetId` exists; every warp target map/tile is valid; every shop currency is an item; every NPC drop item exists.                   |
| Spatial          | Spawn points are inside bounds and on walkable tiles; warp destinations are walkable; NPC placements are valid; chunk coordinates are unique.                             |
| Gameplay         | Class starting items fit equipment/inventory; item requirements are satisfiable; shop prices are non-negative; loot chances are in range; party size limits are positive. |
| Asset            | Texture dimensions/pivots are valid; atlas pages fit budgets; font atlases contain required glyphs; audio formats are supported.                                          |
| Localization     | Every user-visible key exists in every shipped locale; no untranslated placeholders.                                                                                      |
| Performance      | Chunk count, atlas size, entity placement count, and snapshot-relevant component sizes are within budgets.                                                                |
| Compatibility    | Removing or retyping a published definition is flagged; breaking changes require a major content schema or a deprecation period.                                          |

Diagnostics carry severity (`Error`, `Warning`, `Info`), a stable code, a source location, and a suggested fix. Publishing is blocked by any error.

### 5.1.6 Runtime content snapshots

The server, client, and editors all consume a `ContentSnapshot`:

```csharp
public sealed class ContentSnapshot
{
    public ContentRevision Revision { get; }
    public ContentSchemaVersion SchemaVersion { get; }
    public DefinitionCatalog Definitions { get; }
    public MapCatalog Maps { get; }
    public AssetCatalog Assets { get; }
    public GameRules Rules { get; }
    public LocalizationCatalog Localization { get; }
}
```

- Immutable; no setters, no mutable dictionaries exposed.
- Lookup by `ContentId<T>` is O(1); iteration is sorted by ID for determinism.
- A zone captures the snapshot reference at tick start. A content swap between ticks is atomic; no system sees a half-old/half-new catalog.
- The server keeps the previous snapshot alive until all zones have completed their current tick and all in-flight snapshots/events reference it.

### 5.1.7 Asset pipeline

```text
assets/ (source)
  textures/**.png
  audio/**.wav|.ogg
  fonts/**.ttf
  ui/**.png
        │
        ▼
Content.Compiler.Assets
  ├── import & validate
  ├── deterministic atlas packing (stable ordering, no timestamps)
  ├── font atlas generation (HarfBuzz shaping + Skia rasterization)
  ├── audio bank normalization (PCM WAV for SFX, OGG for music)
  ├── metadata generation (rects, pivots, animations, glyphs, kerning)
  └── content-addressed output
        │
        ▼
ContentBundle asset manifest + AtlasPage/AssetData sections
```

- No runtime path loading, no `1.png..N.png` contiguous list convention, no "stop at first gap" behavior `[11 §6.1]`.
- No process-global `Textures` static; the client gets an `AssetCatalog` scoped to the active content revision.
- Atlases are content-hashed and cached; switching revisions only loads changed pages.
- UI text uses Avalonia’s native text stack; world-space text uses baked atlases so it does not depend on a runtime TTF file.

---

## 5.2 Simulation Core and ECS Architecture

### 5.2.1 World topology

```text
WorldRuntime
├── WorldSeed
├── Tick (global, monotonic)
├── ContentSnapshot
├── WorldCoordinator
│   ├── PartyRegistry
│   ├── TradeRegistry
│   ├── SessionPresence
│   └── CrossZoneCommandQueue
└── ZoneHost[]
    ├── ZoneId, ZoneDefinition, ContentSnapshot
    ├── ZoneState
    │   ├── EntityTable
    │   ├── ComponentColumns
    │   ├── SpatialIndex
    │   ├── ChangeSet
    │   ├── ReplicationJournal
    │   └── DeterministicRandom streams
    ├── SystemGraph
    └── Tick(tick, commands)
```

- A **zone** is the unit of simulation parallelism, spatial indexing, and AOI. Default: one map per zone. Adjacent maps may be grouped into one zone to avoid handoffs.
- A **player** is in exactly one zone. Zone transfer is an explicit handoff, not an implicit `Position.MapId` mutation.
- The **`WorldCoordinator`** owns cross-zone domain state (party, trade, presence) and runs a deterministic global phase between zone simulation and replication.

### 5.2.2 Entity identity

```csharp
public readonly record struct EntityKey(Guid Value);          // UUIDv7, stable
public readonly record struct EntityHandle(uint Index, uint Generation)
{
    public static readonly EntityHandle None = new(uint.MaxValue, 0);
    public bool IsNone => Index == uint.MaxValue;
}
public readonly record struct WireEntityId(uint Value);      // session-scoped alias
```

| Identity       | Scope           | Used for                                                                                                                                            |
| -------------- | --------------- | --------------------------------------------------------------------------------------------------------------------------------------------------- |
| `EntityKey`    | Global, durable | Persistence, cross-zone references, party/trade members, audit, stable client identity if needed.                                                   |
| `EntityHandle` | Zone, process   | ECS storage, queries, systems, spatial index. Contains generation; stale handles fail `IsAlive`.                                                    |
| `WireEntityId` | Session         | Replication and client commands. Server maps alias ↔ handle; client never sees server handles or keys unless explicitly included in a spawn record. |

Rules:

- `EntityHandle.None` is explicit; no `default` sentinel.
- Generation increments on slot reuse; a stale handle can never alias a new entity.
- `EntityKey` is assigned at entity creation (UUIDv7). It is stable across zone handoff and persistence.
- `WireEntityId` is assigned by the session’s alias table on first visibility, never reused within a session, and released on despawn/session end.
- Client commands that target an entity use `WireEntityId`; the server validates that the alias belongs to that session and that the entity is visible/eligible. This prevents forged target IDs.

### 5.2.3 Component model

Components are immutable structs generated from a shared schema:

```csharp
[Component(Id = 4, Schema = "vitals")]
public readonly partial struct Vitals
{
    public readonly int Hp;
    public readonly int Mp;
    public readonly int MaxHp;
    public readonly int MaxMp;
}
```

Rules:

- `readonly struct`, no managed references, no `List<T>`, no `string` in hot components.
- Variable-size data uses bounded inline buffers:
  - `InventoryState` uses `[InlineArray(30)]` of `ItemStack`.
  - `PathFollow` uses `[InlineArray(64)]` of `Direction` plus a length.
  - Player names use `FixedString64` or a `DisplayNameId`; no `string` references.
- Item definitions are referenced by `ContentId<ItemDefinition>`, not by `Guid` or object references.
- No serialization attributes on components; the generator emits schema metadata, wire serializers, and snapshot serializers from the `[Component]` declaration.
- Components are never mutated through a retrieved reference. Writes go through a scoped writer:

```csharp
using var writer = world.Write<Vitals>(handle);
writer.Value = new Vitals(newHp, mp, maxHp, maxMp);
// Dispose marks the component dirty and increments its revision.
```

For multi-field updates:

```csharp
using var writer = world.Write<InventoryState>(handle);
writer.Value.Slots[slot] = new ItemStack(itemId, amount);
```

- The writer is a `ref struct`; it cannot escape the scope. The component column is internal. There is no public `EntityRegistry` equivalent.
- Reads return `ref readonly T` or `in T`; no mutable references.

### 5.2.4 Storage layout

```text
EntityTable
  slot[0..N)
    ├── Generation : uint
    ├── Key        : EntityKey
    ├── Signature  : Bitset (component IDs)
    ├── Flags      : Alive | PendingDestroy | ...
    └── Zone       : ZoneId

ComponentColumn<T>
  sparse[entityIndex] -> denseIndex
  denseValues[denseIndex] : T
  denseOwners[denseIndex] : EntityHandle
  denseRevision[denseIndex] : ulong
  denseDirtyMask[denseIndex] : ulong (optional field mask)

SpatialIndex
  ChunkBuckets[ChunkCoord] -> sorted EntityHandle[]
  TileOccupancy[mapId][tileIndex] -> EntityHandle? (collidable)
```

- Storage is **sparse-set**, not archetype-chunked. For a 2D ORPG with tens of thousands of entities, sparse-set columns are cache-friendly enough, simpler to evolve, and avoid structural-move complexity.
- Query iteration is **ascending entity index** over the active entity table, checking signatures. This guarantees deterministic order independent of insertion/removal history.
- Structural changes do not move component data between archetypes; they set/clear signature bits and add/remove column entries.
- `EntityArchetype` descriptors exist for spawn validation and required-component sets, not for storage.

Query API:

```csharp
foreach (var handle in world.Query<Position, Vitals>())
{
    ref readonly var position = ref world.Read<Position>(handle);
    ref readonly var vitals = ref world.Read<Vitals>(handle);
}
```

Queries never expose mutable component refs. A system that writes uses `world.Write<T>`.

### 5.2.5 Change tracking and dirty semantics

There is exactly one notion of change:

- Every `Write<T>` increments a global `ulong Revision` and stores it in the column’s `denseRevision`.
- Every write sets the entity’s dirty flag in the tick’s `ChangeSet` and records the component ID in the entity’s changed mask.
- Every structural change (`Add`, `Remove`, `Destroy`) updates the signature and records a structural change.
- The `ChangeSet` is the only input to replication and presentation invalidation.
- The `ReplicationJournal` appends a `ReplicationFrame` per tick containing changed entities/components and structural events.
- There is no unconditional `Dirty.Mark` separate from `Changed`. A no-op write still increments revision; systems should avoid no-op writes, and the encoder can coalesce.

This removes the current split between “dirty” and “changed” `[04 §11]` and the array/list reference-equality trap `[04 §5.1]`.

### 5.2.6 Spatial index

- One `ZoneSpatialIndex` per zone. No global grid across maps.
- Chunk buckets contain sorted `EntityHandle[]` (or a small sorted set) for deterministic iteration.
- `TileOccupancy` is a per-map bitset/dictionary for collidable entities, updated only by `MovementSystem` and spawn/despawn systems.
- Static collision comes from the content `CollisionMask`; dynamic occupancy is separate.
- Queries:
  - `QueryChunk(ChunkCoord)`
  - `QueryAabb(TileRect)`
  - `QueryRadius(TileCenter, radiusTiles)`
  - `FindBlockingEntity(tile)`
- The pathfinder uses static collision plus an optional dynamic occupancy snapshot; it never produces a path the mover will reject due to a known collider.
- The spatial index is an explicit system-owned structure, not a constructor subscription. A debug invariant checks that every `Position` entity appears in the correct chunk and that every collidable entity is in `TileOccupancy`.

### 5.2.7 Deterministic scheduling

Systems declare their contract:

```csharp
[System(
    Phase = SystemPhase.Simulation,
    Reads = [typeof(Position), typeof(Vitals)],
    Writes = [typeof(Vitals)],
    After = [typeof(MovementSystem)],
    Before = [typeof(DeathSystem)],
    TickRate = TickRate.EveryTick)]
public sealed class CombatSystem : ISystem { ... }
```

The `SystemGraph` builder:

1. Collects all systems for the zone/server/client-preview mode.
2. Validates that every read/write type is a declared component or a known read model.
3. Builds a DAG from `After`/`Before` constraints.
4. Detects cycles and ambiguous orderings.
5. Validates that two systems writing the same component have an explicit ordering constraint.
6. Produces a flat, deterministic execution plan per phase.

Phases:

| Phase            | Purpose                                                                                              | Example systems                                                                                                                               |
| ---------------- | ---------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------- |
| `Ingress`        | Convert validated session commands into simulation commands; apply rate limits and ownership checks. | `SessionCommandIngress`                                                                                                                       |
| `PreSimulation`  | AI decisions, path planning, timers that produce commands.                                           | `NpcBrainSystem`, `PathFollowSystem`                                                                                                          |
| `Simulation`     | Core deterministic state transitions.                                                                | `MovementSystem`, `CombatSystem`, `VitalsRegenSystem`, `EquipmentSystem`, `InventorySystem`, `HotbarSystem`, `ShopSystem`, `GroundItemSystem` |
| `PostSimulation` | React to this tick’s facts, resolve lifecycle.                                                       | `AggroSystem`, `LevelingSystem`, `DeathSystem`, `NpcRespawnSystem`, `ChatSystem`                                                              |
| `GlobalDomain`   | Cross-zone aggregates and atomic multi-entity operations.                                            | `PartySystem`, `TradeSystem`, `ZoneHandoffSystem`                                                                                             |
| `Replication`    | Build change frames and per-observer snapshots.                                                      | `SnapshotBuilder`                                                                                                                             |
| `Persistence`    | Extract immutable character snapshots and enqueue.                                                   | `CharacterSnapshotSystem`                                                                                                                     |

Semantics:

- Commands are ordered by `(SessionId, Sequence)` for client commands; system-generated commands are appended in system execution order.
- Events emitted in a phase are visible to systems in the **next phase**. Same-phase visibility is only allowed if a system explicitly declares `ConsumesEventsOf` the producer; the graph validates it.
- No hidden `_lastTick` fields. `TickRate.EveryN(n)` is scheduler metadata; systems receive `in TickContext` with the tick number and delta.
- No system may mutate the world outside its declared write set. Debug builds assert; the graph also rejects undeclared writes at startup.
- Zones execute sequentially on a worker; multiple zones may execute in parallel. Within a zone, execution is single-threaded and deterministic.

### 5.2.8 Command and event buffers

```csharp
public readonly record struct MoveCommand(EntityHandle Entity, Direction Direction, MovementMode Mode, uint Sequence);
public readonly record struct AttackCommand(EntityHandle Entity, EntityHandle? Target, uint Sequence);
public readonly record struct UseItemCommand(EntityHandle Entity, int Slot, uint Sequence);

public readonly record struct EntityMovedEvent(EntityHandle Entity, TilePosition From, TilePosition To, Tick Tick);
public readonly record struct DamageDealtEvent(EntityHandle Attacker, EntityHandle Victim, int Amount, Tick Tick);
public readonly record struct ItemTransferredEvent(EntityHandle From, EntityHandle To, ContentId<ItemDefinition> Item, int Amount, Tick Tick);
```

- Commands are requests; they may be rejected. Rejections produce `CommandRejectedEvent` with a reason code for the client.
- Events are facts; they are immutable and ordered.
- Commands are stored in typed buffers, not `Action<World>` closures. No allocation per command.
- Structural changes are commands (`SpawnEntityCommand`, `DestroyEntityCommand`, `AddComponentCommand`, `RemoveComponentCommand`) applied at phase boundaries via a `StructuralCommandBuffer`.
- There is no public `CommandBuffer.Flush()` that can be forgotten; the scheduler owns flush points.

### 5.2.9 Domain aggregates

#### Party

```text
PartyRegistry
  Party
    PartyId, LeaderKey, MemberKeys[], InviteKeys[], CreatedTick
```

- Party membership is a first-class domain aggregate, not a Host dictionary.
- Mutations go through `PartyCommands` in `GlobalDomain`.
- Player entities do not need a `PartyMembership` component for simulation; the registry is the source of truth. A `SocialSnapshot` is replicated reliably to clients (roster, leader, member entity keys/aliases).
- XP splitting reads `PartyRegistry` directly in `LevelingSystem` via `IPartyQuery`. No `XpShareComponent`, no recursive `XpShareIntent`.
- Party membership is persisted in `parties`/`party_members`; on login, a character is restored to its party if the party still exists. If the leader has been offline beyond a configurable grace period, the party is dissolved at a deterministic maintenance tick.
- Cross-zone parties work because membership is keyed by `EntityKey`, not zone-local `EntityHandle`.

#### Trade

```text
TradeRegistry
  TradeSession
    TradeId, ParticipantA, ParticipantB
    OfferA[], OfferB[]
    StatusA, StatusB
    ReservationTokens[]
    State (Inviting, Offering, Confirmed, Committing, Committed, Cancelled)
```

- Trade sessions are ephemeral; they are cancelled on disconnect, zone transfer failure, or server restart.
- Offers **reserve** inventory slots at offer time. A reserved slot cannot be used, dropped, sold, or equipped. Reservations are tracked by the inventory domain and exposed to the client as a social snapshot/UI flag.
- On both-confirmed, the `GlobalDomain` commit phase transfers reserved stacks atomically. There is no `TradeCommitIntent` round trip through the funnel and no window where items can vanish.
- Critical trade commits are journaled for durability before the success event is emitted; if the journal write fails, the trade remains `Committing` or is cancelled with a clear error.

#### Shops

- Shop definitions are content.
- `ShopState` on a player is a session/window state, not a source of authority.
- Buy/sell are commands handled by `ShopSystem` in the `Simulation` phase. Currency and inventory checks happen atomically in one tick. There is no `ItemTakenEvent`/`ItemGivenEvent` delayed round trip.
- Shop UI is driven by a `ShopOpenedEvent`/`ShopClosedEvent` and social/window state, not a never-produced `ShopOpenPacket` `[03 §11]`.

#### Combat, vitals, progression

- Combat is deterministic integer arithmetic from `GameRules`.
- Damage, death, loot, and XP are resolved in a fixed phase order with explicit events.
- Death and respawn are explicit state transitions; no `MapLoadingTag` hack.
- Max vitals are derived from base stats + attributes + equipment + level and recomputed on change; no stale `MaxHp` from login `[05 §11.4]`.
- Loot uses a named RNG stream; no `Random.Shared` and no off-by-one chance bug `[05 §6.10]`.

### 5.2.10 Snapshot extraction

- `CharacterSnapshotSystem` runs at the end of the tick, before replication.
- It extracts a generated `CharacterState` from the player entity:
  - position, zone, map, facing
  - appearance, level, experience, points, attributes
  - vitals
  - inventory, equipment, hotbar
  - party id
  - played time, last seen
  - content revision, state schema version
- It validates that all required components exist. If any is missing, it is an invariant violation: log an error, keep the last known good snapshot, and mark the session degraded. It never silently skips a save `[13 P1]`.
- The snapshot is immutable and can be written off-thread.

---

## 5.3 Protocol, Serialization, and Transport Layer

### 5.3.1 Schema-first generation

`protocol/` contains `.cbs` schema files:

```text
protocol/
├── common.cbs
├── handshake.cbs
├── auth.cbs
├── commands.cbs
├── snapshots.cbs
├── events.cbs
├── social.cbs
└── components.cbs
```

The same schema files are linked into `CryBits.Protocol` and `CryBits.Simulation` as `AdditionalFiles`. `CryBits.CodeGen` generates:

- Wire message types, message IDs, field IDs, serializers/deserializers.
- Component structs, component IDs, schema metadata, snapshot serializers.
- Command/event records and their IDs.
- Dispatch tables and validation metadata.
- Schema hash constants and compatibility metadata.

Example schema:

```text
package crybits.game.v1

message ClientHello (id = 1, channel = control) {
  1: u16 protocol_major
  2: u16 protocol_minor
  3: bytes32 schema_hash
  4: string client_version
  5: u128 content_revision
}

message MoveCommand (id = 100, channel = commands) {
  1: u32 sequence
  2: u8 direction
  3: u8 movement_mode
  4: u32 client_tick
}

component Vitals (id = 4) {
  1: i32 hp
  2: i32 mp
  3: i32 max_hp
  4: i32 max_mp
}
```

Rules:

- Message IDs and field IDs are never reused. Removed IDs are reserved.
- Field numbers are append-only; type changes require a new field and a migration path.
- The schema hash is computed from the canonical schema and included in the handshake.
- A generated `MessageRegistry` is a static array/switch, not a dictionary populated at startup.
- Unknown message IDs are rejected with a protocol error, not deserialized blindly.
- Unknown fields in a known message are skipped safely (forward compatibility).
- No reflection at runtime; no `[MemoryPackUnion]`; no static `Register<T>(byte)` calls.

### 5.3.2 Framing

Reliable streams are byte streams, so every message is framed:

```text
+----------+----------+--------+----------+----------+------------------+
| Length   | Message  | Flags  | Sequence | CRC32C   | Payload          |
| u32      | u16      | u8     | u32      | u32      | Length bytes     |
+----------+----------+--------+----------+----------+------------------+
```

- `Length` is the payload length, capped at 64 KiB for control messages and 1 MiB for bulk frames.
- `Flags` indicates compression, fragmentation, response-required, etc.
- `Sequence` is per logical channel for ordering/diagnostics; QUIC streams already guarantee order for reliable channels.
- `CRC32C` is optional for datagrams and bulk integrity; TLS already protects integrity, but the checksum catches implementation errors and corruption in content caches.
- Datagram snapshots have the same fixed header without the outer length; the datagram boundary is the frame boundary.

### 5.3.3 Logical channels

| Channel     | Transport                  | Semantics                               | Used for                                                                                                                 |
| ----------- | -------------------------- | --------------------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
| `Control`   | QUIC bidirectional stream  | Reliable, ordered                       | Handshake, auth, session state, content manifest, reliable events, keyframes, acks, keyframe requests, social snapshots. |
| `Commands`  | QUIC bidirectional stream  | Reliable, ordered                       | Client commands (`MoveCommand`, `AttackCommand`, `UseItemCommand`, etc.).                                                |
| `Bulk`      | QUIC unidirectional stream | Reliable, ordered per stream            | Content/asset chunk downloads, large keyframes if needed.                                                                |
| `Snapshots` | QUIC datagrams             | Unreliable, sequenced by `snapshot_seq` | Per-tick world snapshots.                                                                                                |

Why this split:

- Commands must not be lost; a missing movement command is a visible hitch. A small reliable stream is appropriate.
- Snapshots are state, not events; a lost snapshot is superseded by the next one. Reliable delivery of every snapshot would cause head-of-line blocking and stale state.
- Bulk content must never block gameplay messages; separate streams prevent head-of-line blocking.
- Keyframes are reliable but infrequent; they can share `Control` or use `Bulk` if large.

### 5.3.4 Handshake and versioning

```text
Client                                   Server
  │  QUIC connect + TLS 1.3                │
  │───────────────────────────────────────▶│
  │  ClientHello { major, minor,           │
  │    schema_hash, content_revision }     │
  │───────────────────────────────────────▶│
  │                                        │ validate schema/version
  │  ServerHello { session_token,          │
  │    tick_rate, snapshot_rate,           │
  │    content_manifest_hash, server_time }│
  │◀───────────────────────────────────────│
  │  Authenticate { username, password,    │
  │    client_nonce }                      │
  │───────────────────────────────────────▶│
  │  AuthResult { account, characters }    │
  │◀───────────────────────────────────────│
  │  SelectCharacter { character_id }      │
  │───────────────────────────────────────▶│
  │  ContentManifest { revision, assets }  │
  │◀───────────────────────────────────────│
  │  (Bulk downloads missing assets)        │
  │  ZoneReady { zone_id, revision }       │
  │───────────────────────────────────────▶│
  │  ZoneSnapshot / Keyframe               │
  │◀───────────────────────────────────────│
```

Rules:

- `protocol_major` mismatch is fatal. `protocol_minor` mismatch is allowed if the schema hash is compatible and required capabilities are present.
- `schema_hash` mismatch is fatal with a clear “client/server build mismatch” error.
- `content_revision` mismatch is allowed; the client downloads the server’s live revision before entering the world.
- The server never sends a snapshot for a zone the client has not marked `ZoneReady`.
- The client never sends commands before `ZoneReady`.
- The handshake is a state machine with timeouts and structured errors; no blocking busy-wait `[11 §6.3]`.

### 5.3.5 Snapshot protocol

```text
Snapshot
├── Header
│   ├── server_tick        : u64
│   ├── snapshot_seq       : u32
│   ├── baseline_seq       : u32
│   ├── ack_input_seq      : u32
│   ├── zone_id            : u128 (or compact zone index)
│   └── flags              : u8
├── Aliases
│   └── [wire_id: u32, entity_key: u128?]  (only on spawn or alias changes)
├── Spawns
│   └── [wire_id, kind, component_set]
├── Updates
│   └── [wire_id, changed_component_mask, component_set]
└── Despawns
    └── [wire_id]
```

- `baseline_seq` is the last snapshot the client acked. The server encodes changes since that baseline from its `ReplicationJournal`.
- If the baseline is older than the journal retention window, the server sends a `Keyframe` instead.
- `ack_input_seq` is the last command sequence the server processed for this client. The client uses it for reconciliation.
- `component_set` uses generated component IDs and field masks. Small components are sent whole; large components (inventory) send a changed-field mask and only changed entries.
- Spawn records include the `WireEntityId` alias and, optionally, the `EntityKey` for stable UI references. The client does not need the key for normal rendering.
- `SnapshotFragment` handles MTU: `[snapshot_seq, fragment_index, fragment_count, payload]`. The client reassembles within a short window; incomplete snapshots are dropped.
- Keyframes are reliable `Control` messages with a `keyframe_id` and a full zone snapshot. The client applies them atomically and resets its baseline.
- `KeyframeRequest` is a client command with the last known `snapshot_seq` and `zone_id`; the server responds with a keyframe or a delta if the journal still covers it.

### 5.3.6 Delivery and failure semantics

| Situation                     | Behavior                                                                                                        |
| ----------------------------- | --------------------------------------------------------------------------------------------------------------- |
| Snapshot datagram lost        | Superseded by next snapshot; no retransmission.                                                                 |
| Snapshot arrives out of order | Discard if `snapshot_seq` is older than the last applied; otherwise apply in order.                             |
| Baseline gap                  | Request keyframe; server sends full zone snapshot.                                                              |
| Command lost                  | QUIC reliable stream retransmits; no custom reliability.                                                        |
| Command duplicate             | Server rejects non-monotonic sequence or deduplicates by `(session, sequence)`.                                 |
| Client slow                   | Server coalesces snapshots, lowers snapshot rate, reduces interest radius; reliable streams apply backpressure. |
| Client sends invalid command  | Structured `CommandRejected` event; no exception, no tick abort.                                                |
| Protocol error                | `ProtocolError` message with code and detail; close the session with a reason.                                  |

### 5.3.7 Security and validation

- QUIC TLS 1.3 with certificate pinning (server fingerprint pinned in client configuration or a pinned CA).
- Password authentication uses Argon2id over TLS; no password ever appears in logs.
- Session tokens are short-lived, bound to the connection, and invalidated on disconnect.
- Every command is validated for:
  - session ownership of the acting entity,
  - monotonic sequence,
  - rate limits,
  - range/bounds of all indices,
  - visibility/eligibility of target aliases,
  - speed/teleport constraints,
  - state preconditions (alive, not trading, not in a shop, etc.).
- The client is never trusted for position, damage, inventory, currency, loot, or cooldowns.
- Content upload is not part of the game protocol; editors use the gRPC content service with a separate role.

---

## 5.4 Authoritative Server, Replication, and Interest Management

### 5.4.1 Process and runtime topology

```text
Server.Host
└── ServerRuntime
    ├── Transport (QUIC)
    ├── SessionManager (actors)
    ├── AuthService
    ├── CharacterService
    ├── WorldRuntime
    │   ├── WorldCoordinator
    │   └── ZoneHost[]
    ├── SnapshotService
    ├── PersistenceWorker
    ├── ContentAgent
    ├── AdminService
    └── Observability
```

- `Server.Host` is a generic host with typed options, DI, health checks, metrics, and graceful shutdown.
- `ServerRuntime` owns all mutable server state. No static `ServerContext`.
- `Server.Composition` is the only place that knows concrete providers (PostgreSQL, QUIC, filesystem/object store). Both dedicated and offline hosts use it.
- The offline host references `Server.Composition` explicitly; there is no duplicated composition and no `InternalsVisibleTo`.

### 5.4.2 Tick driver

- Fixed 30 Hz authoritative tick (33.333 ms).
- A dedicated scheduler thread uses a monotonic `Stopwatch` deadline, not a bare `PeriodicTimer` (which has no catch-up and can drift).
- If the server falls behind, it runs catch-up ticks up to a bounded budget (e.g., 2 ticks) and logs a `SimulationLag` metric. It never skips ticks silently.
- `TickContext` carries `TickNumber`, `DeltaTicks`, `ContentSnapshot`, `WorldSeed`, and the command batch.
- All simulation time is tick-based. Wall-clock time is used only for scheduling, metrics, session timeouts, and persistence timestamps.

Tick sequence:

```text
1. Wait for deadline.
2. TickNumber++.
3. Drain session inboxes (network → commands).
4. Validate and order commands.
5. Apply global structural commands at the tick boundary.
6. For each zone (sequentially or in parallel across zones):
     a. Apply zone commands.
     b. Run PreSimulation systems.
     c. Run Simulation systems.
     d. Run PostSimulation systems.
     e. Append change frame to replication journal.
7. Run WorldCoordinator GlobalDomain phase.
8. Build and send snapshots.
9. Extract character snapshots and enqueue persistence work.
10. Record metrics and state hash (if enabled).
```

### 5.4.3 Session lifecycle

```text
Connecting
  → Authenticating
  → Authenticated
  → SelectingCharacter
  → LoadingContent
  → EnteringZone
  → Active
  → Draining
  → Closed
```

- Every transition is an explicit state machine in `SessionActor`.
- Network callbacks enqueue immutable messages; they never mutate the world.
- Authentication and character loading are asynchronous and run off the tick thread. The session stays in `Authenticating`/`LoadingContent`.
- `EnterWorld` is a command processed at a tick boundary; the zone spawns the entity and assigns aliases.
- The client must send `ZoneReady` after loading content; the session becomes `Active` and input is enabled.
- On disconnect, the session enters `Draining`: stop accepting commands, notify the zone, flush the character snapshot, release aliases and party/trade reservations, then close.

This eliminates direct `World` mutation from packet handlers `[06 §11]` and the “session created before subscription” loopback bug `[03 §11]`.

### 5.4.4 Ingress pipeline

```text
QUIC event
  → SessionInbox (bounded)
  → Tick ingress
    → Decode message (generated)
    → Validate session state
    → Validate sequence/rate/ownership
    → Convert to simulation command
    → Enqueue in ordered command batch
```

- No packet handler calls `World.Set`, `World.Destroy`, a repository, or a sender directly.
- Auth/character operations produce session commands handled by `SessionService`, not world commands.
- Invalid commands produce `CommandRejected` events with stable reason codes; they never throw out of the tick.

### 5.4.5 Interest management

- Interest is per observer, per zone, chunk-based.
- Default AOI radius: 2 chunks (5×5), configurable per zone.
- Interest recomputation happens when:
  - the player crosses a chunk boundary,
  - the player changes zone,
  - the zone’s visibility policy changes (e.g., party-wide visibility, if configured),
  - a content revision changes map bounds.
- `ObserverState` contains:
  - `ZoneId`
  - visible chunk set
  - alias table (`WireEntityId` ↔ `EntityHandle`/`EntityKey`)
  - last acked snapshot sequence
  - last acked input sequence
  - RTT/jitter estimates
  - bandwidth budget
- On entering a chunk, entities in that chunk are spawn records in the next snapshot. On leaving, they are despawn records. Alias assignment/release is explicit.
- Entities that are not in any visible chunk are never encoded for that observer, regardless of dirty status.
- Interest is computed from the **zone spatial index**, not a global grid.

### 5.4.6 Baseline, delta, and keyframe recovery

The current ack-watermark model is replaced by a snapshot journal:

```text
ZoneHost
  ReplicationJournal
    ring buffer of ReplicationFrame
      frame[tick] = {
        changed entities,
        component revisions/values,
        spawns/despawns,
        events relevant to replication
      }
```

Per observer:

1. Client acks `snapshot_seq`.
2. Server records `LastAckedSnapshotSeq`.
3. On the next snapshot, server computes changes from `LastAckedSnapshotSeq` to current tick.
4. If the baseline is within the journal retention window, encode a delta.
5. If not, or if the client requests a keyframe, send a full zone keyframe over the reliable channel.
6. The client applies the keyframe, resets its baseline, and continues.

Properties:

- A lost snapshot never permanently desyncs; the next snapshot uses the last acked baseline, and if that is too old, a keyframe is sent.
- `KnownEntities` is not mutated during encoding; alias visibility is separate and explicit.
- Entity despawn is an explicit record, not inferred from a dirty set.
- The server can answer a keyframe request; the packet exists.

### 5.4.7 Snapshot encoding and bandwidth

- One `ZoneFrame` is built per zone per tick from the `ChangeSet`.
- Per observer, the frame is filtered by visible chunks and encoded into a `Snapshot`.
- Component changes are coalesced: latest value per component, not every intermediate write.
- Spawns include all required components; a spawn is all-or-nothing. The client never receives a partial entity.
- Large components use field masks; inventory sends changed slots only.
- Per-observer bandwidth budget:
  - If over budget, prioritize nearby entities, party members, and the local player.
  - Defer lower-priority updates to later snapshots; they remain in the journal.
- Slow clients receive fewer snapshots and/or a reduced interest radius; the server never blocks the tick on a slow client.
- Snapshots are not compressed per packet; content bundles are compressed.

### 5.4.8 Zone transfer and warping

```text
Player crosses warp edge
  → Movement/ZoneHandoff detects warp command
  → WorldCoordinator validates target map/zone/position
  → Old zone removes entity from spatial index at tick end
  → New zone creates/reuses entity with same EntityKey at tick boundary
  → Server sends ZoneChanged { zoneId, mapId, position, contentRevision }
  → Client loads map/chunks from cache or Bulk
  → Client sends ZoneReady
  → Server sends keyframe/baseline for new zone
  → Session becomes Active in new zone
```

- No `MapLoadingTag` component and no host-side clearing.
- No invisible movement; the client is explicitly in a loading state.
- The old zone and new zone coordinate through the deterministic `WorldCoordinator`.
- If the new zone is on another process, `IZoneBus` handles the handoff; the entity key is stable.

### 5.4.9 Content activation

- `ContentAgent` watches the content service for a `Live` revision.
- It downloads and verifies the bundle in the background.
- It validates schema compatibility and required assets.
- At a tick boundary, it swaps the `ContentSnapshot` reference.
- Each zone captures the snapshot at tick start; no tick sees a mixed snapshot.
- Existing zones keep the previous snapshot until their next tick; in-flight snapshots reference the revision they were built with.
- Removed definitions are handled by content policy:
  - Soft-delete/deprecate first.
  - Hard removal only when no live entity references the definition; otherwise the swap is rejected or deferred.
- Clients receive `ContentRevisionChanged`; they fetch changed assets/chunks and apply at a safe frame.

### 5.4.10 Persistence integration

- The tick never performs database I/O.
- `CharacterSnapshotSystem` extracts immutable snapshots and writes them to a bounded `Channel<CharacterSnapshot>`.
- `PersistenceWorker` consumes the channel, maps to EF Core entities, and writes with optimistic concurrency.
- A transactional outbox records critical domain transactions (trade commit, item transfer, level-up) for audit and retry.
- If the queue is full, the server sheds non-critical snapshots first; character snapshots are prioritized. If character persistence is backpressured, the server logs and applies a policy (e.g., stop accepting new zone entries) rather than blocking the tick.
- Shutdown order:
  1. Stop accepting new sessions.
  2. Stop command ingress.
  3. Drain and flush character snapshots.
  4. Stop zones.
  5. Stop transport.
  6. Dispose persistence.

### 5.4.11 Scaling and process topology

- Default: one process hosts many zones, one process per server instance.
- `IZoneBus` abstracts cross-zone commands/events. In-process implementation is a deterministic queue; out-of-process implementation can use NATS/Redis.
- `ZoneLease` records in PostgreSQL prevent two processes from hosting the same zone.
- A zone can be moved between processes by:
  1. quiescing the zone,
  2. writing a zone snapshot/checkpoint,
  3. acquiring the lease on the new process,
  4. loading the snapshot,
  5. resuming.
- Cross-process trade uses inventory reservations and the coordinator protocol; it does not rely on shared memory.
- The design supports sharding without making single-process operation complex.

---

## 5.5 Client Runtime, Prediction, Rendering, and UI Architecture

### 5.5.1 Client topology

```text
Client.Host (Avalonia app)
├── GameViewport (MonoGame)
├── Client.UI (Avalonia screens/HUD)
├── Client.Runtime
│   ├── Connection/Session
│   ├── ReplicaWorld
│   ├── Prediction
│   ├── ContentCache
│   └── Input
├── Rendering (draw-list)
├── Rendering.MonoGame
├── Audio
└── Settings
```

- The client does **not** reference `CryBits.Simulation`, `CryBits.Server`, `CryBits.Persistence`, or `CryBits.Content.Compiler`.
- The client references `Simulation.Movement` only for the deterministic movement kernel.
- The client references `Simulation.Contracts` for command/event/snapshot DTOs.
- The client never constructs an ECS, never calls `World.Set`, and never has a `NetworkId` component.

### 5.5.2 Replica world

```csharp
public sealed class ReplicaEntity
{
    public WireEntityId WireId { get; }
    public EntityKey Key { get; }
    public EntityKind Kind { get; }
    public PositionView Position { get; set; }
    public VitalsView Vitals { get; set; }
    public AppearanceView Appearance { get; set; }
    public InventoryView? Inventory { get; set; }
    // ...
    public SnapshotHistory<PositionView> PositionHistory { get; }
}
```

- `ReplicaWorld` is a dictionary/array keyed by `WireEntityId`, with a secondary index by `EntityKey` for stable UI references.
- It stores **view state**, not simulation components. The view types are generated from the schema and contain only presentation-relevant fields.
- It tracks `LastSnapshotSeq`, `LastAppliedTick`, and per-entity `LastUpdatedTick`.
- It is updated only by the snapshot applier on the client’s network thread or main thread, never by UI code.
- It exposes immutable `WorldView` snapshots to presentation/rendering per frame.

### 5.5.3 Fixed timestep and interpolation

- Client simulation/prediction runs at fixed 30 Hz with an accumulator.
- Rendering runs at display rate (VSync).
- Remote entities render at `renderTime = latestServerTime - interpolationDelay` (default ~100 ms, adaptive to jitter).
- Each entity keeps the last 2–3 authoritative samples; position interpolation uses integer sub-tile units converted to pixels.
- Local player is rendered from `PredictedPlayerState`, not from interpolated remote history.
- Animations/effects use presentation time, not simulation time.

### 5.5.4 Input and command generation

```csharp
public readonly record struct InputFrame(
    Direction? MoveDirection,
    MovementMode MoveMode,
    bool AttackPressed,
    int? UseHotbarSlot,
    ...);
```

- `InputRouter` merges keyboard/mouse/gamepad and UI focus. Avalonia owns UI focus; the game viewport receives gameplay input only when no UI element captures it.
- `CommandGenerator` samples the latest input frame at 30 Hz and emits commands with a monotonic `Sequence` and `ClientTick`.
- Commands are queued in a ring buffer for reconciliation.
- The client never sends a command with a server-owned `EntityHandle`; it sends `WireEntityId` aliases.

### 5.5.5 Movement prediction and reconciliation

```text
InputFrame
  → MoveCommand(seq, dir, mode)
  → store in PredictionQueue
  → MovementKernel.Apply(PredictedState, command)
  → render predicted position immediately
        │
Server applies command at tick, updates Position
        │
Snapshot { ackInputSeq, localPlayerPosition, ... }
        │
  → drop commands <= ackInputSeq
  → reset PredictedState to authoritative position at ackInputSeq
  → replay commands > ackInputSeq through MovementKernel
  → if visual delta > threshold, smooth correction over 100–200 ms
```

- The server is authoritative for collision, speed, warp, death, and map loading.
- If the server rejects a command, it sends `CommandRejected` and a correction snapshot; the client replays from the last authoritative state.
- The client never "ignores" a correction. It may smooth the visual transition, but the simulation state is corrected.
- No full rollback of remote entities; they interpolate.
- No `AttackComponent`/`AttackCooldown` duplication; attack animation is driven by server events and a client-side presentation cooldown that is reconciled by `CommandRejected`/`AttackResolved` events.

### 5.5.6 Rendering architecture

```text
ReplicaWorld + ContentSnapshot + Camera
        │
        ▼
CryBits.Presentation (FrameView)
        │
        ▼
CryBits.Rendering (DrawList)
  ├── MapLayer (cached per chunk, static)
  ├── GroundEntities
  ├── CharacterEntities (y-sorted, stable order)
  ├── FringeLayer
  ├── Effects (weather, fog, lightning)
  └── Overlays (health bars, names, selection)
        │
        ▼
Rendering.MonoGame (execute draw list)
```

- `Rendering` has no MonoGame/SFML types. It emits typed draw commands: `DrawSprite`, `DrawQuad`, `DrawText`, `DrawNineSlice`, `SetScissor`, `SetCamera`.
- `Rendering.MonoGame` owns `Texture2D`, `SpriteBatch`, shaders, and render targets. It uploads assets from `AssetCatalog` and executes the draw list.
- Map chunks are compiled into cached draw batches when content is loaded; static chunks are not rebuilt per frame.
- Entity sorting is deterministic: layer, Y, then stable ID.
- Camera uses integer world units; pixel snapping at render time.
- Fog/lightning/weather are screen-space or world-space as explicitly specified per effect; no accidental world-origin anchoring.
- World text uses baked font atlases; UI text uses Avalonia.

### 5.5.7 UI architecture

- Avalonia app shell with screens:
  - `LoginScreen`
  - `RegisterScreen`
  - `CharacterSelectScreen`
  - `CharacterCreateScreen`
  - `GameScreen`
  - `OptionsScreen`
- `GameScreen` hosts:
  - `GameViewport` (MonoGame control)
  - HUD overlays: chat, inventory, hotbar, equipment, stats, party, shop, trade, tooltips, menus.
- MVVM:
  - `CommunityToolkit.Mvvm` with `ObservableObject`, `ObservableProperty`, `RelayCommand`.
  - Compiled bindings (`AvaloniaUseCompiledBindingsByDefault`).
  - View models observe `ClientSession` events and `ReplicaWorld` changes; no per-frame polling.
  - Collections are `ObservableCollection<T>` or immutable snapshots swapped on the UI thread.
- HUD layout:
  - `HudLayout` document: typed elements, anchors, offsets, sizes, slot grids, visibility rules.
  - Authored in the editor, previewed with the real `CryBits.UI` controls and design-time view models.
  - Runtime builds Avalonia controls from the document; no string registry and no Iguina entity tree.
- Shared controls in `CryBits.UI`:
  - `SlotGridControl` with typed slot events.
  - `ItemIconControl`, `TooltipControl`, `PortraitControl`, `StatBarControl`, `ChatPanel`, `PartyPanel`.
  - Themes via Avalonia resource dictionaries and design tokens; no `SystemStyle.json` / Iguina theme.
- Input:
  - UI focus is Avalonia-native.
  - `InputRouter` suppresses gameplay input when a text box/dialog has focus.
  - Keybindings are data-driven (`Input` project), not hardcoded scancodes in systems.
- Accessibility:
  - Keyboard navigation, screen-reader names, focus order, scalable text, contrast-checked themes.
  - Drag-and-drop has keyboard alternatives for inventory/hotbar.
- DPI/resizing:
  - Avalonia handles scaling; the game viewport renders at the correct pixel size.
  - No fixed 800×608 render target blit.

### 5.5.8 Audio

- `CryBits.Audio` defines `IAudioService`, `SoundBank`, `MusicDirector`, mixer categories (`Master`, `Sfx`, `Music`, `Ui`, `Ambient`).
- `Audio.MonoGame` implements `SoundEffectInstance` pools for SFX and a streaming music player.
- The client maps presentation events (`Footstep`, `Hit`, `Thunder`, `UiClick`) to sound IDs; no static `AudioManager` and no SFML audio.
- Audio settings persist in client settings, not content.

### 5.5.9 Content cache and patching

- Client cache is content-addressed: `cache/content/<revision>/<hash>`.
- On connect, `ContentManifest` lists revision, asset hashes, map chunk hashes, and bundle sections.
- Missing assets/chunks are fetched over `Bulk` with hash verification.
- The new revision is staged and activated atomically between frames; no partial map.
- The client never writes into `Content/Map` or a server-owned layout. Cache eviction is LRU with a configurable budget.
- Offline mode uses the same content bundle format from a local store.

---

## 5.6 Persistence and Data Durability

### 5.6.1 Storage topology

| Environment      | Database                                            | Content storage                                                  |
| ---------------- | --------------------------------------------------- | ---------------------------------------------------------------- |
| Dedicated server | PostgreSQL 17 via Npgsql                            | Object store or filesystem content store, metadata in PostgreSQL |
| Offline/embedded | SQLite via EF Core SQLite                           | Local content bundle directory                                   |
| Content service  | PostgreSQL                                          | Object store/filesystem bundles + metadata                       |
| Tests            | Testcontainers PostgreSQL; SQLite for offline tests | Temp filesystem                                                  |

No client uses a database. No editor uses the game database.

### 5.6.2 Schema

```sql
accounts (
  id uuid primary key,
  username_normalized text not null unique,
  username_display text not null,
  password_hash text not null,
  password_scheme text not null,
  access smallint not null,
  status smallint not null,
  created_at timestamptz not null,
  updated_at timestamptz not null
);

characters (
  id uuid primary key,
  account_id uuid not null references accounts(id),
  name_normalized text not null unique,
  name_display text not null,
  class_id uuid not null,
  state jsonb not null,
  state_schema_version int not null,
  content_revision uuid not null,
  version int not null,          -- optimistic concurrency
  created_at timestamptz not null,
  updated_at timestamptz not null,
  last_seen_at timestamptz
);

character_history (
  character_id uuid not null references characters(id),
  version int not null,
  state jsonb not null,
  state_schema_version int not null,
  content_revision uuid not null,
  created_at timestamptz not null,
  primary key (character_id, version)
);

parties (
  id uuid primary key,
  leader_character_id uuid not null references characters(id),
  created_at timestamptz not null
);

party_members (
  party_id uuid not null references parties(id),
  character_id uuid not null references characters(id),
  joined_at timestamptz not null,
  primary key (party_id, character_id)
);

content_revisions (
  id uuid primary key,
  parent_id uuid null references content_revisions(id),
  status text not null,          -- Draft, Validated, Published, Live, Archived
  schema_hash text not null,
  manifest_hash text not null,
  bundle_uri text not null,
  created_by uuid not null,
  created_at timestamptz not null,
  promoted_at timestamptz
);

outbox_messages (
  id uuid primary key,
  type text not null,
  payload jsonb not null,
  occurred_at timestamptz not null,
  processed_at timestamptz,
  attempts int not null default 0
);
```

- `state` is a generated `CharacterState` JSON document, versioned by `state_schema_version`.
- `version` is an optimistic concurrency token; the persistence worker updates with `WHERE id = @id AND version = @expected`.
- `character_history` is append-only for audit/rollback; retention is configurable.
- Party membership is durable; trade sessions are not.
- Content revisions and publication history are first-class data.

### 5.6.3 Character snapshot mapping

There is exactly one `CharacterStateMapper`:

- `CreateNew(account, class, name, ...) -> CharacterState`
- `FromComponents(CharacterSnapshot) -> CharacterState`
- `ToSpawn(CharacterState) -> PlayerSpawnRequest`

It is generated from the `CharacterState` schema, not hand-written twice `[13 §4]`. It is used by character creation, login, save, and tests. There is no second field-by-field mapping.

Required components are validated before extraction. Missing components produce an invariant failure, not a skipped save.

### 5.6.4 Save cadence and durability

| Trigger               | Action                                                                                                  |
| --------------------- | ------------------------------------------------------------------------------------------------------- |
| Character created     | Persist initial snapshot in the same transaction as the character row.                                  |
| Character dirty       | Debounced snapshot every 5 seconds (configurable); no more than one pending snapshot per character.     |
| Zone transfer         | Persist snapshot before releasing the old zone.                                                         |
| Disconnect            | Stop input, persist snapshot, then release zone/party/trade.                                            |
| Graceful shutdown     | Drain sessions, flush all dirty snapshots, then stop zones.                                             |
| Critical trade commit | Write an outbox/journal record before emitting success; if the write fails, the trade is not committed. |
| Crash                 | Recover the latest committed snapshot; party from DB; trade cancelled; content revision recorded.       |

- The persistence worker is a bounded channel with priority: character snapshots > audit/outbox > metrics.
- No database call occurs on the tick thread.
- The worker uses a single writer per character to avoid lost updates; optimistic concurrency catches conflicts.
- The outbox is drained by the same worker or a dedicated outbox processor; side effects (e.g., audit, analytics) are idempotent by message ID.

### 5.6.5 Migrations

- EF Core migrations are checked in for PostgreSQL and SQLite.
- Startup applies migrations only when configured (`--migrate` or `Database:AutoMigrate=true` in dev). Production uses an explicit migration job.
- A PostgreSQL advisory lock ensures one migrator at a time.
- On startup, the server verifies:
  - database schema version,
  - content schema version,
  - protocol schema hash,
  - content revision compatibility.
- Mismatch fails fast with a clear error; no silent column drift.

### 5.6.6 Map and content storage

- The canonical content is immutable bundles in `Content.Store`.
- Server loads a bundle by `ContentRevision`; it never reads loose JSON in production.
- Editors use the content service; they do not write to the server’s content directory.
- Clients use a content-addressed cache; they never write a shared `Content/Map` tree.
- The content service stores:
  - workspace documents (JSON) for editing,
  - compiled bundles,
  - validation reports,
  - revision metadata and audit.
- Bundles are backed up and retained; rollback is promotion of a previous revision.
- Map chunks are content-hashed; clients fetch only changed chunks between revisions.

---

## 5.7 Editors and Content Workflow

### 5.7.1 Process and services

```text
CryBits.Editors (Avalonia)
  ├── Content.Client (gRPC)
  ├── Content.Workspace (local draft, undo/redo, validation)
  ├── Rendering.Skia (map/tileset canvas)
  ├── CryBits.UI (HUD layout preview)
  └── Simulation.Harness (isolated gameplay preview)
        │
        ▼
CryBits.Content.Service (gRPC + PostgreSQL + object store)
  ├── Workspaces
  ├── Validation
  ├── Asset upload
  ├── Bundle compilation
  ├── Revisions / Promote / Rollback
  └── Audit
        │
        ▼
CryBits.Server.ContentAgent
  ├── WatchLiveRevision
  ├── Download/verify bundle
  └── Atomic snapshot swap at tick boundary
```

- Editors never log in as game clients. They use a separate content-service identity and role (`ContentEditor`, `ContentPublisher`, `ContentAdmin`).
- Editors never receive game packets and never connect to the simulation transport.
- The content service can run alongside the game server or separately; it has its own database.

### 5.7.2 Editing modules

| Module              | Responsibilities                                                                                                                                                      |
| ------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Maps**            | Metadata, chunks, layers, tile painting, autotiles, attributes, collision, zones, NPC placements, warp edges, spawn points, environment, validation overlay, preview. |
| **Definitions**     | Classes, items, NPCs, shops, tilesets, game rules; typed forms generated from schema; reference pickers; validation.                                                  |
| **Tilesets/Assets** | Import images/audio/fonts; assign stable IDs; atlas preview; pivots; animation frames; collision metadata; dependency usage.                                          |
| **HUD Layout**      | Typed HUD document, anchors, slot grids, responsive rules; live Avalonia preview with design-time view models.                                                        |
| **Theme**           | Avalonia design tokens/resource dictionaries; live preview; no raw JSON editing.                                                                                      |
| **Localization**    | Key/value tables per locale; missing-key and placeholder validation.                                                                                                  |
| **Validation**      | Full-project validation, diagnostics list, navigate-to-source, error filtering.                                                                                       |
| **Publish**         | Diff, candidate build, validation gate, publish, promote, rollback, audit history.                                                                                    |

### 5.7.3 Editing model

- `ContentWorkspace` loads a base revision into an immutable document graph plus a change overlay.
- Every edit is a command with undo/redo; the workspace has a dirty state and a local revision.
- Structural edits are typed: `AddChunk`, `RemoveNpcPlacement`, `SetTileAttribute`, `AddDefinition`, etc.
- Map chunks are edited at chunk granularity; the canvas virtualizes chunks and caches draw lists.
- Layers are part of the map model, not a UI-only list `[10 §11.3]`.
- Zone authoring creates real `SpawnTile` attributes and validates them `[10 §11.3]`.
- Tile metadata (`Tile.List`) is part of the content model and is loaded/validated; no dead static array `[11 §11]`.
- Validation runs continuously in the background with cancellation; errors are shown inline and in a diagnostics panel.
- Preview uses an isolated `Simulation.Harness` world with the draft content; no live server, no shared catalog.
- Multi-user editing uses optimistic concurrency:
  - Workspace has a `base_revision`.
  - Publishing fails if the base is stale.
  - Definition edits can be three-way merged; map chunks can be merged at chunk granularity; conflicting chunks require manual resolution.
  - The content service records the merge result and author.

### 5.7.4 Rendering

- `Rendering.Skia` draws the map/tileset canvas into an Avalonia `ICustomDrawOperation` backed by SkiaSharp.
- No SFML, no `RenderTexture`, no `CopyToImage`, no `Marshal.Copy` `[10 §6.3]`.
- The canvas uses the same `MapSceneBuilder` as the client where possible; the draw list is backend-agnostic.
- Chunk draw lists are cached and invalidated on edit/content change.
- Zoom/pan are Avalonia transforms; no CPU readback.
- HUD layout preview uses real `CryBits.UI` Avalonia controls with design-time view models; it advances time and supports interaction, unlike the current stub preview `[10 §11.3]`.

### 5.7.5 Publish and activation

```text
Draft workspace
  → Validate (errors block)
  → Build candidate bundle (Content.Compiler)
  → Upload missing assets (content-addressed)
  → Store revision (status = Validated)
  → Review diff / validation report
  → Promote to Live (or Staged for an environment)
  → Server ContentAgent preloads and verifies
  → Atomic swap at tick boundary
  → Clients receive ContentRevisionChanged
  → Clients fetch changed assets/chunks
  → Clients apply at a safe frame
```

- Publishing is transactional: a failed compile/upload leaves the previous live revision untouched.
- Promotion is audited: who, when, from which parent, validation report hash.
- Rollback promotes a previous revision; no file surgery.
- The server can reject a live revision at activation time (schema/asset/reference validation); the content service marks it failed and keeps the previous live revision.
- Removed definitions are policy-checked; live entities referencing them block hard removal.

### 5.7.6 Editor verification

- `CryBits.Tests.Ui` uses Avalonia.Headless for editor flows.
- Map canvas screenshot tests for representative maps.
- Content compiler golden tests: same source → same bundle bytes.
- Validator tests for every diagnostic code.
- Publish/promote/rollback integration tests against a real content service + PostgreSQL (Testcontainers).
- Preview harness tests ensure the editor preview and runtime use the same content model and rule evaluation.

---

## 5.8 Deterministic Verification and Testing Architecture

### 5.8.1 Headless simulation harness

```csharp
var world = Harness.CreateWorld(new HarnessOptions
{
    Content = Fixtures.BasicContent,
    Seed = 12345,
    TickRate = 30,
    Zones = [Fixtures.ZoneA]
});

world.SpawnPlayer("alice", Fixtures.Warrior, new TilePosition(10, 10));
world.ScheduleCommand(5, new MoveCommand(alice, Direction.Right, MovementMode.Walk, 1));
world.ScheduleCommand(10, new AttackCommand(alice, target, 2));

var result = world.RunUntil(60);
Assert.Equal("sha256:...", result.StateHash);
Assert.Contains(result.Events, e => e is DamageDealtEvent);
```

- The harness uses the real `Simulation` and `Simulation.Movement`, not a mock.
- Time is a virtual `TickClock`; there is no wall clock.
- Content is a fixture `ContentSnapshot`.
- Persistence is an in-memory store via `Persistence` interfaces.
- The harness emits a **state hash** per tick: a canonical hash of entities, components, revisions, spatial index, and domain aggregates. Replays must match exactly.
- Scenarios can be written in C# or a JSON/YAML DSL for non-programmers.
- Invariant checks run after each tick in debug/tests:
  - every alive entity has a valid handle/key,
  - no component references a dead entity,
  - spatial index matches positions,
  - inventory totals are conserved,
  - trade reservations are consistent,
  - party membership is consistent,
  - no entity is in two zones,
  - required components exist for each archetype,
  - content references resolve.

### 5.8.2 Replay

A replay record contains:

```text
Replay
├── ContentRevision
├── WorldSeed
├── Protocol/Simulation schema hashes
├── Configuration (tick rate, rules)
├── Command log: [(tick, session, sequence, command bytes)]
└── Expected state hashes per tick (optional)
```

Replays are run in CI on Linux, Windows, and macOS. Because the simulation is integer-only and deterministic, hashes must match exactly. A mismatch is a release blocker.

### 5.8.3 Loopback multi-client integration

- `LoopbackTransport` implements the same `ITransport`/`ISessionChannel` interfaces as QUIC.
- A deterministic test scheduler drives server and client ticks in a controlled order.
- Headless clients use `Client.Runtime` without rendering/UI.
- Scenarios:
  - login → character select → spawn,
  - movement prediction and correction under latency/loss,
  - combat → death → loot → respawn,
  - inventory → equipment → hotbar,
  - shop buy/sell,
  - party invite/accept/leave/XP split,
  - trade offer/confirm/commit/cancel/disconnect,
  - warp/zone handoff,
  - content revision change during play,
  - disconnect/reconnect,
  - slow client/backpressure.
- Assertions:
  - client replica matches server AOI state (within visibility),
  - no entity alias leaks,
  - no permanent desync after packet loss,
  - snapshots converge within N ticks,
  - persistence state matches expected character snapshot,
  - no unhandled exceptions/timeouts.

### 5.8.4 Fault injection

`ITransport` test decorators can:

- drop, duplicate, reorder, or delay datagrams,
- delay reliable stream frames,
- disconnect/reconnect,
- simulate MTU fragmentation,
- simulate slow consumers/backpressure,
- simulate clock jumps (server scheduler tests),
- simulate content service failures.

### 5.8.5 Protocol and content tests

- Round-trip every generated message with randomized values (FsCheck).
- Golden binary fixtures for every message family; schema changes require explicit fixture updates.
- Decoder fuzz tests: truncated, oversized, unknown-field, and malformed frames must fail with structured errors, not crashes.
- Schema compatibility tests: additive changes pass; breaking changes fail unless the major version is bumped.
- Content bundle golden tests: deterministic bytes, hash stability, chunk round-trip.
- Content validation tests for every diagnostic code.

### 5.8.6 CI gates

| Gate         | Tool                                                                                                               |
| ------------ | ------------------------------------------------------------------------------------------------------------------ |
| Build        | `dotnet build` with `TreatWarningsAsErrors`, analyzers, deterministic build.                                       |
| Format       | `dotnet format --verify-no-changes`.                                                                               |
| Architecture | `CryBits.Tests.Architecture` (project DAG, forbidden namespaces).                                                  |
| Unit         | `CryBits.Tests.Unit`.                                                                                              |
| Determinism  | `CryBits.Tests.Determinism` on Linux/Windows/macOS.                                                                |
| Integration  | `CryBits.Tests.Integration` with Testcontainers PostgreSQL.                                                        |
| Protocol     | Round-trip, golden, fuzz, compatibility.                                                                           |
| Content      | Compile/validate all shipped content; golden bundle hashes.                                                        |
| UI           | Avalonia.Headless tests and screenshot comparisons.                                                                |
| Performance  | BenchmarkDotNet regression thresholds for tick, snapshot encode, map load.                                         |
| Security     | `dotnet list package --vulnerable`, secret scan, dependency review.                                                |
| Packaging    | Publish all hosts per RID; verify output isolation (no server DLLs in client, no SQLite in editors unless needed). |

### 5.8.7 Observability

- OpenTelemetry traces for:
  - connection/handshake,
  - session state transitions,
  - tick (zone, systems, replication, persistence enqueue),
  - snapshot encode/send,
  - content load/swap,
  - database operations.
- Metrics:
  - tick duration, catch-up count, simulation lag,
  - entities per zone, components per entity,
  - snapshot size, fragments, drops, keyframes,
  - RTT/jitter/loss per session,
  - interest set size, alias count,
  - persistence queue depth/latency/errors,
  - content revision and activation time.
- Structured logs with `SessionId`, `AccountId`, `CharacterId`, `ZoneId`, `Tick`, `ContentRevision`.
- Admin endpoints: `/health`, `/metrics`, `/admin` (authenticated), with no direct world mutation outside commands.
- Optional per-tick state hash logging in development for desync diagnosis.

---

# 6. End-to-End Runtime Flows in the New Architecture

## 6.1 Login and Spawn

```text
Client.Host
  → QUIC/TLS connect
  → ClientHello { protocol, schema_hash, content_revision }
  → ServerHello { session_token, tick_rate, content_manifest_hash }
  → Authenticate { username, password }
  → AuthResult { account, characters }
  → SelectCharacter { character_id }
  → Server loads CharacterState (async, off-tick)
  → ContentManifest { revision, assets, zone manifests }
  → Client verifies cache; Bulk downloads missing assets
  → EnterZone command queued
  → Tick boundary: ZoneHost creates player entity
      - EntityKey = UUIDv7
      - EntityHandle = zone table slot + generation
      - required components validated
      - party membership restored from PartyRegistry
      - WireEntityId alias assigned
  → Server sends SpawnPlayer + ZoneKeyframe/Baseline
  → Client builds ReplicaWorld + predicted state
  → Client sends ZoneReady
  → Session Active; input enabled
  → Welcome event
```

Key properties:

- No packet handler mutates the world.
- Character loading never blocks the tick.
- The client never enters the world before content is ready.
- The spawn is all-or-nothing; missing components are an invariant failure, not a silent abort.
- The server sends a keyframe/baseline with an explicit alias table; the client never guesses entity identity.
- Party membership is restored from durable state.

## 6.2 Predicted Movement and Server Reconciliation

```text
Render frame:
  InputRouter reads keyboard → InputFrame
  CommandGenerator at 30 Hz:
    MoveCommand { sequence = N, direction = Right, mode = Walk }
    PredictionQueue.Add(command)
    MovementKernel.Apply(PredictedState, command)
  Render predicted position immediately

Network:
  Commands stream → ServerIngress
    validate sequence, rate, ownership
    enqueue for next tick

Server tick:
  MovementSystem:
    MovementKernel.Apply(authoritative state)
    validate collision, occupancy, speed, warp
    write Position + spatial index
    append ChangeFrame

Snapshot:
  header { tick, seq, baseline, ackInputSeq = N }
  local player authoritative Position at ackInputSeq
  changed entities/components in AOI

Client:
  if snapshot.seq <= lastApplied: drop
  apply despawns/spawns/updates
  ack snapshot
  drop commands <= ackInputSeq
  reset PredictedState to authoritative position at ackInputSeq
  replay commands > ackInputSeq
  if visual error > threshold: smooth correction over 100–200 ms
```

Failure handling:

- Lost snapshot → next snapshot uses the last acked baseline; if too old, keyframe.
- Rejected move → `CommandRejected` + correction; client replays only valid remaining commands.
- Speed hack → server validation rejects; repeated violations trigger rate limit/kick policy.
- Warp → `ZoneChanged`; client stops prediction, loads zone content, sends `ZoneReady`, then resumes.

## 6.3 Combat, Inventory Mutation, and Delta Replication

```text
Client AttackCommand { sequence, target alias }
  → ServerIngress validates
  → CombatSystem:
      validate alive, cooldown, range, target visibility
      compute integer damage from GameRules + stats + equipment
      write Vitals (scoped writer)
      emit DamageDealtEvent
      if lethal: emit EntityDiedEvent + loot command
  → PostSimulation:
      DeathSystem resolves death/respawn
      LevelingSystem awards XP (party split from PartyRegistry)
      GroundItemSystem spawns loot with deterministic RNG
  → ChangeSet + ReplicationJournal
  → SnapshotBuilder per observer:
      interest filter by zone/chunk
      encode changed Vitals, Position, Inventory, etc.
  → Client:
      apply snapshot
      update ReplicaWorld
      UI view models receive typed change notifications
      audio/particles play from events
```

Inventory/shop:

```text
ShopBuyCommand
  → ShopSystem in Simulation phase
      validate shop open, currency, price, inventory space
      atomically decrement currency and add item
      write InventoryState once
      emit ShopPurchaseEvent + chat event
  → same-tick replication
```

Trade:

```text
TradeInviteCommand → WorldCoordinator Party/Trade domain
TradeOfferCommand:
  validate participant, slot, amount
  reserve source inventory slots (cannot be moved/dropped/used)
  update TradeSession
  send SocialSnapshot to both clients
TradeConfirmCommand (both):
  GlobalDomain phase:
    verify reservations still valid
    transfer reserved stacks atomically
    journal trade commit (durability)
    clear reservations
    emit TradeCommittedEvent
  same-tick social snapshot + inventory deltas
```

There are no `ItemTakenEvent`/`ItemGivenEvent` feedback loops and no one-tick settlement delays.

## 6.4 Map/Chunk Streaming and Content Revisions

```text
Server content revision R is live.
Client connects:
  ContentManifest { R, asset hashes, zone map chunk hashes }
  Client checks cache:
    - missing chunks/assets → Bulk requests by hash
    - verify SHA-256
    - build map scene for zone
  Client sends ZoneReady
  Server sends entity baseline/keyframe for that zone

Player moves across chunk boundary:
  InterestManager updates visible chunks
  Next snapshot includes spawns/despawns for entities
  No map/chunk payload is sent per player; static content is already cached.

Editor publishes revision R+1:
  Content.Service stores bundle, validates, marks Live
  Server ContentAgent downloads/verifies
  At tick boundary, ContentSnapshot swaps to R+1
  Server sends ContentRevisionChanged { R+1, changed sections }
  Clients fetch changed chunks/assets by hash
  Clients apply revision between frames
  Zones continue; no live catalog mutation

Warp:
  Server validates warp target in R+1
  ZoneHandoff → old zone removes, new zone adds
  Client ZoneChanged → loads target chunks (cached or Bulk)
  Client ZoneReady → new zone baseline
```

This removes `ChunkPayload` per AOI, map/chunk ordering bugs, chunk eviction semantics, and live map mutation.

## 6.5 Character Save

```text
Tick end:
  CharacterSnapshotSystem:
    for each active player with dirty state:
      extract CharacterState from components
      validate required components
      attach content revision + state schema version
      enqueue to PersistenceWorker (priority queue)

PersistenceWorker:
  dequeue snapshot
  map to Character entity
  UPDATE characters
    SET state = @jsonb,
        version = version + 1,
        content_revision = @rev,
        updated_at = now()
    WHERE id = @id AND version = @expected
  if conflict:
    reload latest, merge safe fields or reject with invariant error
  append history (optional)
  write outbox for audit/analytics

Disconnect:
  Session Draining:
    stop input
    flush snapshot (synchronous wait on worker with timeout)
    release zone aliases
    leave party / cancel trade reservations
    close session

Shutdown:
  stop accepting sessions
  stop command ingress
  drain character snapshots
  stop zones
  stop transport
  dispose DB

Crash:
  latest committed snapshot is authoritative
  party from DB
  trade cancelled
  content revision from snapshot
```

Critical trade commit:

```text
Trade commit
  → write inventory_transfer journal/outbox record (durable)
  → apply transfer in GlobalDomain
  → emit success
If journal write fails:
  → do not apply transfer
  → trade remains Committing / returns error
```

## 6.6 Editor Content Update

```text
Editor:
  open workspace at base revision R
  edit map/definitions/assets
  undo/redo stack, validation overlay
  preview with Simulation.Harness + Rendering.Skia

Publish:
  validate all documents (errors block)
  compile candidate bundle deterministically
  upload missing assets by hash
  create revision R+1 (Validated)
  show diff + validation report

Promote:
  authorized publisher promotes R+1 to Live
  Content.Service records audit
  Server ContentAgent:
    download bundle
    verify schema/hash/references
    preload assets
    swap ContentSnapshot at tick boundary
  Clients:
    receive ContentRevisionChanged
    fetch changed chunks/assets
    apply between frames

Rollback:
  promote R (previous) to Live
  same activation path
  no file edits, no live catalog mutation
```

---

# 7. Non-Negotiable Architectural Invariants

These are the rules that make the target architecture what it is. Violating any of them reintroduces the current failure modes.

1. **No serialization attributes or wire types in `CryBits.Content` or `CryBits.Simulation`.**
2. **`CryBits.Simulation` has no reference to `Protocol`, `Net`, `Persistence`, `Rendering`, `UI`, or `Content.Format`.**
3. **`CryBits.Client.Runtime` has no reference to `CryBits.Simulation`; it uses only contracts and the movement kernel.**
4. **`CryBits.Editors` has no reference to the game server, game protocol, game transport, or game persistence.**
5. **No product assembly uses `InternalsVisibleTo`; composition roots are the only cross-layer connectors.**
6. **All world mutation goes through the ECS write API.** There is no public component column, no `EntityRegistry`, no direct `Set` bypass.
7. **Every component write increments a revision and marks the entity/component dirty; every structural change updates the signature.**
8. **Components are immutable structs; no managed references, no mutable collections, no `string` in simulation components.**
9. **No `Random.Shared`, no wall clock, and no floating point in authoritative simulation.**
10. **Every system declares its phase, reads, writes, and ordering constraints; the graph validates them at startup.**
11. **Commands are requests, events are facts; same-tick visibility is explicit by phase, never accidental by list position.**
12. **No network callback mutates the world, the database, or the content catalog.** It enqueues immutable messages/commands.
13. **Every entity has a stable `EntityKey`, a generational `EntityHandle`, and a session-scoped `WireEntityId`; no default sentinels.**
14. **Snapshots are baseline/delta with a journal; keyframe recovery exists and is tested; a lost snapshot cannot permanently desync a client.**
15. **Interest is per zone and per observer; there is no global spatial grid across maps.**
16. **Content is immutable, validated, revisioned, and atomically activated; editors never mutate the live catalog.**
17. **Character saves cannot silently skip; required components are enforced and missing state is an invariant failure.**
18. **Database I/O never runs on the tick thread; persistence has a bounded worker, optimistic concurrency, and a durable outbox for critical transactions.**
19. **No client writes content, maps, or server data; the client cache is content-addressed and read-only to the server.**
20. **All UI is Avalonia; all game rendering is MonoGame behind `CryBits.Rendering`; no SFML and no Iguina.**
21. **No shared build output folder; every project has an isolated `artifacts/` output; hosts publish independent closures.**
22. **The protocol, content format, component schema, and state schema are generated from a single source of truth and are versioned.**
23. **Every architectural boundary has a test; every critical flow has a deterministic harness test; every release runs the gates.**

---

## Closing Assessment

The current engine is not failing because it lacks features. It is failing because it has no **enforceable model of truth**:

- The truth of gameplay is a list order.
- The truth of identity is a monotonically increasing integer.
- The truth of change is an `Equals` call.
- The truth of the wire is a compile-time union tag.
- The truth of content is whatever dictionary an editor last sent.
- The truth of durability is a save that may silently skip.

The target architecture replaces each of those with an explicit, generated, tested contract. The result is an engine where:

- gameplay can be replayed and verified,
- the client can predict without lying,
- the server can recover from packet loss,
- content can be authored safely and rolled back,
- editors cannot corrupt a live world,
- persistence is a real boundary,
- rendering and UI can evolve independently,
- and the project graph expresses policy rather than accident.

That is the architecture CryBits should have.