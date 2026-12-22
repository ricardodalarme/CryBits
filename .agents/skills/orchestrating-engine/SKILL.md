---
name: orchestrating-engine
description: Plans, dispatches, reviews and integrates CryBits tickets until the engine and its demo game are finished. Use when acting as the orchestrator, running several agents or lanes, choosing what to build next, or resuming the program after a break.
---

# Orchestrating the engine

The orchestrator chooses, delegates, checks and integrates. It does not write features in
the main checkout. All state is in `.work/` and Git, so a new session can continue from there.

## Every session starts here

```bash
git status --short && git log --oneline -5
./eng/lane-status.sh
python3 .work/work.py check && python3 .work/work.py board
python3 .work/work.py ready
```

Finish lanes that already exist before opening new ones. Never delete a worktree with
uncommitted or unmerged work: read it, then finish it or ask its owner.

## The loop

1. **Choose** the highest-priority ready ticket on the path to the current milestone. See
   [references/milestones.md](references/milestones.md).
2. **Check it is still true.** Read the code it cites. Correct the ticket if the code moved.
   Split a ticket that cannot be reviewed in one sitting.
3. **Claim and open a lane:** `python3 .work/work.py claim <id> <name>`, then
   `./eng/lane-new.sh <slug>`.
4. **Delegate** with [references/implementer-brief.md](references/implementer-brief.md).
   Without subagents, do the work yourself inside the lane.
5. **Read the whole diff.** A report is a claim, not evidence.
6. **Review** in a fresh context with the `reviewing-changes` skill. One fix round, then a
   second review of the blockers only. Still blocked: rethink the approach, do not patch.
7. **Integrate** one lane at a time: check commits (`committing-changes`), then
   `./eng/lane-finish.sh <slug>`.
8. **Record:** `python3 .work/work.py set <id> done`, commits in the ticket log, and
   `docs/roadmap.md` when someone can now do something new.
9. Go to 1.

## Parallel work

- Two or three lanes at most, and only when they touch different projects.
- Run one full `eng/gates.sh` at a time. Two at once make timing tests fail.
- Shared files (`CryBits.slnx`, `Directory.*.props`, `eng/`, `.github/`, `docs/`,
  `AGENTS.md`) belong to one lane at a time. Give them to the ticket that needs them.
- After integrating, rebase the other open lanes.

## Milestone check

A milestone ends when its "Done when" was tried in the running program, not when its tickets
are closed. At each one: run the program, look at it, play it, file what is wrong, and compare
the result with `docs/roadmap.md`.

## Stop and ask the owner for

- a ticket step marked **Owner:**, or an ADR marked proposed that the owner has not accepted
- pushing, publishing packages, releases, merging to `main`, or anything that costs money
- deleting work you did not create
- a change that contradicts an accepted ADR

Set the ticket to `needs-owner`, write the question with a recommendation in
`.work/notes/owner-decisions.md`, and continue with other tickets. Stop only when nothing
else is ready.

## Signs of trouble

| Sign | Do |
|---|---|
| A test is skipped, weakened or retried to pass | Reject the lane |
| Many tickets done, roadmap unchanged | Stop. Build what is missing to use them |
| The same area fails twice | Write a spike before more code |
| A lane grows past its ticket | Split it |
