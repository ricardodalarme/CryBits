# Delivery Pipeline

## 1. Select work

Pick the highest-priority `READY` package from [`STATUS.md`](STATUS.md). Do not
start a package whose dependencies are not `MERGED`.

## 2. Create the lane

```bash
./eng/lane-new.sh w1-a-core-identity
```

This creates:

- branch `feat/w1-a-core-identity`
- worktree `.slim/worktrees/w1-a-core-identity`
- local metadata in `.slim/worktrees.json`

All edits, builds, and commits happen inside the worktree. The main checkout is
integration-only.

## 3. Execute

The assigned specialist works only inside its declared file scope. It must:

```bash
cd .slim/worktrees/<slug>
./eng/gates.sh
git status --short      # must be clean after committing
git log --oneline main..HEAD
```

Commit with an Angular conventional message. More than one focused commit is
fine; a single coherent commit is preferred for a small package.

## 4. Review

The orchestrator:

1. inspects `git diff main...feat/<slug> --stat` and the full diff;
2. dispatches the required reviewer (`@oracle`, `@monogame-reviewer`, or
   `@designer`);
3. records findings and sends at most one bounded remediation pass back to the
   same lane;
4. re-runs gates after remediation.

## 5. Integrate

```bash
./eng/lane-finish.sh <slug>
```

The script:

1. refuses dirty lanes or a dirty main checkout;
2. rebases the lane onto `main`;
3. runs `eng/gates.sh` in the lane;
4. fast-forwards `main` (never a merge commit);
5. runs gates again on `main`;
6. removes the worktree and deletes the branch;
7. marks the lane archived in `.slim/worktrees.json`.

If the rebase conflicts, resolve inside the lane, rerun gates, commit, and retry.

## 6. Record

After the merge, update `docs/implementation/STATUS.md` in a small
`docs(status): ...` commit. Record:

- status transition;
- commit SHA(s);
- reviewer verdict;
- evidence (build/test result, key test names).

## 7. Continuous integration

`.github/workflows/build.yml` runs on Linux, Windows, and macOS:

1. restore;
2. build with warnings-as-errors for target projects;
3. run all test projects through Microsoft.Testing.Platform.

A red CI run blocks the next merge. Never merge on top of a red main.

## Conflict avoidance

| Owner | Files |
|---|---|
| Orchestrator | `CryBits.slnx`, `Directory.*.props`, `global.json`, `.github/**`, `eng/**`, `docs/implementation/**` |
| Core lane | `src/CryBits.Core/**`, `tests/CryBits.Core.Tests/**` |
| Content lane | `src/CryBits.Content/**`, `tests/CryBits.Content.Tests/**` |
| Simulation lane | `src/CryBits.Simulation*/**`, `tests/CryBits.Simulation*/**` |
| Protocol/Net lane | `src/CryBits.Protocol/**`, `src/CryBits.Net/**`, their tests |
| Persistence lane | `src/CryBits.Persistence*/**`, its tests |
| Server lane | `src/CryBits.Server*/**`, its tests |
| Client lane | `src/CryBits.Presentation/**`, `src/CryBits.Client*/**`, `src/CryBits.Rendering*/**`, their tests |
| Editors lane | `src/CryBits.Editors/**`, `src/CryBits.Content.Workspace/**`, its tests |

A new project is added to `CryBits.slnx` by the orchestrator after the lane
merges, not by the lane.
