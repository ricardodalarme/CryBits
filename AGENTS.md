# CryBits Agent Contract

This file is binding for every agent, subagent, and worktree in this repository.
Read it before touching code.

## Mission

Implement the target architecture in
[`docs/implementation/target-architecture.md`](docs/implementation/target-architecture.md).

The pre-rewrite engine lives in `src/legacy/` as `CryBits.Legacy.*`. It is a
behavioral reference and a temporary fallback. It is **not** a source of
patterns for new code.

## Read order

1. `AGENTS.md` (this file)
2. [`docs/implementation/README.md`](docs/implementation/README.md)
3. [`docs/implementation/STATUS.md`](docs/implementation/STATUS.md)
4. Your work package spec in `docs/implementation/work-packages/`
5. The relevant skill: `crybits-engine`, `crybits-lane`, `crybits-code`, or
   `crybits-legacy`

If a work package spec conflicts with this file, stop and ask the orchestrator.
Do not invent APIs, projects, packages, or architectural decisions.

## Hard boundaries

### Legacy boundary

- Target projects live under `src/CryBits.*` and `tests/CryBits.*`.
- Target projects must never reference `src/legacy/**` or `CryBits.Legacy.*`.
- Do not copy legacy types, static registries, service locators, or mutable
  component patterns into the target engine.
- Work on `src/legacy/**` only when the package explicitly says `legacy`.

### Forbidden stacks in target code

No `SFML`, `Iguina`, `MemoryPack`, `linq2db`, `LiteNetLib`, `System.Random`,
`DateTime.UtcNow`, or `Guid.NewGuid` in authoritative target code. Use the
target primitives (`DeterministicRandom`, `Tick`, `EntityKey.New()`).

### Architecture boundaries

- `CryBits.Simulation` does not reference `Protocol`, `Net`, `Persistence`,
  `Rendering`, `UI`, or `Content.Format`.
- `CryBits.Client.Runtime` does not reference `CryBits.Simulation`; it uses only
  `Simulation.Contracts` and `Simulation.Movement`.
- `CryBits.Editors` does not reference the server, protocol, transport,
  simulation, or persistence.
- No product `InternalsVisibleTo`. Composition roots are the only cross-layer
  connectors.
- No project writes into another project's output directory.

### Simulation boundaries

- Components are immutable `unmanaged` structs. No managed references, arrays,
  lists, or strings inside components.
- All world mutation goes through the ECS write API. There is no public mutable
  component column and no `EntityRegistry` escape hatch.
- A component write increments its revision and marks the entity/component dirty.
  A structural change updates the signature.
- Systems declare phase, reads, writes, and ordering. The graph validates them.
- Commands are requests; events are facts. Same-tick visibility is explicit by
  phase, never accidental by list position.
- Integer-only authoritative simulation. No `float`/`double`, no wall clock, no
  unseeded randomness.
- Network callbacks only enqueue immutable messages. They never mutate the
  world, the database, or the content catalog.

### Content and persistence boundaries

- Content definitions and snapshots are immutable. No serialization attributes,
  file I/O, JSON, or database types in `CryBits.Content`.
- Editors stage changes against a revision and publish through the content
  service. They never mutate a live server catalog.
- Database I/O never runs on the tick thread. Character saves cannot silently
  skip required state.

### Process boundaries

- `main` is always green.
- Integration is `rebase main` + `git merge --ff-only`. Merge commits are
  forbidden.
- One work package per lane and worktree. Do not edit shared integration files
  (`CryBits.slnx`, `Directory.*.props`, `global.json`, `.github/**`, `eng/**`,
  `docs/implementation/**`) unless your package owns them.

## Workflow

1. Confirm your package is `READY` in `STATUS.md` and its dependencies are
   `MERGED`.
2. Work only in your assigned worktree under `.slim/worktrees/<slug>`.
3. Read the package spec and the relevant skill before editing.
4. Implement only the declared scope.
5. Run `./eng/gates.sh` (build + tests + dependency guard).
6. Commit with Angular conventional commits, one logical change per commit.
7. Report: commit SHAs, files, tests, commands, and deviations.

## Definition of done

- Package acceptance criteria met.
- `eng/gates.sh` passes.
- New public APIs are XML-documented.
- Behavior has tests; deterministic behavior has a fixed-seed test.
- No forbidden dependency or legacy reference was introduced.
- Commit subjects follow `type(scope): imperative summary`.
- The lane is clean (`git status --short` empty).

## When blocked

Stop. Report the exact blocker, the files involved, and the options. Do not
guess an API, silently widen scope, or edit a shared file to make the build pass.

## Review

Reviewers classify findings as `BLOCKER`, `WARNING`, or `NOTE`. A `BLOCKER`
requires a bounded remediation pass and a re-review. Reviewers do not edit code.

The full playbook is in [`docs/agent-playbook/`](docs/agent-playbook/).
