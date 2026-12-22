# W4-J/K/L — Party, Trade, Character Snapshots, and Harness

**Branch:** `feat/w4-jkl-domains-harness` · **Worktree:** `.slim/worktrees/w4-jkl-domains-harness`

## Scope

- `src/CryBits.Simulation/Domain/Party/**`
- `src/CryBits.Simulation/Domain/Trade/**`
- `src/CryBits.Simulation/Snapshots/CharacterSnapshotSystem.cs`
- `src/CryBits.Simulation.Harness/**`
- `tests/CryBits.Simulation.Tests/{Domain,Harness}/**`

W4-I must be merged. Do not edit Ecs/Buffers/Scheduling/Contracts/Movement/Content,
the solution, props, packages, docs, or other projects.

## PartyRegistry (WorldCoordinator)

- `PartyId`, leader `EntityKey`, members `EntityKey[]`, invites.
- Invite/accept/leave/kick/disband/leader-change; size limit from `GameRules`;
  deterministic invite expiry.
- Cross-zone by `EntityKey`, never `EntityHandle`.
- Membership durability through an `IPartyStore` port implemented by the server.
- XP split reads the registry directly (no `XpShareComponent`, no recursive
  intents); each eligible member gets an equal share of the award.
- Leader offline past a grace period dissolves the party.

## TradeRegistry (WorldCoordinator)

- Participants, offers, confirmations, reservations, state machine
  (`Inviting`, `Offering`, `Confirmed`, `Committing`, `Committed`, `Cancelled`).
- Offers reserve inventory slots at offer time; reserved slots cannot be
  moved/dropped/sold/equipped (the W4-H `IInventoryReservationQuery`).
- Commit verifies reservations, transfers stacks, journals through an
  `ITradeJournal` port, clears reservations, emits `TradeCommittedEvent`.
- If the journal write fails the trade is not committed; items stay reserved or
  the trade cancels with a clear error.
- Cancel on disconnect/zone-transfer failure/restart; conservation mandatory.

## Character snapshots

- `CharacterSnapshotSystem` at the end of the tick reads Position,
  PlayerProfile, Appearance, Vitals, Progression, Inventory, Equipment, Hotbar,
  ZoneTransfer.
- Builds an immutable snapshot contract with content revision and schema
  version; enqueues to an `ICharacterSnapshotSink` port (server implements
  persistence). No Persistence/Protocol reference in Simulation.
- Missing required component = invariant failure: log, keep last known good,
  mark session degraded; never silently skip.

## Harness

- `HarnessWorld` runs the real Simulation + Movement with a fixture
  `ContentSnapshot`, fixed `WorldSeed`, virtual clock.
- Scenario DSL + replay record (content revision, seed, schema hashes, config,
  command log, expected per-tick state hashes).
- Per-tick invariants: valid handles/keys, no dangling references, spatial index
  matches positions, inventory/trade conservation, party consistency, one zone
  per entity, required archetype components, content refs resolve.
- `StateHasher` canonical iteration (ascending entity index, sorted component
  ids, field-wise, no padding).
- Tests: same scenario twice identical hashes; replay; injected invariant
  failure; cross-OS corpus hook for W10-B.

## Acceptance

```bash
dotnet build src/CryBits.Simulation/CryBits.Simulation.csproj -c Debug --nologo
dotnet build src/CryBits.Simulation.Harness/CryBits.Simulation.Harness.csproj -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(sim): add party registry and xp sharing`
2. `feat(sim): add trade reservations and commit`
3. `feat(sim): add character snapshot extraction`
4. `feat(sim): add deterministic harness and invariants`
Each body references `Refs: W4-J`, `W4-K`, or `W4-L`.
