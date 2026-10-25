# W10 — Deterministic Verification, Parity, and Cutover

**Branch:** `feat/w10-verification-cutover` · **Worktree:** `.slim/worktrees/w10-verification-cutover`

## Scope

Final verification and legacy removal. This package starts only after the
parity matrix in [`../PARITY.md`](../PARITY.md) is green for the functional
scope.

## W10-B — Determinism CI

Use the existing `tests/CryBits.Simulation.Tests` harness suite (deviation: no separate determinism project; the corpus lives under `Harness/Corpus` and is selected with `--filter "FullyQualifiedName~Harness"`):

- Fixed content revision, world seed, tick rate, and command log.
- Run the same scenario on Linux, Windows, and macOS.
- Compare per-tick `StateHasher` values byte-for-byte.
- Cover movement, combat, loot, AI, spawning, leveling (potion producer), trade, and ground-item expiry.
- Party XP sharing and zone handoff are not exercised (no producer/warp exists yet); W10-C owns them.
- A mismatch is a release blocker; never regenerate the expected hash to pass.
- CI job runs the corpus on all three OSes.

## W10-C — Fault injection

- Transport decorators: drop, duplicate, reorder, delay, disconnect/reconnect,
  MTU fragmentation, slow consumer.
- Loopback multi-client scenarios:
  - login -> character select -> spawn,
  - predicted movement under latency/loss,
  - combat -> death -> loot -> respawn,
  - inventory/equipment/hotbar/shop,
  - party invite/accept/leave/XP split,
  - trade offer/confirm/commit/cancel/disconnect,
  - warp/zone handoff,
  - content revision change during play,
  - disconnect/reconnect.
- Assertions:
  - client replica matches server AOI state,
  - no alias leaks,
  - no permanent desync after loss,
  - convergence within N ticks,
  - persisted character state matches,
  - no unhandled exceptions/timeouts.

## W10-D — Benchmarks

`tests/CryBits.Benchmarks` (BenchmarkDotNet):

- ECS create/destroy/query/write.
- Movement/combat system tick.
- Snapshot encode/decode and fragmentation.
- Map scene build and cache hit.
- Content compile and bundle read.
- Tick budget at 30 Hz with representative entity counts.
- CI thresholds: fail on a material regression against the checked-in baseline.

## W10-E — Parity sign-off

- Map every functional area in `PARITY.md` to a passing target scenario.
- Run the legacy engine as the reference for behavior that is not specified:
  movement speed, combat formulas, loot chances, shop prices, party/trade rules.
- Document intentional behavior changes (fixed bugs) before sign-off.
- No legacy deletion until the parity matrix is green and reviewed by `@oracle`.

## W10-F — Legacy removal

- Delete `src/legacy/**` and `CryBits.Legacy.*` from the solution.
- Remove SFML, Iguina, MemoryPack, linq2db, LiteNetLib packages.
- Remove the legacy `Build/` output layout; all projects use `artifacts/`.
- Update `.github/workflows/build.yml` to build only the target solution.
- Update `README.md`, docs, and the architecture audit's status.
- Run the architecture and dependency guards to prove zero legacy references.
- Keep a tagged archive/branch for the legacy engine if needed.

## W10-G — Release pipeline

- `dotnet publish` per RID:
  - `server/<rid>`,
  - `client/<rid>`,
  - `offline/<rid>`,
  - `editors/<rid>`.
- Verify isolated closures:
  - client contains no server/simulation/persistence assemblies,
  - editors contain no server/protocol/net/simulation/persistence,
  - server contains no client UI/renderer,
  - offline contains both client and server composition by design.
- Content bundle and asset packaging with hashes.
- Version stamping from git, deterministic builds, lock files, SBOM.
- Smoke tests: server health, client launch to menu, offline launch, editor
  shell.

## Acceptance

```bash
dotnet build CryBits.slnx -c Debug --nologo
dotnet test CryBits.slnx -c Debug --no-build --nologo
dotnet test tests/CryBits.Simulation.Tests -c Release --filter "FullyQualifiedName~Harness"
dotnet run --project tests/CryBits.Benchmarks -c Release
dotnet publish src/CryBits.Server.Host -c Release -r linux-x64
# repeat for client/offline/editors and verify closure contents
```

- Determinism hashes match on all three OSes.
- Fault-injection suite passes.
- Benchmarks within budget.
- Parity matrix green and Oracle-approved.
- Zero legacy references/packages.
- Release closures isolated.

## Commits

1. `test(determinism): add cross-platform replay corpus`
2. `test(integration): add fault injection and loopback scenarios`
3. `perf(bench): add engine benchmarks and budgets`
4. `refactor(legacy): remove the pre-rewrite engine`
5. `ci(release): add per-rid publish and closure checks`

Each body references the relevant W10 subpackage.
