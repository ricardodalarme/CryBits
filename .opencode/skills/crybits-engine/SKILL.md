---
name: crybits-engine
description: The authoritative target-architecture skill for the CryBits engine rewrite. Load before designing or implementing any src/CryBits.* project. Covers project layers, dependency boundaries, ECS and determinism rules, protocol, server, client, persistence, content, editors, and the non-negotiable invariants.
license: MIT
---

# CryBits Target Engine

Load this before touching any target project. The binding contract is
`AGENTS.md`; the full design is `docs/implementation/target-architecture.md`.

## Six hard boundaries

1. A deterministic, zone-partitioned simulation kernel that knows nothing about
   networking, persistence, rendering, or editors.
2. A schema-first contract layer that generates components, commands, events,
   snapshots, and serializers at compile time.
3. A server runtime that owns sessions, replication, interest, durability, and
   content activation, with no world mutation from network callbacks.
4. A client presentation replica and prediction engine that shares only the
   deterministic movement kernel with the server, never the server ECS.
5. An immutable, validated, revisioned content pipeline with staged publishing
   and atomic activation.
6. One UI stack (Avalonia) and one game rendering stack (MonoGame), joined by a
   renderer-agnostic draw-list seam.

## Project layers

| Layer | Projects |
|---|---|
| 0 Foundation | `Core`, `Content`, `Content.Format`, `Protocol`, `Net` |
| 1 Content tooling | `Content.Compiler`, `Content.Workspace`, `Content.Store`, `Content.Service*`, `Content.Client`, `Content.Cli` |
| 2 Simulation | `Simulation.Contracts`, `Simulation.Movement`, `Simulation`, `Simulation.Harness` |
| 3 Persistence | `Persistence`, `Persistence.EntityFrameworkCore` |
| 4 Server | `Server`, `Server.Composition`, `Server.Host` |
| 5 Client | `Presentation`, `Client.Runtime`, `Rendering*`, `Audio*`, `Input`, `UI`, `Client.UI`, `Client.Composition`, `Client.Host`, `Offline.Host` |
| 6 Editors | `Editors` |
| 7 Verification | `Testing`, `Tests.*`, `Benchmarks` |

A project may reference only its own layer or lower layers. Composition roots
are the only exception. See `docs/agent-playbook/architecture-rules.md` for the
exact edges.

## Simulation rules

- Custom sparse-set ECS. Components are immutable `unmanaged` structs.
- `EntityKey` is durable UUIDv7. `EntityHandle` is index + generation.
  `WireEntityId` is a session-scoped alias. No default sentinels.
- All writes go through `world.Write<T>(handle)`. The scoped writer updates the
  revision, dirty mask, and structural state on dispose. No public mutable
  columns.
- Queries iterate ascending entity index. Determinism does not depend on
  insertion order.
- One spatial index per zone; no global grid.
- Systems declare `Phase`, `Reads`, `Writes`, `After`, `Before`, `TickRate`.
  The graph validates cycles and undeclared writes.
- Phases: `Ingress`, `PreSimulation`, `Simulation`, `PostSimulation`,
  `GlobalDomain`, `Replication`, `Persistence`.
- Commands are requests; events are facts. Events become visible in the next
  phase unless a system explicitly declares same-phase consumption.
- Integer-only authoritative math. Named RNG streams derived from
  `(WorldSeed, ZoneId, Tick, StreamId)`.
- Party and trade are simulation domain aggregates, not host dictionaries.
  Trade offers reserve inventory slots.

## Protocol and transport

- `.cbs` schema files are the single source of truth. A Roslyn incremental
  generator emits messages, component metadata, serializers, IDs, and dispatch.
- Message IDs and field IDs are append-only and never reused.
- Framing: length, message id, flags, sequence, CRC32C, payload.
- Logical channels: control and commands (reliable ordered streams), bulk
  (reliable unidirectional stream), snapshots (unreliable datagrams).
- Handshake validates protocol major/minor, schema hash, and content revision.
- Snapshots are baseline/delta from a replication journal; a keyframe request
  always has a response. A lost snapshot cannot permanently desync a client.
- Transport is QUIC (`System.Net.Quic`) plus a deterministic loopback. No raw
  enum casts and no custom reliability layer.

## Server rules

- Fixed 30 Hz authoritative tick. Bounded catch-up. Monotonic scheduling.
- Session state machine: Connecting → Authenticating → Authenticated →
  SelectingCharacter → LoadingContent → EnteringZone → Active → Draining →
  Closed.
- Network callbacks enqueue immutable messages. Ingress validates sequence,
  rate, ownership, bounds, visibility, and state preconditions.
- Interest is per observer and per zone, chunk-based. Alias tables are explicit.
- Per-observer bandwidth budgets; slow clients get fewer snapshots, not a
  blocked tick.
- Content activation swaps a `ContentSnapshot` at a tick boundary.
- Persistence runs through a bounded off-tick worker. Critical trades use an
  outbox record before success.

## Client rules

- `ReplicaWorld` stores view state only. No server ECS.
- Fixed 30 Hz prediction. Render-frame interpolation for remote entities.
- Input commands carry monotonic sequence numbers. Reconciliation resets to the
  authoritative position and replays unacked inputs. Smoothing is visual only.
- `Rendering` emits a renderer-agnostic draw list; `Rendering.MonoGame` executes
  it. No MonoGame types in presentation or gameplay.
- Avalonia owns screens, HUD, text, focus, DPI, and accessibility. MonoGame owns
  the viewport and audio.
- Client cache is content-addressed and read-only to the server.

## Content and persistence

- Definitions are immutable records with typed `ContentId<T>`/`AssetId`.
- `ContentSnapshot` is immutable and captured per tick.
- Content bundles are deterministic, content-addressed, versioned, and
  Merkle-hashed.
- Editors stage against a base revision, validate, publish a candidate bundle,
  and promote. They never mutate live content.
- EF Core: PostgreSQL for dedicated servers, SQLite for offline, shared model,
  versioned migrations, optimistic concurrency, JSONB character state.
- No database call on the tick thread. Required character components are
  validated; a missing component is an invariant failure, not a skipped save.

## Never

- Never reference `CryBits.Legacy.*` from target code.
- Never use SFML, Iguina, MemoryPack, linq2db, LiteNetLib, `Random.Shared`,
  `DateTime.UtcNow`, or `Guid.NewGuid` in authoritative target code.
- Never add a public mutable component store or a static service locator.
- Never let a packet handler mutate the world, database, or catalog.
- Never put serialization attributes on domain/content types.
- Never let the client compile the server simulation.
- Never add a product `InternalsVisibleTo`.
- Never merge with a merge commit.

## Read more

- `docs/implementation/target-architecture.md` — full design.
- `docs/agent-playbook/architecture-rules.md` — allowed edges and review checklist.
- `docs/agent-playbook/coding-patterns.md` — canonical code.
- `docs/agent-playbook/testing-and-review.md` — gates and rubric.
