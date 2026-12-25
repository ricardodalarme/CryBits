# Regular test runs by agents

Fixed tests catch regressions we already know about. Scheduled exploratory agent runs exercise
the sample game from five distinct player and game-maker personas so unexpected bugs surface with
steps, recordings, and pictures.

## Missions and default budgets

Run `dotnet run --project src/CryBits.Cli -- agent-run --list` to inspect the built-in missions:

| Mission | Focus | Default time limit | Default cost cap | Default step cap |
|---|---|---:|---:|---:|
| `new-game-maker` | Copy project, validate, build bundle | 180s | \$0.75 | 40 |
| `new-player` | Spawn, observe, move, fight, loot | 240s | \$1.00 | 60 |
| `trader` | Two-player spawn, shops, trades | 240s | \$1.00 | 60 |
| `cheater` | Hostile / malformed / out-of-range inputs | 180s | \$0.75 | 50 |
| `button-masher` | Rapid interleaved multi-player inputs | 180s | \$0.75 | 80 |

## Run locally

Run all five missions against `samples/StarterGame`:

```bash
dotnet run --project src/CryBits.Cli -- agent-run --seed 7 --output artifacts/agent-runs/local
```

Run a single mission with tighter limits:

```bash
dotnet run --project src/CryBits.Cli -- agent-run --mission cheater --time-limit 60 --max-cost 0.25 --keep-recordings
```

## Reports, deduplication and replay

Each run writes:

- `report.md` — summary table of missions, durations, spend, and every unique problem.
- `report.json` — machine-readable report for CI or triage scripts.
- `recordings/*.json` — deterministic recordings captured from the development server for every
  reported problem.

Problems with the same normalized fingerprint (stripping volatile ids, hashes and numbers) are
merged across missions into one entry, keeping the shortest step list, the recording path, the
picture path (when captured), and every mission that hit it.

Any reported problem's recording can be replayed deterministically with `Replayer.RunAsync` or
turned into a permanent regression test under `tests/CryBits.Cli.Tests/Recordings/` via `make_test`.

## Owner decisions: schedule and cost caps

Before enabling automated scheduled runs, the project owner decides:

1. **Where it runs:** local nightly cron, a self-hosted runner, or a scheduled GitHub Actions
   workflow (e.g. nightly on the integration branch).
2. **Spend cap:** override `--max-cost` per mission (default sum across all 5 missions is \$4.25
   when driven by a paid LLM; deterministic local CLI runs cost \$0.00).
3. **Retention:** upload `report.md`, `report.json`, and `recordings/*.json` as workflow artifacts
   for triage.
