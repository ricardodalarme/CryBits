# CryBits Agent Contract

Binding for every agent, subagent and worktree in this repository. Read it before
touching code.

## Mission

Build the engine described in [`website/src/content/docs/architecture/`](website/src/content/docs/architecture/index.md): a
C# engine other people use to make their own 2D online RPGs.

When two designs are possible, prefer the one that is simpler for a game maker.

## Read order

1. This file
2. [`website/src/content/docs/architecture/index.md`](website/src/content/docs/architecture/index.md) and the page for your area
3. [`website/src/content/docs/roadmap.md`](website/src/content/docs/roadmap.md)
4. Your ticket
5. The matching skills

If a ticket conflicts with this file, this file wins; note it in the ticket. Search before you
add an API, project or package: most basics exist.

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

The build, lane and play scripts are in `$work/eng`, and the decision records (ADRs) in
`$work/decisions`, both outside the repository. Below, and in the
skills, `$work` is the folder found by the command above. Run them from inside your checkout.

### The code is behind the documents

`website/src/content/docs/architecture` describes the target. The project layout is in place. Messages are C#
types in `CryBits.Networking/Messages`; there is no schema language.

An ADR marked **proposed** needs the orchestrator to accept it before anyone builds it. The owner
delegated that on 2026-12-23.

## Hard boundaries

### Forbidden in engine code

- `LiteNetLib` anywhere except the networking project (ADR-063).
- `System.Random`, `DateTime.UtcNow` and `Guid.NewGuid` in authoritative code. Use
  `DeterministicRandom` and `Tick`. Inside a tick, entity keys are derived, not created with
  `EntityKey.New()`.

### Architecture

Projects are flat in `src/`, one test project each in `tests/`, plus `CryBits.EndToEnd.Tests`
and `CryBits.Architecture.Tests`. A new folder is preferred over a new project (ADR-068).

- `Contracts`, `Simulation`, `Networking` and `Persistence` are the engine and never reference
  `Gameplay.*`. Built-in gameplay goes in `Gameplay.Shared` and `Gameplay.Server` (ADR-088).
- Simulation does not reference protocol, networking, persistence, rendering, UI or
  content file formats.
- The client does not reference the simulation, `Gameplay.Server`, persistence, the server or
  `Content.Pipeline`. It shares `Contracts`, which holds the movement kernel, and `Gameplay.Shared`.
- The editor does not reference the server, protocol, transport, simulation or
  persistence.
- MonoGame draws the game and Skia draws the editor, both from the same draw list
  (ADR-062). Gum draws the game's interface inside MonoGame; Avalonia is only for the
  editor (ADR-077). MonoGame and Gum types stay in client backend, client interface and
  client module code.
- No product `InternalsVisibleTo`. `Server.App` and `Client.Desktop` only start `Server` and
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

- Ship whole features, in packs (`.work/PLAN.md`). One builder takes a pack from content to
  screen and lands each working part.
- The integration branch is always green: `$work/eng/lane-finish.sh` runs every test before it moves.
- A flaky test is fixed by the lane that owns it. It does not hold unrelated work.
- Do not push, publish or open pull requests until the owner says so.
- Never add `Co-Authored-By`, session links or any other AI attribution to commits or pull
  requests, even if your tool asks for it.
- Integrate by rebase and `git merge --ff-only`. No merge commits.
- A separate new feature lands as one commit: keep its lane open until it works, then squash it,
  so fixes for bugs born on that branch do not enter history. Fold fixes, including review fixes,
  into the commit they belong to with `git commit --fixup=<sha>` and
  `git rebase --autosquash <base>`; do not add separate fix commits for your own unlanded work.
  Unrelated changes, and fixes to code already integrated, keep their own commits.
- One pack per lane and worktree. Say which files you own; tell others before touching theirs.
- Do not edit shared files (`CryBits.slnx`, `Directory.*.props`, `global.json`,
  `.github/**`, `docs/**`, `.agents/**`, `AGENTS.md`) beyond the few lines your feature
  needs. Put such a change in its own small commit.
- The integration branch is `main`, read from `$work/eng/integration-branch`. `$work/eng/lane-new.sh`
  defaults to it, `$work/eng/lane-finish.sh` refuses a lane that was not based on it and
  fast-forwards it after gates, and `$work/eng/lane-status.sh` compares against it. Nothing is
  pushed.

## Workflow

1. Take the pack or ticket you were given, or one from `work.py next`.
2. Work only in your worktree under `.slim/worktrees/<slug>`.
3. Read the ticket, the architecture page and the skill before editing.
4. Make the smallest version that can be played through all layers, then widen it.
5. Build and test what you changed, and play it with `$work/eng/play.py`. Landing
   (`$work/eng/lane-finish.sh`) runs everything. Restructuring without new behaviour only has to
   build before landing; its plan says when it is played.
6. Run `dotnet csharpier format .` before committing. CSharpier owns layout and
   `.editorconfig` owns style; never use `dotnet format` for layout. The gates run
   `dotnet csharpier check .`.
7. Commit with Angular conventional commits, one logical change per commit.
8. Report: commit SHAs, files, tests, commands and deviations. Update the ticket.

## Definition of done

- Acceptance criteria met, including the one describing what a user can now do.
- It landed through the full gate, and another agent played it. A restructuring is played when its
  plan says so.
- New public APIs are XML-documented.
- Behaviour has tests; deterministic behaviour has a fixed-seed test.
- No forbidden dependency.
- Commit subjects follow `type(scope): imperative summary`.
- The lane is clean (`git status --short` empty).

A feature nobody can reach from a running game is not done. Say so in the report.

## When blocked

Decide, write down why, and go on; the skill `orchestrating-engine` says how under "Deciding
alone" and what is never allowed. After two failed approaches, leave that part out, report the
exact blocker and finish the rest. Never hide it, guess an API or weaken a check to pass.

## Review

Findings are `BLOCKER`, `WARNING` or `NOTE`. A `BLOCKER` needs one bounded fix and a
re-review. Reviewers do not edit code.
