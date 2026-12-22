---
name: implementing-tickets
description: Takes one CryBits ticket from claim to a reviewed, committed lane, using an isolated worktree, small steps, gates and an evidence-based report. Use when implementing, fixing or continuing any ticket in .work or any change under src or tests.
---

# Implementing a ticket

```text
- [ ] 1 Read the ticket, its epic, the architecture page and the ADRs it names
- [ ] 2 Confirm the problem still exists in the code
- [ ] 3 Work in the lane's worktree
- [ ] 4 Write the failing test first when behaviour changes
- [ ] 5 Make the smallest change that meets "Accept when"
- [ ] 6 Use the feature the way a player or game maker would
- [ ] 7 Run ./eng/gates.sh
- [ ] 8 Commit in logical steps, then report
```

## Find the ticket

`.work/` is not in Git and does not exist in worktrees:

```bash
work="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")/.work"
python3 "$work/work.py" show <id>
python3 "$work/work.py" claim <id> <your-name>
```

If you were not given a worktree, run `./eng/lane-new.sh <slug>` in the main checkout. Never
edit in the main checkout.

## While working

- Build and test only the affected project while you iterate. Run the full gates at the end.
- Search for an existing type before adding one. This codebase already has most basics.
- Replace what the ticket replaces. Do not leave the old path beside the new one unless the
  ticket asks for both.
- Found another problem? Write it in the ticket log. Do not fix it here.
- Two failed attempts at the same problem: stop, write down what you know, and look at the
  design or the library's documentation.

## Not allowed to make a build pass

Skipping or weakening a test, raising a budget, adding a retry or sleep, suppressing a
warning without a reason, catching and ignoring an exception, or editing a shared file your
ticket does not list.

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
