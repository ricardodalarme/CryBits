# Architecture Rules

> This page describes the **current** 37-project code, which is what the architecture
> tests enforce. The target is in [`docs/architecture`](../architecture/README.md). Both
> move together in epic E10.

## Layers and allowed references

A project may reference only projects in its own layer or lower layers. The
composition roots are the only exception: they may reference every layer they
compose.

| Layer | Projects | May reference |
|---|---|---|
| 0 Foundation | `Core` | — |
| 0 Foundation | `Content` | `Core` |
| 0 Foundation | `Content.Format` | `Core`, `Content` |
| 0 Foundation | `Protocol` | `Core` |
| 0 Foundation | `Net` | `Core` |
| 1 Content tooling | `Content.Compiler`, `Content.Workspace`, `Content.Store`, `Content.Service.Contracts`, `Content.Client`, `Content.Service`, `Content.Cli` | foundation + content tooling below them |
| 2 Simulation | `Simulation.Contracts` | `Core`, `Content` |
| 2 Simulation | `Simulation.Movement` | `Core`, `Content`, `Simulation.Contracts` |
| 2 Simulation | `Simulation` | `Core`, `Content`, `Simulation.Contracts`, `Simulation.Movement` |
| 2 Simulation | `Simulation.Harness` | simulation + foundation |
| 3 Persistence | `Persistence` | `Core`, `Content` |
| 3 Persistence | `Persistence.EntityFrameworkCore` | `Core`, `Content`, `Persistence` |
| 4 Server | `Server` | server-layer + `Core`, `Content`, `Content.Store`, `Protocol`, `Net`, `Simulation*`, `Persistence` |
| 4 Server | `Server.Composition` | all server-layer projects + EF provider |
| 4 Server | `Server.Host` | `Server.Composition` |
| 5 Client | `Presentation` | `Core`, `Content` |
| 5 Client | `Client.Runtime` | foundation + `Simulation.Contracts`, `Simulation.Movement`, `Presentation`, `Audio`, `Input` |
| 5 Client | `Rendering`, `Rendering.MonoGame`, `Rendering.Skia`, `Audio`, `Audio.MonoGame`, `Input`, `UI` | presentation/foundation |
| 5 Client | `Client.UI`, `Client.Composition`, `Client.Host`, `Offline.Host` | client-layer below them |
| 6 Editors | `Editors` | foundation, content tooling (`Content.*`, incl. `Content.Service.Contracts`), `UI`, `Rendering.Skia`, `Simulation.Harness` |
| 7 Verification | `Testing`, `Tests.*`, `Benchmarks` | everything they test |

## Forbidden edges

- `Simulation → Protocol | Net | Persistence | Rendering | UI | Content.Format`
- `Client.Runtime → Simulation` (the server ECS)
- `Editors → Server | Protocol | Net | Simulation | Persistence`
- `Content →` any serialization library, file I/O, JSON, database, or logging
- Any target project → `src/legacy/**` or `CryBits.Legacy.*`
- Any product assembly → `InternalsVisibleTo`

These are enforced by `tests/CryBits.Tests.Architecture` as the packages land.

## Non-negotiable invariants

1. No serialization attributes or wire types in `Content` or `Simulation`.
2. Simulation is headless and deterministic.
3. Client never runs the server ECS.
4. No product `InternalsVisibleTo`.
5. All world mutation through the ECS write API.
6. Every write bumps a revision and marks dirty; structural changes update
   signatures.
7. Components are immutable unmanaged structs.
8. No `Random.Shared`, wall clock, or floating point in authoritative simulation.
9. Every system declares phase, reads, writes, and ordering.
10. Commands are requests; events are facts; visibility is phase-explicit.
11. Network callbacks enqueue only; they never mutate world/database/content.
12. `EntityKey` is stable, `EntityHandle` is generational, `WireEntityId` is
    session-scoped, and there are no default sentinels.
13. Snapshots are baseline/delta with a journal; keyframe recovery exists.
14. Interest is per zone and per observer; no global spatial grid.
15. Content is immutable, validated, revisioned, and atomically activated.
16. Character saves cannot silently skip required state.
17. Database I/O never runs on the tick thread.
18. Clients never write content, maps, or server data.
19. The game's interface is Gum inside MonoGame (ADR-077); the editor's is Avalonia.
    World rendering goes through `Rendering`: MonoGame in the game, Skia in the editor
    (ADR-062).
20. No shared build output folder.
21. Protocol, content format, component schema, and state schema are generated
    from one source of truth and versioned.
22. Every boundary has a test; every critical flow has a deterministic harness
    test.
23. `main` stays green; integration is rebase + fast-forward.

## Reviewer checklist

A ticket fails review if any answer is "no":

- Does the project reference set match the allowed layer edges?
- Is every new public type immutable where it represents state or content?
- Are components `unmanaged` and free of managed references?
- Is every world mutation through a scoped writer with revision/dirty tracking?
- Are all authoritative calculations integer-only and seeded deterministically?
- Are commands/events separated, typed, and tick-stamped?
- Does any network callback mutate state instead of enqueueing?
- Is content free of serialization/file/database concerns?
- Is persistence off the tick thread?
- Does the editor avoid live server mutation and server internals?
- Are tests present for behavior, boundaries, and determinism?
- Does `eng/gates.sh` pass, including the legacy dependency guard?
