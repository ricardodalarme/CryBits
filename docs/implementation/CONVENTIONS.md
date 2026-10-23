# Engineering Conventions

## Branches and worktrees

- Base: `main`.
- Lane branch: `feat/<work-package-id>` (for example `feat/w1-a-core-identity`).
- Worktree: `.slim/worktrees/<work-package-id>`.
- One work package per lane. Never reuse a lane for a different package.
- The orchestrator owns `CryBits.slnx`, `Directory.Build.props`,
  `Directory.Packages.props`, `.github/`, `eng/`, and `docs/implementation/`.
  Lanes must not edit those unless the package explicitly says so.

## Commits

Angular conventional commits, one logical change per commit.

```
<type>(<scope>): <imperative summary>

<body: why, constraints, notable decisions>

<footer: work package id, breaking change>
```

Allowed types: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `build`,
`ci`, `chore`, `style`.

Preferred scopes: `core`, `content`, `protocol`, `net`, `sim`, `movement`,
`persistence`, `server`, `client`, `ui`, `rendering`, `audio`, `editors`,
`eng`, `legacy`, `docs`.

Rules:

- Subject lower-case after the scope, no trailing period, ≤ 72 characters.
- Imperative mood: `add`, `remove`, `enforce`, not `added`/`adds`.
- Body explains *why* and records non-obvious trade-offs.
- Reference the work package: `Refs: W1-A`.
- Never commit generated build output, `artifacts/`, `bin/`, `obj/`, or lock-file
  churn unrelated to a dependency change.
- No merge commits. Integration is always rebase + `--ff-only`.

## Code

- New projects import `eng/Engine.Build.props` and live under `src/CryBits.*`.
- Target code must not reference `src/legacy/**` or `CryBits.Legacy.*`.
- `CryBits.Core` and `CryBits.Content` have no third-party packages.
- No `Random`, `DateTime.UtcNow`, `Guid.NewGuid`, or floating point in
  authoritative simulation code. Use `DeterministicRandom`, `Tick`, and integer
  world units.
- Components and content definitions are immutable. No public mutable state.
- Public APIs require XML documentation.
- Warnings are errors in target projects.
- Every behavioral change needs a test. Determinism-sensitive code needs a
  reproducibility test with a fixed seed.

## Reviews

- `@oracle` reviews architectural packages (boundaries, ECS, protocol,
  persistence, server).
- `@monogame-reviewer` reviews rendering/audio/editor MonoGame work.
- `@designer` owns UI/UX direction; `@fixer` only performs mechanical follow-up
  that preserves the design.
- A review must state: blocking issues, non-blocking issues, and a verdict.
- The orchestrator reconciles findings and records the outcome in `STATUS.md`.

## Definition of done for a work package

- Acceptance criteria in `WORK-BREAKDOWN.md` met.
- `eng/gates.sh` passes in the lane.
- No unrelated files changed.
- Public API documented.
- Tests added and passing.
- Commits follow this document.
- Reviewer verdict recorded.
- `STATUS.md` updated on main after the merge.
