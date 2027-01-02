---
name: testing-engine
description: Chooses and runs CryBits tests, covering unit, determinism, network, database, headless interface, picture, benchmark and playthrough tests. Use when writing tests, running gates, investigating a flaky or failing test, measuring performance, or proving a feature works.
---

# Testing the engine

## Run

```bash
dotnet build CryBits.slnx -c Debug --nologo
dotnet test tests/CryBits.Simulation.Tests/CryBits.Simulation.Tests.csproj -c Debug --no-build --filter "FullyQualifiedName~Movement"
$work/eng/gates-fast.sh "$(cat "$work/eng/integration-branch")" # what your lane can affect
$work/eng/gates.sh                       # everything, including formatting; landing runs it
```

`--no-build` tests the last build: build first. Tests use xUnit v3 on
Microsoft.Testing.Platform. `dotnet test --help` starts a build here and can hang.
Gates run `dotnet csharpier check .`; fix layout with `dotnet csharpier format .`.
The full gate also runs `dotnet format style CryBits.slnx --verify-no-changes`, because the build does
not report some style rules. Fix those by hand or with `dotnet format style`, then run CSharpier.

## How often

| Work | While working | At the end |
|---|---|---|
| Move, rename, split, delete dead code | Build only. The compiler is the test | Landing runs everything |
| Behaviour change | Build, and the test class that covers it | Landing runs everything |
| Critical path: saves, items, trade, money, what clients are sent, cancelled ticks, zone transfer, login | Its tests first, then after each real step | Landing runs everything, and a reviewer reads the diff |

- Do not run the whole suite just before landing. Landing runs the same tests again.
- After a failed landing, run only the failed tests, then land again.
- One full run on a computer at a time. Two compete, take longer and make timing tests fail.

## Which test

| Change | Proof |
|---|---|
| Rule or calculation | Unit test with edges: zero, negative, overflow, full, empty |
| Tick behaviour | `CryBits.Testing` scenario, same hash twice, events checked |
| Message | Round trip, golden bytes, random bytes |
| Online flow | Two clients on loopback, then with delay and loss |
| Saving | SQLite and PostgreSQL, crash and duplicate cases |
| Boundary | `tests/CryBits.Architecture.Tests` |
| Editor or game screen | Headless test of the flow, plus a picture that you look at |
| Speed | Benchmark before and after, same computer, in Release |
| Whole feature | Played with `$work/eng/play.py`, in any worktree, with its own code |

## Good tests here

- Named as a sentence: `Dead_players_cannot_pick_up_items`.
- Written for behaviour through public API. They survive a refactor.
- Seen failing for the right reason before the fix.
- No sleep. Step ticks, use a fake `TimeProvider`, or wait for a condition with a limit.
- No shared state, fixed port, real user folder or order between tests.

## Not worth a test

Ask: if this went red, would an engine user, game maker or maintainer learn that something they rely on
broke? If not, do not write it, and delete it where you find it:

- restates the code: defaults, empty objects, a constructor or property reading back what was set
- tests C# or .NET: `with`, deconstruction, the equality a record generates
- repeats the compiler: `sealed`, an `unmanaged` constraint, "the assembly loads"
- repeats a lower layer's outcomes; a higher layer asserts what it adds
- takes the same path as another case and probes no new limit

Keep it, even if it looks like one of these, when it covers determinism, saves or duplicated items and
money, security or hostile input, a wire, save or content format, a rule in `AGENTS.md`, a default a game
maker relies on, failing safely, or the two sides of a limit. When unsure, keep. A name only raises a
suspicion; read the test.

## Flaky test

Run it 50 times alone and again beside the full suite. Find what it races with and remove the
race. Retrying, skipping or a longer wait is not a fix.

## Determinism

Same content, seed and commands give the same state hash on Linux, Windows and macOS. A
mismatch blocks a release. Compare tick hashes to find the first tick that differs, then the
system that wrote it.

## Report

Give the command and the real numbers: passed, failed, skipped and why skipped. "Should pass"
is not a result.
