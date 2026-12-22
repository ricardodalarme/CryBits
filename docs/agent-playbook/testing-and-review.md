# Testing and Review

## Gates

Every package runs:

```bash
./eng/gates.sh
```

The gate performs:

1. `dotnet build CryBits.slnx -c Debug`
2. `dotnet test CryBits.slnx -c Debug --no-build`
3. a dependency guard: no target project references `CryBits.Legacy`
4. a source guard: no `SFML`, `Iguina`, or `MemoryPack` in target sources

`ENGINE_FORMAT=1 ./eng/gates.sh` additionally verifies formatting.

## Test requirements by package

| Package area | Required evidence |
|---|---|
| Core | Unit tests for every primitive, known vectors for hashes/RNG, negative-coordinate cases. |
| Content | Construction, validation, catalog determinism, bundle round-trip, golden bytes. |
| Simulation contracts | Unmanaged component assertions, schema uniqueness/size, command validation. |
| Movement | Fixed-seed scenarios, collision edges, path legality, warp rules. |
| ECS | Stale handles, slot reuse, signature changes, write revisions, query order. |
| Scheduler | Cycle detection, ambiguous writers, phase visibility. |
| Systems | Deterministic scenarios with expected state hashes and events. |
| Protocol | Round-trip, golden bytes, malformed input, compatibility. |
| Persistence | Testcontainers PostgreSQL, migrations, concurrent save conflict, crash recovery. |
| Server | Loopback multi-client flow, loss/reorder/delay, no permanent desync. |
| Client | Prediction replay, reconciliation, content switch, interface values and actions without a window. |
| Editors | Workspace undo/redo, validation, publish/rollback, canvas screenshots, Avalonia headless flows. |

## Determinism tests

- Fixed content revision, world seed, tick rate, and command log.
- Same inputs must produce the same state hash on Linux, Windows, and macOS.
- A hash mismatch is a release blocker.
- RNG stream isolation is tested explicitly: consuming Loot must not change Ai.

## Review rubric

Reviewers report:

```
RESULT: PASS | FAIL
Scope: <package id and files>
Blockers:
  - file:line — issue — required fix
Warnings:
  - file:line — issue — suggested fix
Notes:
Evidence:
  - build: pass/fail
  - tests: count and result
  - dependency guard: pass/fail
Verdict: merge | remediate
```

A `BLOCKER` is anything that:

- violates a layer edge or legacy boundary;
- introduces a forbidden package or static mutable state;
- mutates the world outside the ECS write API;
- breaks determinism;
- lets a network callback mutate world/database/content;
- puts database I/O on the tick thread;
- lets an editor mutate live content;
- removes or weakens a test without an accepted reason;
- fails build, tests, or the dependency guard.

## Remediation

- One bounded remediation pass per review.
- The same lane fixes its own blockers.
- Re-review only the changed scope plus the original blockers.
- Record the outcome in `STATUS.md` on main after the merge.
