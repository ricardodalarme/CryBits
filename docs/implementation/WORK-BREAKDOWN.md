# Work Breakdown

Status is tracked in [`STATUS.md`](STATUS.md). Each package is sized for one
specialist lane and has a disjoint file scope.

## E0 — Program foundation

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W0-1 | Commit current-state audit and target specification | — | Docs present under `docs/architecture/` and `docs/implementation/`. |
| W0-2 | Isolate legacy projects under `src/legacy` with `CryBits.Legacy.*` assemblies | — | `dotnet build CryBits.slnx` green. |
| W0-3 | Central build/test/artifacts configuration | W0-2 | Target projects output to `artifacts/`; warnings are errors for target projects. |
| W0-4 | Worktree lane scripts and integration pipeline | W0-3 | `lane-new`, `lane-finish`, `lane-status`, `gates` work. |
| W0-5 | CI on Linux, Windows, macOS | W0-4 | Build + tests run on all three. |
| W0-6 | Tracking ledger and conventions | — | This directory complete and linked. |

## E1 — Core primitives

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W1-A | Identity, math, time | W0-3 | Stable IDs; integer world units; tile/chunk math with negative-coordinate tests; `Tick`, `TickRate`, `TickContext`. |
| W1-B | Determinism, collections, results, hashing, diagnostics | W1-A | xoshiro256** RNG with stream derivation; `SparseSet<T>`; `BitSet256`; `FixedString`; `Result`; SHA-256 `ContentHash`; `StateHasher`; diagnostics; reproducibility tests. |
| W1-C | Core review gate | W1-B | `@oracle` review; no blocking findings; all tests green. |

## E2 — Content model and pipeline

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W2-A | Immutable definition model and typed IDs | W1-B | Classes, items, NPCs, shops, tilesets, game rules; no serialization attributes. |
| W2-B | Map/chunk model | W1-B | Layered chunks, collision mask, sparse tile attributes, chunk hashing. |
| W2-C | Catalogs and `ContentSnapshot` | W2-A, W2-B | Immutable lookups by typed ID; deterministic iteration; revision capture. |
| W2-D | Validation framework and rules | W2-C | Schema, identity, reference, spatial, gameplay, asset, localization diagnostics. |
| W2-E | `Content.Format` bundle reader/writer | W2-C | Deterministic bytes; versioned sections; Merkle hashes; round-trip tests. |
| W2-F | `Content.Compiler` | W2-E | JSON authoring → deterministic bundle; asset import, atlases, font atlases; golden tests. |
| W2-G | `Content.Workspace` | W2-F | Document graph, undo/redo, diffs, continuous validation, publish candidate. |
| W2-H | `Content.Store` and content service | W2-G | Revision storage, integrity, gRPC service, publish/promote/rollback, audit. |
| W2-I | `Content.Client` and `Content.Cli` | W2-H | Workspace sync, asset upload, revision watch; CI build/validate/publish commands. |

## E3 — Simulation contracts and movement

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W3-A | Component schema descriptors and IDs | W1-B, W2-A | Generated-style component metadata; no wire dependency. |
| W3-B | Commands, events, snapshots, social contracts | W3-A | Immutable records; sequence numbers; command rejection codes. |
| W3-C | Deterministic movement kernel | W3-B, W2-B | Integer sub-tile integration; collision; speed budget; warp rules; shared by server and prediction. |
| W3-D | Pathfinding against static + dynamic occupancy | W3-C | Never returns an unwalkable path for known colliders; deterministic tie-breaking. |
| W3-E | Contract/movement tests | W3-D | Fixed-seed reproducibility; boundary and negative-coordinate cases. |

## E4 — Simulation core

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W4-A | Entity table, generational handles, signatures | W3-A | Stale handles fail; slot reuse increments generation; deterministic index order. |
| W4-B | Sparse-set component columns and scoped writers | W4-A | No public mutable column; every write bumps revision and marks dirty; structural changes update signatures. |
| W4-C | Queries and change sets | W4-B | Ascending-index iteration; changed mask; spawn/despawn records. |
| W4-D | Zone state, spatial index, replication journal | W4-C | Per-zone grid; chunk buckets; occupancy invariants; journal ring buffer. |
| W4-E | System graph and scheduler | W4-D | Declared reads/writes/phases; cycle detection; deterministic plan; phase event visibility. |
| W4-F | Command/event buffers and structural commands | W4-E | No closure commands; scheduler-owned flush; rejections are events. |
| W4-G | Movement, combat, vitals, progression systems | W4-F | Deterministic integer formulas; no same-tick hidden ordering. |
| W4-H | Inventory, equipment, hotbar, shops | W4-G | Atomic mutations; no one-tick settlement delays; reservations respected. |
| W4-I | AI, spawning, respawn, chat | W4-G | Named RNG streams; path legality; deterministic respawn. |
| W4-J | Party, trade, presence, zone handoff | W4-H, W4-I | Durable party, ephemeral trade with reservations, cross-zone keys. |
| W4-K | Character snapshot extraction | W4-J | Required components enforced; invariant failure instead of silent skip. |
| W4-L | Simulation harness and invariants | W4-K | Headless runner, scenario DSL, state hash, replay, invariant checks. |

## E5 — Protocol and transport

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W5-A | `.cbs` schema parser and semantic model | W1-B | Stable IDs; append-only fields; schema hash. |
| W5-B | Roslyn incremental generator | W5-A | Messages, serializers, registries, dispatch tables generated; no reflection. |
| W5-C | Framing, handshake, version negotiation | W5-B | Length/flags/sequence/CRC; major/minor/schema hash; structured errors. |
| W5-D | Snapshot protocol | W5-C, W3-B | Baseline/delta, spawn/update/despawn, fragments, keyframe request. |
| W5-E | Transport interfaces and loopback | W1-B | Deterministic loopback; fault injection; backpressure. |
| W5-F | QUIC transport | W5-E | TLS 1.3; control/commands/bulk streams; datagram snapshots; metrics. |
| W5-G | Protocol tests | W5-F | Round-trip, golden bytes, fuzz, compatibility. |

## E6 — Persistence

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W6-A | Durable models and repository contracts | W1-B, W2-A | Accounts, characters, party, content revisions, outbox; no EF types. |
| W6-B | EF Core model, PostgreSQL + SQLite providers | W6-A | Shared model; migrations; optimistic concurrency; JSONB. |
| W6-C | Repositories, outbox, persistence worker | W6-B | Off-tick writes; priority queue; idempotent outbox. |
| W6-D | Migration and durability tests | W6-C | Testcontainers PostgreSQL; crash/restart recovery; concurrent save conflict. |

## E7 — Server

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W7-A | Composition root, typed options, host | W2-H, W5-F, W6-C | Dedicated/offline graphs share one composition; graceful shutdown. |
| W7-B | Session actors and lifecycle | W7-A | Explicit state machine; network callbacks enqueue only. |
| W7-C | Auth and character lifecycle | W7-B, W6-C | Off-tick auth/load; Argon2id; no world mutation in handlers. |
| W7-D | Tick driver and ingress | W7-C | Fixed 30 Hz; bounded catch-up; validated ordered commands. |
| W7-E | Interest management | W7-D, W4-D | Per-zone/chunk AOI; alias table; spawn/despawn. |
| W7-F | Replication and keyframe recovery | W7-E, W5-D | Journal baselines; keyframes; slow-client policy. |
| W7-G | Content agent and atomic activation | W7-F, W2-H | Download, verify, tick-boundary swap, revision change notification. |
| W7-H | Persistence integration | W7-G | No DB on tick; snapshot queue; outbox for trade. |
| W7-I | Admin, health, metrics, observability | W7-H | Health/metrics/traces; admin commands only through commands. |
| W7-J | Loopback multi-client integration suite | W7-I | Login→spawn→movement→combat→trade→save under loss. |

## E8 — Client

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W8-A | Presentation model and replica world | W3-B | View state only; snapshot apply; stable keys. |
| W8-B | Client runtime, connection, content cache | W8-A, W5-C | Session state machine; content-addressed cache; revision switch. |
| W8-C | Input, prediction, reconciliation | W8-B, W3-C | Sequence numbers; replay unacked inputs; visual smoothing only. |
| W8-D | Rendering abstraction and draw lists | W8-A | Renderer-agnostic commands; deterministic sort; map scene cache. |
| W8-E | MonoGame backend | W8-D | Textures, SpriteBatch, shaders, render targets, font atlases. |
| W8-F | Audio and input | W8-B | MonoGame audio pools; action maps; UI focus routing. |
| W8-G | Avalonia shell, screens, HUD | W8-C, W8-D | Login/character/game screens; typed HUD; compiled bindings. |
| W8-H | Client host and offline host | W8-G, W7-A | Online and offline share the client stack. |
| W8-I | Headless UI and client tests | W8-H | Avalonia.Headless flows; prediction/latency tests. |

## E9 — Editors and content workflow

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W9-A | Editor shell and workspace lifecycle | W2-G | Open base revision, dirty state, validation panel. |
| W9-B | Map editor and Skia canvas | W9-A, W2-B | Chunk painting, attributes, collision, spawns, warps; no CPU readback. |
| W9-C | Definition/tileset editors | W9-A, W2-A | Typed forms, reference pickers, asset import. |
| W9-D | HUD layout and theme editors | W9-A, W8-G | Real Avalonia preview, typed HUD document. |
| W9-E | Localization and validation workflows | W9-C | Missing key detection; navigate-to-source. |
| W9-F | Publish/promote/rollback UI | W9-E, W2-H | Diff, validation gate, audit, rollback. |
| W9-G | Editor verification | W9-F | Headless UI, canvas screenshots, compiler golden tests. |

## E10 — Verification and cutover

| ID | Deliverable | Depends | Acceptance |
|---|---|---|---|
| W10-A | Architecture tests | W1-A | Project DAG and forbidden namespaces enforced. |
| W10-B | Determinism CI matrix | W4-L | State hashes match on Linux/Windows/macOS. |
| W10-C | Fault-injection suite | W5-G, W7-J | Loss, duplication, reorder, delay, disconnect, clock jumps. |
| W10-D | Benchmarks and budgets | W4-L, W7-F | Tick, snapshot encode, map load, content compile thresholds. |
| W10-E | Parity matrix | W7-J, W8-I, W9-G | Every ORPG flow in the legacy engine reproduced. |
| W10-F | Legacy removal | W10-E | Legacy projects and SFML/Iguina packages deleted; one runtime stack. |
| W10-G | Release pipeline | W10-F | Publish server/client/offline/editors per RID with isolated closures. |
