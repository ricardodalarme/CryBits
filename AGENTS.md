# CryBits Agent Contract

Binding for every agent, subagent and worktree in this repository. Read it before
touching code.

## Mission

Build the engine described in [`docs/architecture/`](docs/architecture/README.md): a
C# engine other people use to make their own 2D online RPGs.

When two designs are possible, prefer the one that is simpler for a game maker.

## Read order

1. This file
2. [`docs/architecture/README.md`](docs/architecture/README.md) and the page for your area
3. [`docs/roadmap.md`](docs/roadmap.md)
4. Your ticket
5. The matching skills

If a ticket conflicts with this file, stop and ask. Do not invent APIs, projects,
packages or architectural decisions.

### Skills

Skills are in [`.agents/skills/<name>/SKILL.md`](.agents/README.md). If your tool does not load
them, open the file yourself before starting.

| Task | Skill |
|---|---|
| Run the whole program | `orchestrating-engine` |
| Do one ticket | `implementing-tickets` |
| Commit, rebase, integrate | `committing-changes` |
| Write C# | `writing-engine-code` |
| Systems, movement, combat, NPCs | `building-simulation` |
| Items, spells, quests, events, modules, scripts | `building-features` |
| Messages, transport, snapshots | `building-networking` |
| Server, accounts, saves | `building-server` |
| Game window, Gum, effects, sound | `building-game-client` |
| Editor, content, game folder | `building-editor` |
| Tests, speed, flaky tests | `testing-engine` |
| Review | `reviewing-changes` |
| Libraries, ADRs, docs | `making-decisions` |
| Sample and demo game | `making-demo-game` |

### Tickets

Tickets live in `.work/` in the **main checkout**, which Git ignores. A worktree does
not contain them. From anywhere:

```bash
work="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")/.work"
cat "$work/README.md"
```

### The code is behind the documents

`docs/architecture` describes the target. The project layout is in place except
networking: until the messages leave `.cbs` schemas, `CryBits.Net`, `CryBits.Protocol`,
`CryBits.Protocol.Schema` and `protocol/` stay where one `CryBits.Networking` project will
be. Do not extend the schemas, and do not remove them outside their ticket. The old engine
is deleted; the `legacy-final` tag is only history, not something to copy from.

An ADR marked **proposed** is not permission to build it.

## Hard boundaries

### Forbidden in engine code

- `LiteNetLib` anywhere except the networking project (ADR-063).
- `System.Random`, `DateTime.UtcNow` and `Guid.NewGuid` in authoritative code. Use
  `DeterministicRandom` and `Tick`. Inside a tick, entity keys are derived, not created with
  `EntityKey.New()`.

### Architecture

Projects are flat in `src/`, one test project each in `tests/`, plus `CryBits.EndToEnd.Tests`
and `CryBits.Architecture.Tests`. A new folder is preferred over a new project (ADR-068).

- Simulation does not reference protocol, networking, persistence, rendering, UI or
  content file formats.
- The client does not reference the simulation, persistence, the server or
  `Content.Pipeline`. It shares `Contracts`, which holds the movement kernel.
- The editor does not reference the server, protocol, transport, simulation or
  persistence.
- MonoGame draws the game and Skia draws the editor, both from the same draw list
  (ADR-062). Gum draws the game's interface inside MonoGame; Avalonia is only for the
  editor (ADR-077). MonoGame and Gum types stay in client backend, client interface and
  client module code.
- No product `InternalsVisibleTo`. `Server.App` and `Client.App` only start `Server` and
  `Client`.
- No project writes into another project's output directory.
- Built-in gameplay uses the same public API as games. No private route.

### Simulation

- Components are immutable `unmanaged` structs without managed references.
- All world changes go through the ECS write API. A write increments the revision and
  marks the component dirty. A structural change updates the signature.
- Systems declare phase, reads, writes and ordering. The graph validates them.
- Commands are requests; events are facts. Visibility is explicit by phase.
- Integer-only. No `float` or `double`, wall clock or unseeded randomness.
- Network callbacks only enqueue immutable messages.

### Content and persistence

- Definitions and snapshots are immutable. No file I/O or database types in
  `CryBits.Content`.
- Editors change project documents. They never change a live server catalog.
- Database I/O never runs on the tick thread.
- A character save never skips required state silently.

### Process

- Ship whole features. The integration branch may be red for a short time: landing runs the
  fast gate (`eng/gates-fast.sh`: build, and the tests the change can affect), the full gate
  runs behind it, and a red full gate is fixed before anything else.
- A flaky test is fixed by the lane that owns it. It does not hold unrelated work.
- Do not push or open pull requests until the owner says so.
- Integrate by rebase and `git merge --ff-only`. No merge commits.
- One area per lane and worktree; a lane may carry several tickets of that area.
- Do not edit shared files (`CryBits.slnx`, `Directory.*.props`, `global.json`,
  `.github/**`, `eng/**`, `docs/**`, `.agents/**`, `AGENTS.md`) unless your ticket lists them.
- The integration branch is read from `eng/integration-branch` (currently
  `new-architecture`). `eng/lane-new.sh` defaults to it, `eng/lane-finish.sh` refuses a
  lane that was not based on it and fast-forwards it after gates, and
  `eng/lane-status.sh` compares against it. `main` is far behind and is never touched by
  the lane scripts.

## Workflow

1. Take a `ready` ticket whose dependencies are `done`. Claim it.
2. Work only in your worktree under `.slim/worktrees/<slug>`.
3. Read the ticket, the architecture page and the skill before editing.
4. Implement only the declared scope.
5. Build and test what you changed. Landing (`./eng/lane-finish.sh`) runs the fast gate and
   the orchestrator runs `./eng/gates-full.sh` behind it; without an orchestrator, run
   `./eng/gates.sh` yourself.
6. Commit with Angular conventional commits, one logical change per commit.
7. Report: commit SHAs, files, tests, commands and deviations. Update the ticket.

## Definition of done

- Acceptance criteria met, including the one describing what a user can now do.
- The fast gate passes, and the next full gate (`eng/gates-full.sh`) is not broken by it.
- New public APIs are XML-documented.
- Behaviour has tests; deterministic behaviour has a fixed-seed test.
- No forbidden dependency.
- Commit subjects follow `type(scope): imperative summary`.
- The lane is clean (`git status --short` empty).

A feature nobody can reach from a running game is not done. Say so in the report.

## When blocked

Stop. Report the exact blocker, the files involved and the options. Do not guess an
API, widen scope silently or edit a shared file to make the build pass.

## Review

Findings are `BLOCKER`, `WARNING` or `NOTE`. A `BLOCKER` needs one bounded fix and a
re-review. Reviewers do not edit code.
