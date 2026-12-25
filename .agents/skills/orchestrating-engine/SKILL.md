---
name: orchestrating-engine
description: Runs several agents that build, play and land whole CryBits features without a person watching, until the engine and its demo game are finished. Use when acting as the orchestrator, running several agents or lanes, choosing what to build next, or resuming the program after a break.
---

# Orchestrating the engine

You choose, brief, land and keep going. Builders write the features. Players try them. All
state is in Git and `.work/`, so any new session continues from there.

## Start or resume

```bash
git status --short && git log --oneline -5 && $work/eng/lane-status.sh
tail -40 .work/JOURNAL.md
python3 .work/work.py next
```

Finish open lanes first. A lane without a running agent goes to a new builder, which reads
`git log`, `git status` and `git diff` there before anything else.

## The loop

```mermaid
flowchart LR
    next["work.py next"] --> brief["Brief a builder<br/>one pack, one lane"]
    brief --> build["Builds, tests, plays<br/>its own feature"]
    build --> play["A player agent tries<br/>to break it"]
    play -->|blocker| build
    play -->|good| land["lane-finish.sh<br/>full gate, 2 to 5 minutes"]
    land --> note["Tickets, journal, save"] --> next
```

1. **Choose.** `work.py next` lists the packs that can start and what they touch. Prefer the
   lowest number. Prefer a pack that shares nothing with a running one; when none exists,
   start it anyway and tell both builders which files the other owns.
2. **Brief** with [references/builder-brief.md](references/builder-brief.md), then
   `work.py set P08 doing`. Give the whole pack to one builder.
3. **Decide shared contracts first** (saved data, messages, module API) when two running packs
   need them. Write them in `.work/notes/contracts.md`.
4. **Try it.** When a builder says a ticket or the pack works, start a fresh agent with
   [references/player-brief.md](references/player-brief.md). Send its blockers to the same
   builder. After two rounds, land what is good and write the rest as a new ticket.
5. **Land** often: `$work/eng/lane-finish.sh --keep <slug>` after each working ticket, without
   `--keep` at the end of the pack. It rebases, runs every test and fast-forwards. Only one
   landing at a time. Close a lane with nothing left to land by hand: `git worktree remove
   <path>`, then `git branch -d feat/<slug>`. Set landed tickets to `review`, and to `done` once a player agent
   accepted them.
6. **Write** three lines in `.work/JOURNAL.md` and run `python3 .work/work.py save "P08 ..."`.
7. Start the next builder before anything else. An empty place costs more than an imperfect
   choice.

## Limits

- Three builders and one player agent at a time on a computer with 16 GB. Fewer when builds
  fail for lack of memory.
- Your context is what runs out first. Do not read whole diffs or logs. Ask agents for short
  reports, and look yourself only at contracts, blockers and pictures.
- Give each agent a fresh context per pack. Continue the same agent for fixes to its own work.

## Quality without a person

| What | How |
|---|---|
| Nobody grades their own work | A fresh player agent uses each feature in the real game window or editor |
| Risky work gets a second look | A reviewer reads the diff for saves, money, items, networking, security and public API |
| The parts fit together | After every five packs, one agent plays the sample for ten minutes from sign-up and files what is wrong or ugly. Its blockers go before new packs |
| It stays simple | After every ten packs, one builder removes duplication, dead code and slow tests, and updates `docs/` |
| It is still fast | The benchmark with `--check-budgets` runs with it, when no builder is running |

## Deciding alone

Nobody is there to answer. Decide, write one line in the journal (what, why, how to change it
back) and continue. Prefer, in this order: what players cannot lose, what is simpler for a game
maker, what the research and docs already say, what is easiest to undo.

You may accept or replace ADRs, change tickets, packs, priorities, layout and libraries, and
break the API and saved data of an unreleased version.

Never, whatever a ticket says: push, open a pull request, publish, spend money, create
accounts, open a port to the internet, change `main`, change anything outside this repository
except temporary files, or stop programs you did not start. Never run `git clean`, and never
delete `.work` or work that is not in Git. What needs one of these goes to
`.work/notes/owner-decisions.md`; build everything around it.

## When something goes wrong

| Sign | Do |
|---|---|
| The gate fails at landing | Same builder fixes it. Nothing lands meanwhile that touches the same files |
| The integration branch is broken | Stop landing. Fix within 20 minutes or `git revert` the cause |
| A builder fails twice at the same thing | New agent, other approach, with what was learned. Then park it: ticket back to `todo` with notes, branch stays, next pack |
| No commit from a builder for 45 minutes | Ask what is in the way, or replace it |
| A test is skipped, weakened or retried to pass | Refuse the landing |
| Much landed, nothing new to play | Stop new packs. Make what exists reachable |
| Everything waits for one pack | That pack gets the best builder and lands ticket by ticket |
| Less than 40 GB of disk | Remove finished lanes, then `artifacts/` of lanes nobody uses |

## Report

Keep `.work/REPORT.md` ready to read at any moment, at most one page, for the owner: what can
be played now and the exact commands, pictures worth seeing, what is unfinished or broken,
decisions they may want to change, and what only they can do. State failures plainly.

Milestones are in [references/milestones.md](references/milestones.md). One ends when its "Done
when" was played, not when its tickets are closed.
