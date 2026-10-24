# W4-I — AI, Spawning, Ground Items, and Chat

**Branch:** `feat/w4-i-ai-spawning-chat` · **Worktree:** `.slim/worktrees/w4-i-ai-spawning-chat`

## Scope

- `src/CryBits.Simulation/Systems/Ai/**`
- `src/CryBits.Simulation/Systems/Spawning/**`
- `src/CryBits.Simulation/Systems/GroundItems/**`
- `src/CryBits.Simulation/Systems/Chat/**`
- `tests/CryBits.Simulation.Tests/Systems/{Ai,Spawning,GroundItems,Chat}/**`

W4-H must be merged. Do not edit Ecs/Buffers/Scheduling/Contracts/Movement/Content,
the solution, props, packages, docs, or other projects.

## Deterministic entity keys

- NPC/ground-item/effect keys derive from
  `(WorldSeed, ZoneId, Tick, spawn index)`; never `EntityKey.New()` inside a tick
  (ADR-013).
- Keys are stable across a respawn of the same spawn slot; a genuinely new entity
  gets a new key.

## AggroSystem

- Reads `Position`, `Vitals`, `NpcState`, `PlayerProfile`; writes `Aggro`.
- Hostile target within `AggroRangeTiles`; deterministic tie-break: distance,
  then `EntityKey` ordinal.
- Drops aggro on death/out-of-range/zone transfer. No RNG.

## NpcBrainSystem / NpcPathSystem

- Behaviors: Idle, Wander, Aggressive, Flee.
- Wander/flee use `ZoneRandomStreams.For(tick, RandomStream.Ai)`; aggressive uses
  the aggro target.
- Paths from W3-D, capped at `PathFollow.Capacity` (64); blocked/unreachable
  clears the request and records a diagnostic.
- No hidden `_lastTick`; cadence from the declaration.

## NpcRespawnSystem

- Reads `Spawn`, `NpcState`; writes `NpcState`, `Vitals`, `Position`, `Movement`,
  `PathFollow`, `Aggro`.
- At `NpcState.RespawnTick`, restore the NPC at its spawn tile, clear
  aggro/combat/path, reset `NpcState.RespawnTick = 0`, emit
  `EntityRespawnedEvent`.
- Placement respawn override (ADR-026) wins over the definition.
- Never respawn onto an occupied/blocked tile (same rule as player respawn).
- The player death ledger (`Spawn` with `PlayerProfile`) must be skipped.

## GroundItemSystem

- Adds the missing ground-item representation (a W3-A-style unmanaged component
  or an existing component combination; if a new component is required, record
  it as a contract change for the orchestrator instead of inventing it silently).
- Drop/pickup that W4-H rejected become available: drop removes the stack and
  creates the ground entity atomically; pickup validates range/space/stack and
  moves atomically; rejected pickup leaves both sides unchanged.
- Loot uses `RandomStream.Loot`; chance per mille, min/max amounts, no
  off-by-one; despawn tick; no duplication/loss.
- Spatial index reconciled on spawn/despawn.

## ChatSystem

- Validate channel, length (256 bytes), rate limit, mute/ban status.
- Local/global/party/trade/private routing; party/trade mediated by W4-J once it
  lands (leave a documented seam).
- Emit `ChatMessageEvent`; no persistence; strip control characters.
- `ChatChannel.System` is server-only (reject client use as Unauthorized).

## Quality

- Declare phase/reads/writes/order; the graph must accept the plan.
- Integer-only, named RNG streams, no LINQ/allocations in tick, no static state.
- Structural spawn/despawn through `StructuralCommandBuffer`; reconcile
  `ZoneSpatialIndex` after apply.
- `Sequence = 0` rejections are internal and documented.

## Tests

- Aggro selection/tie-break/drop; wander/flee determinism.
- Path planning cap/blocked; respawn on blocked/occupied tile defers.
- Ground item drop/pickup conservation, loot bounds, despawn.
- Chat validation/routing/rate limit/redaction; no control characters.
- Dead NPC can die again after a completed respawn.
- 60-tick fixed-seed scenario hash including NpcState/ZoneTransfer.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add deterministic ai and aggro`
2. `feat(sim): add npc spawning and respawn`
3. `feat(sim): add ground items and chat`
Each body references `Refs: W4-I`.
