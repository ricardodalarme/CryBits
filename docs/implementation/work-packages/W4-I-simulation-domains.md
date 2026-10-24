> **Superseded by** `W4-I-ai-spawning-chat.md` and `W4-JKL-domains-harness.md`.
> Kept as background; do not implement this file as one lane.

# W4-I/J/K/L — AI, Spawning, Chat, Party, Trade, Character Snapshots, Harness

**Branch:** `feat/w4-i-simulation-domains` · **Worktree:** `.slim/worktrees/w4-i-simulation-domains`

## Scope

- `src/CryBits.Simulation/Systems/Ai/**`
- `src/CryBits.Simulation/Systems/Spawning/**`
- `src/CryBits.Simulation/Systems/Chat/**`
- `src/CryBits.Simulation/Domain/Party/**`
- `src/CryBits.Simulation/Domain/Trade/**`
- `src/CryBits.Simulation/Snapshots/CharacterSnapshotSystem.cs`
- `src/CryBits.Simulation.Harness/**`
- `tests/CryBits.Simulation.Tests/Systems/**`
- `tests/CryBits.Simulation.Tests/Domain/**`
- `tests/CryBits.Simulation.Tests/Harness/**`

W4-H must be merged first. Do not edit the solution, props, packages, docs, or
other projects. `Simulation` must not reference Server, Persistence, Protocol,
Net, Rendering, or UI. Snapshot extraction uses a port implemented by Server.

## W4-I — AI, spawning, chat

### Deterministic entity keys

- NPC/ground-item/effect keys are derived from
  `(WorldSeed, ZoneId, Tick, spawn index)`; never `EntityKey.New()` inside a
  tick (ADR-013).
- Spawn keys are stable across respawns if the spawn slot is the same; a new
  key is used for a truly new entity.

### AggroSystem

- Reads `Position`, `Vitals`, `NpcState`, `PlayerProfile`.
- Writes `Aggro`.
- Selects a hostile target within `AggroRangeTiles`; deterministic tie-break:
  distance, then `EntityKey` ordinal.
- Drops aggro on death/out-of-range/zone transfer.
- No RNG for target selection.

### NpcBrainSystem

- Reads `NpcState`, `Aggro`, `PathFollow`, `Position`.
- Writes `PathFollow`, `NpcState`.
- Behaviors: `Idle`, `Wander`, `Aggressive`, `Flee`.
- Wander/flee use `RandomStream.Ai`; aggressive uses the current aggro target.
- Paths are produced by W3-D and validated by `MovementKernel`.
- No hidden `_lastTick`; cadence from the system declaration.

### NpcPathSystem

- Plans a path when the brain requests one; writes `PathFollow`.
- A blocked/unreachable path clears the request and logs a diagnostic.
- Path length is bounded; no unbounded A*.

### NpcRespawnSystem

- Reads `Spawn`, `NpcState`.
- Writes `NpcState`, `Vitals`, `Position`, `Movement`, `PathFollow`, `Aggro`.
- At `RespawnAtTick`, resets the NPC at its spawn tile, restores vitals, clears
  aggro/combat/path, and emits `EntityRespawnedEvent`.
- Placement respawn override (ADR-026) wins over the definition.

### GroundItemSystem

- Reads `NpcState`, `Vitals`, `Position`, `InventoryState`.
- Writes spawns/despawns of ground items, `InventoryState` on pickup.
- Loot uses `RandomStream.Loot`; chance per mille; min/max amounts; no
  off-by-one.
- Ground items have a despawn tick; pickup validates range, inventory space,
  and stack limits; atomic move.
- No item duplication/loss on rejected pickup.

### ChatSystem

- Validates channel, message length, rate limit, mute/ban status.
- Local/global/party/trade/private routing.
- Emits `ChatMessageEvent`; no persistence.
- No HTML/control characters; normalize whitespace.
- Party/trade channel delivery is mediated by W4-J registries.

## W4-J — Party and trade

### PartyRegistry (WorldCoordinator)

- `PartyId`, leader `EntityKey`, members `EntityKey[]`, invites.
- Commands: invite/accept/leave/kick/disband/leader-change.
- Membership is durable through a `IPartyStore` port implemented by Server;
  simulation owns the runtime aggregate.
- Cross-zone by `EntityKey`, not `EntityHandle`.
- XP split reads the registry directly; no `XpShareComponent` or recursive
  intents.
- Party size limit from `GameRules`; deterministic invite expiry.

### TradeRegistry (WorldCoordinator)

- `TradeSession`: participants, offers, confirmations, reservations, state.
- Offers reserve inventory slots at offer time; reserved slots cannot be
  moved/dropped/sold/equipped.
- States: `Inviting`, `Offering`, `Confirmed`, `Committing`, `Committed`,
  `Cancelled`.
- Commit is atomic in `GlobalDomain`: verify reservations, transfer stacks,
  journal the commit through an `ITradeJournal` port, clear reservations, emit
  `TradeCommittedEvent`.
- If the journal write fails, the trade is not committed; items remain reserved
  or the trade is cancelled with a clear error.
- Cancel on disconnect, zone-transfer failure, or server restart.
- No item duplication/loss; conservation tests are mandatory.

## W4-K — Character snapshots

- `CharacterSnapshotSystem` runs at the end of the tick.
- Reads the required player components: `Position`, `PlayerProfile`,
  `Appearance`, `Vitals`, `Progression`, `InventoryState`, `EquipmentState`,
  `HotbarState`, `ZoneTransfer`.
- Builds an immutable `CharacterSnapshot` contract with content revision and
  schema version.
- Missing required component = invariant failure: log, keep last known good,
  mark session degraded; never silently skip.
- Enqueues to `ICharacterSnapshotSink` (port; Server implements persistence).
- No Persistence/PROTOCOL reference in Simulation.
- Tests: round-trip, missing component, schema/content revision, queue
  backpressure policy.

## W4-L — Deterministic harness

- `HarnessWorld` runs the real `Simulation` and `Simulation.Movement`.
- Fixture `ContentSnapshot`, fixed `WorldSeed`, virtual `TickClock`.
- Scenario DSL (C# first; JSON/YAML optional) with scheduled commands.
- Replay record: content revision, world seed, schema hashes, config, command
  log, expected per-tick state hashes.
- Invariants every tick:
  - alive entities have valid handles/keys,
  - no component references a dead entity,
  - spatial index matches positions,
  - inventory totals conserved,
  - trade reservations consistent,
  - party membership consistent,
  - no entity in two zones,
  - required components for archetypes,
  - content references resolve.
- `StateHasher` canonical iteration: ascending entity index, sorted component
  ids, field-wise values (no padding).
- Tests: same scenario twice -> identical hashes; replay; invariant failure
  injection; cross-OS determinism corpus (W10-B).

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet build src/CryBits.Simulation.Harness/CryBits.Simulation.Harness.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add deterministic ai and spawning`
2. `feat(sim): add chat and party domains`
3. `feat(sim): add trade reservations and commit`
4. `feat(sim): add character snapshot extraction`
5. `feat(sim): add deterministic harness and invariants`

Each body references `Refs: W4-I`, `W4-J`, `W4-K`, or `W4-L`.
