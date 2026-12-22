---
name: crybits-lane
description: Worktree lane protocol for the CryBits engine rewrite. Load before starting, implementing, reviewing, or integrating a work package. Covers readiness checks, scope discipline, conventional commits, gates, review, rebase/fast-forward integration, and status updates.
license: MIT
---

# CryBits Worktree Lane

Binding contract: `AGENTS.md`.

## Before starting

1. In the main checkout run `python3 .work/work.py ready`. `.work/` is not in Git, so
   worktrees do not contain it.
2. Confirm the package is `READY` and every dependency is `MERGED`.
3. Read the ticket (`work.py show <id>`) and claim it (`work.py claim <id> <name>`).
4. Load `crybits-engine` and, for implementation, `crybits-code`.

Do not start a `BLOCKED` package. Do not invent a package that is not in the
breakdown.

## Create the lane

```bash
./eng/lane-new.sh <slug>
```

The base defaults to the integration branch in `eng/integration-branch` (currently
`new-architecture`). Pass a base explicitly only when you deliberately branch
elsewhere. This creates branch `feat/<slug>` and worktree `.slim/worktrees/<slug>`.
All edits, builds, tests, and commits happen inside the worktree. The main
checkout is integration-only.

## Scope discipline

- Edit only the files listed in the package spec.
- Do not edit `CryBits.slnx`, `Directory.*.props`, `global.json`, `.github/**`,
  `eng/**`, or `docs/**` unless the package explicitly owns them.
- Do not add a NuGet package. Package versions are centrally managed and require
  an accepted decision.
- Do not reference `src/legacy/**`.
- If the build requires a shared-file change, stop and report it.

## Commit format

```
<type>(<scope>): <imperative summary>

Why this change, constraints, and non-obvious trade-offs.

Refs: <package id>
```

Types: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `build`, `ci`,
`chore`, `style`.

- Lower-case subject, no trailing period, ≤ 72 characters.
- One logical change per commit.
- No merge commits. No generated build output.

## Verify

```bash
./eng/gates.sh
git status --short      # must be empty
git log --oneline "$(cat eng/integration-branch)"..HEAD
```

The gate builds, runs tests, and rejects legacy references plus forbidden
packages in target sources.

## Report

Return:

- package id and branch;
- commit SHAs;
- files created/changed;
- test count and result;
- exact commands and outcomes;
- deviations from the spec, or "none";
- anything the reviewer must inspect.

## Integration (orchestrator only)

```bash
./eng/lane-finish.sh <slug>
```

The script reads the integration branch from `eng/integration-branch` (currently
`new-architecture`), refuses a lane that was not based on it, rebases the lane onto
it, reruns gates, fast-forwards the integration branch, reruns gates, removes the
worktree, and deletes the branch. If the rebase conflicts, resolve inside the lane
and rerun gates before retrying.

After the merge run `python3 .work/work.py set <id> done`, add the SHA to the ticket log,
and update `docs/roadmap.md` if a player or game maker can now do something new.

## Review

- `@oracle` for boundaries, ECS, protocol, persistence, server, determinism.
- `@monogame-reviewer` for rendering/audio/editor MonoGame work.
- `@designer` for UI/UX; the designer owns visual and interaction intent.
- A `BLOCKER` gets one bounded remediation pass, then a focused re-review.
