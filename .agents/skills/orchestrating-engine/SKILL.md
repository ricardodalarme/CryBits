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

## Ship in batches

The goal is working commits on the integration branch every 20 to 30 minutes.

1. **Choose** two or three ready tickets in different projects on the path to the current
   milestone ([references/milestones.md](references/milestones.md)). Split anything that
   cannot land in about 30 minutes.
2. **Open a lane each:** `python3 .work/work.py claim <id> <name>`, then
   `./eng/lane-new.sh <slug>`.
3. **Delegate** with [references/implementer-brief.md](references/implementer-brief.md).
   An implementer commits as it goes, builds and tests only the projects it touched, never
   runs `eng/gates.sh`, and never runs long stress loops.
4. **Refill** a free lane as soon as its agent reports. Never wait for the whole batch.
5. **Review** everything that is ready with one reviewer in a fresh context
   (`reviewing-changes`). Read the diff yourself. Only blockers hold a lane back; warnings
   become tickets unless the fix takes minutes. One fix round, then check the blockers.
6. **Land** the ready lanes together: `./eng/lane-finish.sh <slug> <slug>...`. It stacks
   them, runs the gates once on the tip and fast-forwards. A lane that is not ready waits
   for the next batch. If the gates fail, drop the lane at fault and land the rest.
7. **Record:** `python3 .work/work.py set <id> done`, commits in the ticket log, and
   `docs/roadmap.md` when someone can now do something new.
8. Go to 1.

Proof that takes long, such as 50 runs under load, runs in the background after landing;
the ticket stays in `review` until it passes.

## Parallel work

- Three lanes at most, and only when they touch different projects.
- Run one `eng/gates.sh` at a time. Two at once make timing tests fail.
- Shared files (`CryBits.slnx`, `Directory.*.props`, `eng/`, `.github/`, `docs/`,
  `AGENTS.md`) belong to one lane at a time. Give them to the ticket that needs them.
- After landing, rebase the other open lanes with `git rebase --no-update-refs`.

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
