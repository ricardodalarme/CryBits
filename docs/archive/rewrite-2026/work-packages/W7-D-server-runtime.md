# W7-D/E/F/G/H/I/J — Server Runtime, Replication, Content, and Integration

**Branch:** `feat/w7-d-server-runtime` · **Worktree:** `.slim/worktrees/w7-d-server-runtime`

## Scope

- `src/CryBits.Server/Tick/**`
- `src/CryBits.Server/Ingress/**`
- `src/CryBits.Server/Interest/**`
- `src/CryBits.Server/Replication/**`
- `src/CryBits.Server/Content/**`
- `src/CryBits.Server/Persistence/**`
- `src/CryBits.Server/Admin/**`
- `src/CryBits.Server/Observability/**`
- `tests/CryBits.Server.Tests/{Tick,Ingress,Interest,Replication,Content,Persistence,Integration}/**`

W7-A/B/C, W5-C/D, W4-D/F, W6-B must be merged first. Do not edit the solution,
props, packages, docs, or other projects.

## W7-D — Tick driver and ingress

- Fixed 30 Hz tick. Monotonic `Stopwatch` deadline, not an accumulated
  `TickDuration`; catch up at most 2 ticks, log a `SimulationLag` metric, never
  skip silently.
- Tick sequence:
  1. drain session inboxes,
  2. validate/order commands,
  3. apply structural commands at the boundary,
  4. run zones (sequential per zone, parallel across zones),
  5. run `WorldCoordinator` global domain,
  6. build/send snapshots,
  7. extract character snapshots and enqueue persistence,
  8. metrics/state hash.
- `ServerIngress` decodes frames (W5-C), validates session state, sequence,
  rate, ownership, bounds, visibility, and preconditions, then converts to
  typed commands. No packet handler mutates the world, DB, or content.
- Rejections are `CommandRejectedEvent`; no tick abort.
- Commands are ordered by `(SessionId, Sequence)`; system commands by system
  execution order.
- Tests: fixed step, catch-up, lag metric, ordering, invalid command, no
  world mutation from a callback.

## W7-E — Interest management

- Per-observer, per-zone, chunk-based AOI (default 2 chunks / 5x5).
- `ObserverState`: zone, visible chunks, alias table (`WireEntityId` <->
  `EntityHandle`/`EntityKey`), last acked snapshot/input, RTT/jitter,
  bandwidth budget.
- Recompute on chunk boundary, zone change, content revision change, or
  visibility policy change.
- Entering a chunk -> spawn records in the next snapshot; leaving -> despawn.
- Never encode entities outside visible chunks.
- Tests: chunk boundary, alias assign/release/no reuse, party visibility,
  interest set size, no global grid.

## W7-F — Replication, baseline/delta, keyframes

- `SnapshotBuilder` per zone from `ChangeSet` + replication journal.
- Per observer: filter by visible chunks, encode spawns/updates/despawns,
  coalesce latest component values, field masks for inventory.
- Baseline = last acked snapshot; journal retention decides delta vs keyframe.
- Keyframe request always gets a response or structured error.
- Never mutate `KnownEntities` during encode; alias visibility is explicit.
- Spawns are all-or-nothing; missing required components are an invariant error.
- Bandwidth budget: local player/party/nearby chunks first; defer lower priority
  updates; slow clients get fewer snapshots/reduced AOI; tick never blocks.
- Tests: loss/keyframe recovery, baseline gap, AOI filtering, alias leaks,
  bandwidth/deferral, slow client, no permanent desync.

## W7-G — Content agent and activation

- Watch the content service for a `Live` revision.
- Download bundle (bulk), verify hash/schema, preload assets in background.
- At a tick boundary, swap the `ContentSnapshot` atomically; zones capture it
  at tick start.
- Reject incompatible schema/assets; keep the previous live revision.
- Removed definitions: soft-delete first; hard removal blocked by live
  references.
- Notify clients with `ContentRevisionChanged`; clients fetch changed assets.
- Tests: activation, incompatible bundle rejection, failure keeps previous
  live, tick-boundary swap, rollback.

## W7-H — Persistence integration

- Tick extracts immutable character snapshots and enqueues to a bounded
  prioritized channel; no DB on tick.
- Priority: disconnect/shutdown > dirty > periodic.
- Debounce dirty saves (default 5s); one in-flight save per character.
- Optimistic concurrency; conflict reload/merge safe fields or degraded result.
- Critical trades write outbox in the same transaction as inventory transfer.
- Shutdown drains/flushes with timeout.
- Tests: no DB on tick, queue priority/backpressure, conflict, outbox, shutdown
  drain, crash recovery.

## W7-I — Admin, health, observability

- `/health`, `/metrics`, OpenTelemetry traces for connection/tick/zone/
  replication/persistence/content.
- Structured logs with SessionId/AccountId/CharacterId/ZoneId/Tick/
  ContentRevision.
- Admin commands only through the command API; no direct world mutation.
- Metrics: tick duration, catch-up, entities/zone, snapshot size/fragments/
  drops/keyframes, RTT/jitter/loss, interest size, alias count, persistence
  queue/latency/errors, content revision/activation.
- Tests: health/metrics endpoints, trace correlation, admin auth/authorization,
  no mutation path.

## W7-J — Loopback multi-client integration

- Deterministic scheduler drives server/client ticks in a controlled order.
- Headless clients use `Client.Runtime` without rendering/UI.
- Scenarios: login -> spawn, movement under latency/loss, combat/death/loot/
  respawn, inventory/equipment/hotbar/shop, party XP, trade commit/cancel/
  disconnect, warp/zone handoff, content change during play, reconnect.
- Assertions: replica matches AOI, no alias leaks, convergence within N ticks,
  persisted state matches, no unhandled exceptions/timeouts.
- Fault injection from W5-E; test transport decorators.

## Acceptance

```bash
dotnet build src/CryBits.Server/CryBits.Server.csproj -c Debug --nologo
dotnet test tests/CryBits.Server.Tests/CryBits.Server.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(server): add fixed tick driver and ingress`
2. `feat(server): add interest management and replication`
3. `feat(server): add keyframe recovery and bandwidth policy`
4. `feat(server): add content agent and activation`
5. `feat(server): add persistence integration and observability`
6. `test(server): add loopback multi-client integration`

Each body references the relevant W7 subpackage.

## Session command sink (ADR-051)

- `ServerIngress` consumes `ISessionCommandSink` (session, channel, sequence,
  payload). It does not edit `Sessions/**` or `Server.Composition/**`; a
  lifecycle change is a W7-B amendment.
- Transport callbacks only enqueue; drain/persistence never run in a callback.
- The `Active` deadline is refreshed by valid activity; timeouts are polled by
  the session supervisor, not by ingress.
- Protocol errors/auth refusals are framed `ProtocolError` messages.

## W7-J entry conditions (from W7-H)

1. **Whole-tick event fan-out.** `EventBuffer` swaps generations per phase, so after
   `SystemGraph.Execute` only the last completed phase's events are readable. The
   composed tick emits only `CommandRejectedEvent`; chat/damage/death/level-up/
   shop/party/trade facts are dropped. W7-J must add an accumulator (a phase
   boundary hook that captures each closed generation) and a fan-out step before
   the persistence pump, emitting to observers in ascending session order.
   Client event UI (W8) must not ship before this.
2. **Production zone/system layout.** `EmptyServerZoneLayout` is the composed
   default, so no session can become `Active`; the canonical component registry
   and system descriptor list exist only in the test harness. W7-J must supply a
   production `IServerZoneLayout` (component registration, system descriptors,
   per-zone factories) and a test that a real zone admits and ticks a player.
3. Keyframe pending state is pruned on disconnect; reuse that sweep pattern for
   any new per-session maps.
