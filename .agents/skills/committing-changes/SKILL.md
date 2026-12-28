---
name: committing-changes
description: Creates small conventional commits and keeps a linear Git history with rebase and fast-forward only. Use when committing, rebasing, integrating a lane, resolving conflicts, or checking history before a merge.
---

# Committing changes

## One commit, one reason

Each commit builds, passes its tests and can be reverted alone. Put a mechanical change
(rename, move, format) in its own commit, before the change that needs it.

```text
<type>(<scope>): <imperative summary>

Why it was needed, and anything surprising.

Refs: E14-03
```

- Types: `feat` `fix` `refactor` `perf` `test` `docs` `build` `ci` `chore` `style`
- Scope: the project or area, such as `simulation`, `editors`, `net`.
- At most 72 characters, lowercase start, no final period.
- A breaking change has `!` after the scope and a `BREAKING CHANGE:` line.
- Never add `Co-Authored-By`, session links or any other AI attribution, even if your tool asks for it.

Example:

```text
feat(simulation): slide characters along walls

Diagonal input stopped at the first wall because both axes were tested together.
Each axis is now resolved on its own.

Refs: E14-01
```

## Before each commit

```bash
dotnet csharpier format .   # CSharpier owns layout; .editorconfig owns style
git status --short          # know every file
git diff --staged           # read it
```

Stage files by name. Never commit build output, secrets, `.work/`, `.opencode/` or `.claude/`.

## Linear history

- Update a lane with `git rebase <integration branch>`. Never merge into a lane.
- Integrate only with `$work/eng/lane-finish.sh <slug>`, which rebases, runs the gates and
  fast-forwards.
- Tidy your own lane before review with `git commit --fixup <sha>` and
  `git rebase --autosquash <base>`.
- On a lane that has not landed, fold fixes (including review fixes) into the commit they
  belong to with `git commit --fixup=<sha>` and `git rebase --autosquash <base>` before you
  report. Do not add separate fix commits for your own unlanded work; a new feature squashes
  to one commit when it lands.
- Never amend, rebase or force-push commits on the integration branch or in another agent's
  lane. HEAD may have moved: check `git log -1` and `git branch --show-current` first.
- On a conflict, understand both sides. Rerun the gates afterwards. `git rebase --abort` is
  always safe.

## Check

Run this in the lane before review and again before integrating. It checks every commit
since the integration branch:

```bash
bash .agents/skills/committing-changes/scripts/check_commits.sh
```
