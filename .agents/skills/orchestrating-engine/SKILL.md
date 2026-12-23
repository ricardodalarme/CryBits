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

## Ship features

Ship big, visible features and major refactors, not a stream of small tickets. First a game
two people can play on a real server with the MonoGame and Gum client (free movement, fight,
loot, shop, level up); then the editor and the module system.

Choose by milestone, in the order of [references/milestones.md](references/milestones.md). A
feature ticket describes the whole feature; split it over lanes, not into a smaller feature.

Five lanes, each owning one area:

| Lane | Owns |
|---|---|
| client | `Client`, `Client.App`, `Rendering`, the game's interface |
| server | `Server*`, `Networking`, `Persistence` |
| simulation | `Simulation*`, `Core` |
| content | `Content*`, `Editors`, `samples/` |
| modules | the module API and built-in modules |

1. Give an agent a whole feature or refactor, one to two hours of work, using
   [references/implementer-brief.md](references/implementer-brief.md). It commits after every
   working step and builds and tests only what it touches.
2. **Decide shared contracts first** (messages, module API, shared files) when two lanes need
   them, write them down, then let both build against them.
3. Plan the lane's next item while it works. When it reports, give it that item at once.
4. **Review.** A fresh reviewer for saves, networking, security, determinism and public API.
   For everything else, read the diff yourself.
5. **Land** ready lanes together: `./eng/lane-finish.sh <slug> <slug>...`. It runs the fast
   gate once on the stacked tip.
6. After every few landings run `./eng/gates-full.sh` in the background. A red result is the
   next thing to fix.
7. **Report** whenever something new works in the running game or editor, in three lines: what
   to try, the command, and what is still broken.

Replace old code outright when that is simpler than migrating it. Do not stop to ask the owner
unless something costs money, publishes something or destroys work; record other decisions in
`.work` and continue.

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
