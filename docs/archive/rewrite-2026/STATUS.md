# Implementation Status

> Live ledger. Updated only on `main` after a work package is integrated.
> Last updated: 2026-10-23.

## Legend

| Status | Meaning |
|---|---|
| `MERGED` | On `main`, gated, reviewed. |
| `READY` | Dependencies merged; can start now. |
| `IN_PROGRESS` | A lane is active. |
| `REVIEW` | Lane complete; review or integration pending. |
| `BLOCKED` | Waiting on a dependency. |
| `TODO` | Not started, dependencies not yet satisfied. |
| `CANCELLED` | Intentionally dropped (record why). |

## Wave 1 — Foundations

| ID | Status | Owner / lane | Evidence |
|---|---|---|---|
| W0-1 | `MERGED` | orchestrator | `6bf15334` |
| W0-2 | `MERGED` | orchestrator | `f3c40be4`; legacy build green |
| W0-3 | `MERGED` | orchestrator | artifacts output; strict target props |
| W0-4 | `MERGED` | orchestrator | `eng/lane-*.sh`, `eng/gates.sh` |
| W0-5 | `MERGED` | orchestrator | `.github/workflows/build.yml` matrix |
| W0-6 | `MERGED` | orchestrator | this directory |
| W0-7 | `MERGED` | orchestrator | `AGENTS.md`, `docs/agent-playbook/`, rewritten skills/agents |
| W1-A | `MERGED` | `feat/w1-a-core-identity` | `51b9aacc`; 310 tests; Oracle PASS (2 reviews) |
| W1-B | `MERGED` | `feat/w1-b-core-determinism` | `7bc23f66`; 591 tests; Oracle PASS (2 reviews) |
| W1-C | `MERGED` | `@oracle` | W1-A/W1-B gates passed |

## Full ledger

| ID | Status | Depends | Notes |
|---|---|---|---|
| W1-A | `MERGED` | W0-3 | `51b9aacc`; identity, math, time. |
| W1-B | `MERGED` | W1-A | `7bc23f66`; determinism, collections, results, hashing, diagnostics. |
| W1-C | `MERGED` | W1-B | Oracle gate passed for W1-A/W1-B. |
| W2-A | `MERGED` | W1-B | `34397891`; definitions, assets, rules, localization, catalogs. |
| W2-B | `MERGED` | W2-A | `7c0b22f8`; map/chunk model after hardening. |
| W2-C | `MERGED` | W2-A, W2-B | `b0859eba`; immutable content snapshot. |
| W2-D | `MERGED` | W2-C | `b3db3fab`; validation rules after palette/animation/manifest hardening. |
| W2-E | `MERGED` | W2-C | `065ab7f4`; deterministic content bundle. |
| W2-F | `MERGED` | W2-E, W2-D | `cc5a0204`; compiler, assets, deterministic bundle, flag-safe chunks. |
| W2-G | `MERGED` | W2-F | `99b79b18`; workspace edits/diff/merge/validation. |
| W2-H | `MERGED` | W2-G | `3ba63476`; content store, gRPC service, client, CLI. Postgres CI gate before release. |
| W2-I | `MERGED` | W2-H | Delivered in the W2-H lane (client + CLI). |
| W3-A | `MERGED` | W1-B, W2-A | `4235597a`; 16 component contracts + schema catalog. |
| W3-B | `MERGED` | W3-A | `9acce69e`; commands/events/snapshot contracts. |
| W3-C | `MERGED` | W3-B, W2-B | `8efc305d`; deterministic movement kernel. |
| W3-D | `MERGED` | W3-C | `8efc305d`; deterministic A* pathfinding. |
| W3-E | `MERGED` | W3-D | Covered by W3-C/D tests; harness replay remains W4-L. |
| W4-A | `MERGED` | W3-A | `3c9ac485`; ECS entity table/columns/queries. |
| W4-B | `MERGED` | W4-A | Covered by the W4-A lane (`3c9ac485`); sparse-set columns + scoped writes. |
| W4-C | `MERGED` | W4-B | Covered by the W4-A lane (`3c9ac485`); queries + change sets. |
| W4-D | `MERGED` | W4-C | `44b4fd62`; zones/spatial/journal. |
| W4-E | `MERGED` | W4-D | `2356595b`; system graph/scheduler + journal abort/watermark. |
| W4-F | `MERGED` | W4-E | `bbd1b956`; typed buffers, structural commands, scheduler boundary. |
| W4-G | `MERGED` | W4-F | `2b493432`; movement/combat/vitals/leveling/death. |
| W4-H | `MERGED` | W4-G | `d837c684`; inventory/equipment/hotbar/shops with ADR-045 derivation. |
| W4-I | `MERGED` | W4-H | `94d42987`; AI/spawning/ground items/chat + component 17. |
| W4-J | `MERGED` | W4-I | `5e17fb25`; zone-scoped party/trade with reservations and recycling. |
| W4-K | `MERGED` | W4-J | Character snapshot extraction with cadence/ZoneId/diagnostics. |
| W4-L | `MERGED` | W4-K | `1810bd1d`; deterministic harness, replay, invariants. |
| W5-A | `MERGED` | W1-B | `9c190610`; schema parser/validator/canonicalizer. |
| W5-B | `MERGED` | W5-A | `0cb98d60`; wire generator with structs/hash32. |
| W5-C | `MERGED` | W5-B | `7aab1fd8`; framing/versioning/handshake + first .cbs build. |
| W5-C2 | `MERGED` | W5-C | `828715aa`; terminal rejection, option validation, channel policy. |
| W5-D | `MERGED` | W5-C, W3-B | `5eaf2d6f`; snapshot/delta/fragmentation/keyframe codecs. |
| W5-E | `MERGED` | W1-B | `a1721843`; transport contracts and deterministic loopback. |
| W5-F | `MERGED` | W5-E, W5-C | `0b62611f`; QUIC transport with coalesced reliable snapshots. |
| W5-G | `READY` | W5-F | Protocol/transport integration tests. |
| W5-H | `MERGED` | W5-C, W3-B | `c861834c`; gameplay command/event/keyframe wire + payload encoder. Server decode adapter deferred (ADR-056). |
| W6-A | `MERGED` | W1-B, W2-A | `bb6b50b1`; durable models/repositories/outbox contracts. |
| W6-B | `MERGED` | W6-A | `617e27fe`; EF Core model/providers/migrations/workers. |
| W6-C | `MERGED` | W6-B | Covered by W6-B repositories/outbox/workers. |
| W6-D | `MERGED` | W6-C | Covered by W6-B SQLite/Postgres tests; Docker gate before W7-H. |
| W7-A | `MERGED` | W2-H, W5-F, W6-C | `35c55c11`; options, composition, sessions, auth, characters, host. |
| W7-B | `MERGED` | W7-A | Delivered in the W7-A lane (session actors + command/frame seams). |
| W7-C | `MERGED` | W7-B, W6-C | Delivered in the W7-A lane (Argon2id auth + characters). |
| W7-D | `MERGED` | W7-C | `5b092cba`; fixed tick, ingress, persistence boundary. |
| W7-E | `MERGED` | W7-D | `302ebe48`; chunk interest, retired aliases, observer-state handoff. |
| W7-F | `MERGED` | W7-E, W5-D, W5-H | `a3196b27`; body codec, snapshots/keyframes, cached-keyframe replay, decode adapter, events. |
| W7-G | `BLOCKED` | W7-F, W2-H | Content agent. |
| W7-H | `READY` | W7-D | Tick persistence boundary merged; composition wiring remains. |
| W7-I | `BLOCKED` | W7-H | Admin/observability. |
| W7-J | `MERGED` | W7-H | `bf00f674`; whole-tick event fan-out, production zone layout, multi-client convergence, fail-closed chat. |
| W7-K | `IN_PROGRESS` | W7-A, W7-H | `feat/w7-k-handshake-wiring`; server handshake + character spawn producer. |
| W8-A | `MERGED` | W5-D, W3-C | `2682abec`; replica/runtime/prediction/event streams. |
| W8-B | `MERGED` | W8-A, W5-C | Delivered in the W8-A lane (runtime, cache, session). |
| W8-C | `MERGED` | W8-B, W3-C | Delivered in the W8-A lane (prediction/reconciliation). |
| W8-D | `MERGED` | W8-A | `f0aefcd8`; draw lists, camera, scene builder, MonoGame/Skia backends. |
| W8-E | `MERGED` | W8-D | Delivered in the W8-D lane (MonoGame + Skia backends). |
| W8-F | `MERGED` | W8-B | `b257b991`; audio pools/backend, action maps, neutral input. |
| W8-G | `MERGED` | W8-C, W8-D | `0abef853`; typed HUD, Avalonia screens, focus routing, viewport seam. |
| W8-H | `BLOCKED` | W8-G, W7-A | Client/offline hosts. |
| W8-I | `IN_PROGRESS` | W8-H | `feat/w8-i-headless-tests`; headless client/UI flows. |
| W9-A | `MERGED` | W2-G, W2-H, W8-G | `96e3c216`; editor shell, workspace session, validation, publish. |
| W9-B | `BLOCKED` | W9-A, W2-B | Map editor/Skia. |
| W9-C | `BLOCKED` | W9-A, W2-A | Definition/tileset editors. |
| W9-D | `IN_PROGRESS` | W9-A, W8-G | `feat/w9-de-hud-theme-localization`; HUD/theme editors. |
| W9-E | `IN_PROGRESS` | W9-C | Same lane; localization editor + validation workflows. |
| W9-F | `BLOCKED` | W9-E, W2-H | Publish UI. |
| W9-G | `BLOCKED` | W9-F | Editor verification. |
| W10-A | `MERGED` | W1-A | `5ba2372d`; project DAG, forbidden deps, solution membership. |
| W10-B | `MERGED` | W4-L | `8259b447`; canonical corpus `2e32c261…` + three-OS determinism CI. |
| W10-C | `BLOCKED` | W5-G, W7-J | Fault injection. |
| W10-D | `BLOCKED` | W4-L, W7-F | Benchmarks. |
| W10-E | `BLOCKED` | W7-J, W8-I, W9-G | Parity matrix. |
| W10-F | `BLOCKED` | W10-E | Legacy removal. |
| W10-G | `BLOCKED` | W10-F | Release pipeline. |

## Known flaky test (blocking integrations)

`CryBits.Client.Host.Tests.OfflineLoopbackTests.Offline_session_reaches_active_and_persists_a_move`
passes in isolation (3/3) but intermittently times out under full-suite load ("The character row
was never advanced by a persisted snapshot"), even with a 10 s bounded re-read. The cooperative drain
flush is not completing while the suite is saturated. Fix approach: make the offline bootstrap/host
pump deterministic (drive the embedded tick and drain explicitly, or await the persistence flush
rather than relying on `StopAsync` timing), then re-run the full gate. This flake failed the
post-merge gates for W8-H and W9-C; both are merged and green in isolation.

## Hand-off (unmerged)

- `feat/w7-j-integration` @ `edce6a10`: W7-J event fan-out + production zone layout + convergence,
  plus party/trade fail-closed chat. In-lane gates green (4711). Rebase onto `main`, re-run gates,
  targeted re-verify the chat fix, then merge.
- Remaining packages: W8-I (headless client), W9-D/E, W7-K (server handshake + spawn producer),
  W7-I (admin/observability + party-changed/global-chat/rejection ownership), W10-C/D/E.

## Toolchain

- .NET SDK **11.0.101** (GA) pinned in `global.json` (`allowPrerelease: false`), upgraded 2026-12-22.
- Package graph refreshed to latest compatible releases (see ADR-060).
