---
name: implementing-tickets
description: Takes a CryBits pack or ticket from claim to a played, committed lane, using an isolated worktree, small steps, checks and an evidence-based report. Use when implementing, fixing or continuing any ticket in .work or any change under src or tests.
---

# Implementing a pack or ticket

```text
- [ ] 1 Read the ticket, its epic, the architecture page and the ADRs it names
- [ ] 2 Confirm the problem still exists in the code
- [ ] 3 Work in the lane's worktree
- [ ] 4 Write the failing test first when behaviour changes
- [ ] 5 Get the smallest playable version through all layers, then add the rest of the ticket
- [ ] 6 Play it with $work/eng/play.py and look at the pictures
- [ ] 7 Run $work/eng/gates-fast.sh "$(cat "$work/eng/integration-branch")"
- [ ] 8 Commit in logical steps, then report
```

**Restructuring without new behaviour** skips steps 4, 6 and 7. The compiler checks the moves, landing runs every test, and
the plan says when someone plays. See "How often" in `testing-engine`.

## Find the ticket

`.work/` is not in Git and does not exist in worktrees:

```bash
work="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")/.work"
python3 "$work/work.py" show <id>
python3 "$work/work.py" claim <id> <your-name>
```

If you were not given a worktree, run `$work/eng/lane-new.sh <slug>` in the main checkout. Never
edit in the main checkout.

## While working

- Build and test only the affected project while you iterate. Landing runs everything.
- Run `dotnet csharpier format .` before committing; the gates check it with `dotnet csharpier check .`.
- `$work/eng/play.py stop` after changing code; the next call builds and starts it again.
- Search for an existing type before adding one. This codebase already has most basics.
- Replace what the ticket replaces. Do not leave the old path beside the new one unless the
  ticket asks for both.
- Found another problem? Write it in the ticket log. Do not fix it here.
- Two failed attempts at the same problem: write down what you know, read the design or the
  library's documentation, and take another approach. If that fails too, leave it out and say so.

## Not allowed to make a build pass

Skipping or weakening a test, raising a budget, adding a retry or sleep, suppressing a
warning without a reason, or catching and ignoring an exception.

## Report

```text
Ticket:      <id>, branch, commit SHAs
Now possible: one sentence about what a player, game maker or contributor can do
Evidence:    commands run and their real results, test counts, pictures
Accept when: each item, met or not met
Differences: from the ticket or design, with the reason, or "none"
Not checked: anything you could not test
Look at:     where a reviewer should be careful
```

State failures plainly. If nobody can reach the feature from a running program, say so.
