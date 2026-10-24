# W4-G — Movement, Combat, Vitals, Progression, and Death Systems

**Branch:** `feat/w4-g-core-systems` · **Worktree:** `.slim/worktrees/w4-g-core-systems`

## Scope

- `src/CryBits.Simulation/Systems/Movement/**`
- `src/CryBits.Simulation/Systems/Combat/**`
- `src/CryBits.Simulation/Systems/Vitals/**`
- `src/CryBits.Simulation/Systems/Progression/**`
- `src/CryBits.Simulation/Systems/Death/**`
- `tests/CryBits.Simulation.Tests/Systems/Core/**`

W4-F must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## System declarations

Every system declares its phase, reads, writes, and ordering. Suggested plan:

| Phase | Systems |
|---|---|
| `PreSimulation` | `NpcPathSystem` (later W4-I), `AggroSystem` (later W4-I) |
| `Simulation` | `MovementSystem`, `CombatSystem`, `VitalsRegenSystem` |
| `PostSimulation` | `LevelingSystem`, `DeathSystem` |
| `Replication` | snapshot builder (W7-F) |

Rules:

- Commands are requests; systems validate and reject with
  `CommandRejectedEvent`.
- Events are facts; same-phase visibility is explicit, never incidental.
- All RNG comes from named streams:
  - Combat crit: `RandomStream.Combat`
  - Loot: `RandomStream.Loot` (W4-I)
  - AI: `RandomStream.Ai` (W4-I)
- No `_lastTick` fields. Use `TickContext`.
- No direct repository, protocol, or network access.

## MovementSystem

Reads: `Position`, `Movement`, `PathFollow`.
Writes: `Position`, `Movement`, `PathFollow`.

- Applies validated `MoveCommand` requests from the command buffer.
- Uses `MovementKernel` (W3-C) for one tile step and speed integration.
- Checks static collision (content) and dynamic occupancy (spatial index),
  ignoring the mover itself.
- Updates `Position.Map/Tile/World/Facing` through a write scope.
- Updates `ZoneSpatialIndex` on chunk/tile change.
- Emits `EntityMovedEvent` on arrival and `EntityWarpedEvent` when the
  destination has a warp. Zone handoff is W4-J.
- A blocked or invalid move leaves state unchanged and emits
  `CommandRejectedEvent`.
- Path follow: consume one step per tick until complete; a blocked step clears
  the path and emits a rejection/diagnostic.
- Does not read wall clock. Movement is tick-based.

## CombatSystem

Reads: `Position`, `Vitals`, `Combat`, `Progression`, `NpcState`.
Writes: `Vitals`, `Combat`.

- Process `AttackCommand` requests in sequence.
- Validate: actor alive, target alive/visible/in range, cooldown elapsed,
  target not self.
- Damage: integer formula from `GameRules.Combat`:
  `raw = BaseDamage + attackerStrength * StrengthScale / 1000`,
  `mitigated = max(1, raw - defenderEndurance * DefenseScale / 1000)`,
  `crit = rng.NextBool(CriticalChancePerMille, 1000)`,
  `damage = crit ? mitigated * CriticalMultiplierPerMille / 1000 : mitigated`.
- Clamp vitals to `[0, MaxHp]`.
- Set `Combat.LastAttackTick` and `CooldownTicks`.
- Emit `DamageDealtEvent` with amount/critical.
- If lethal, do not resolve death here; `DeathSystem` in PostSimulation owns it.
- No damage to a dead target; no cooldown reset on rejected attacks.

## VitalsRegenSystem

Reads: `Vitals`, `PlayerProfile`, `NpcState`.
Writes: `Vitals`.

- Every `RegenIntervalTicks`, add `HpPerRegen`/`MpPerRegen` up to max.
- No regen while dead (`Hp <= 0`) or during a trade/zone transfer (flags from
  the domain state).
- No regen for NPCs unless `NpcDefinition` opts in later.
- Deterministic and tick-based.

## LevelingSystem

Reads: `Progression`, `Vitals`, `PlayerProfile`.
Writes: `Progression`, `Vitals`.

- Award XP from `ExperienceAwardedEvent` (or a direct command in v1).
- Party sharing is W4-J; in v1 the killer receives the full award.
- XP threshold from `GameRules.ProgressionRules.ExperienceForLevel(level)`.
- On level-up: increment level, add `StatPointsPerLevel`, recompute max vitals
  from class base + allocated stats + equipment (equipment is W4-H; use base in
  v1), clamp current vitals, emit `LevelUpEvent`.
- Saturating XP arithmetic; never overflow `long`.
- Max level is enforced.

## DeathSystem

Reads: `Vitals`, `Position`, `PlayerProfile`, `NpcState`, `Spawn`.
Writes: `Vitals`, `Combat`, `Aggro`, `Position`, `Movement`, `PathFollow`,
`ZoneTransfer`.

- Runs in `PostSimulation` after damage.
- If `Hp == 0` and not already dead:
  - clear combat/aggro/path,
  - emit `EntityDiedEvent`,
  - set respawn tick (`PlayerProfile` spawn point or `Spawn.RespawnAtTick`),
  - leave the entity in place but marked dead (no `MapLoadingTag`).
- At the respawn tick:
  - restore vitals to max,
  - move to the spawn point,
  - clear the dead flag,
  - emit `EntityRespawnedEvent`.
- NPC respawn is W4-I; this system handles players and the shared lifecycle.
- No host-side clearing of tags; the state transition is complete in the tick.

## Tests

- Fixed-seed scenarios for movement, combat, crit/no-crit, death, respawn,
  regen, level-up, and max-level.
- State hashes for a 60-tick scenario with a fixed content snapshot.
- Blocked move, out-of-range attack, cooldown rejection, dead-target rejection.
- Warp emission and no state corruption.
- Damage boundaries: minimum 1, max clamp, crit multiplier, high defense.
- XP boundary: exactly threshold, overflow saturation, max level.
- Regen interval boundaries.
- Death clears aggro/combat/path; respawn restores position/vitals.
- Event order and counts.
- No system reads `DateTime`/`Random`; code inspection.
- Spatial index updated after movement; no stale occupancy.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add movement and combat systems`
2. `feat(sim): add vitals regen and leveling systems`
3. `feat(sim): add death and respawn lifecycle`

Each body references `Refs: W4-G`.


## Movement integration contract (from W3-C/D review)

- Call the map-aware `MovementKernel.Advance(map, ...)`; the three-argument
  overload never reports warps.
- Maintain a per-zone destination claim table. Two movers must not arrive on the
  same tile; revalidate the destination on the completing tick and pause/bump on
  conflict. The kernel validates only at `Start`.
- A path may exceed `PathFollow.Capacity` (64). Either cap the pathfinder to 64
  steps or repath/truncate before packing. Never call `WithPath` with >64.
- Alias the component type as `MovementComponent` inside
  `CryBits.Simulation.*`; the `CryBits.Simulation.Movement` namespace shadows it.
- A published map with a missing chunk treats the tile as blocked. Document this
  policy in content/AI diagnostics.
- Warp mirrors are materialized by W2-F; until then the kernel's warp path has no
  producer. W4-G must use the mirror once the compiler lands.
- `MovementSnapshot` omits `Destination`/`SpeedUnitsPerTick`; the client derives
  them from position/direction/mode/rules.

## W4-F buffer integration notes

- `BuffersPhaseBoundary.BeginTick()` clears rejection facts only. Call it
  exactly once at tick start; calling it after a phase recorded facts discards
  that tick's rejections. It does not start events/phases/commands.
- `Reset()` clears commands and both event generations for the abort path.
- Structural `Spawn`/`AddComponent<Position>` is not indexed automatically:
  reconcile `ZoneSpatialIndex` after the boundary apply (add on spawn/position
  add, remove on destroy/position remove) or `Validate` throws.
- In-batch duplicate spawn keys are rejected as `DuplicateKey`; cross-tick
  uniqueness is the spawner's obligation.
- Component removal by id resolves through `ComponentSchemaCatalog`; a new
  component needs a remover entry (guarded by a catalog test).
- Rejections accumulate for the whole tick; read `Structural.Rejections`
  before the next tick's `BeginTick`.
