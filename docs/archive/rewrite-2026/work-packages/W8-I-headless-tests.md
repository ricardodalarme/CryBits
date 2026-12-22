# W8-I — Headless UI and Client Verification

**Branch:** `feat/w8-i-headless-tests` · **Worktree:** `.slim/worktrees/w8-i-headless-tests`

## Scope

Extend `tests/CryBits.Client.Tests` (and add an Avalonia.Headless UI suite) with
end-to-end client flows. W8-H must be merged. Tests only; no product changes
unless a defect is found in an owned lane.

## Flows

- Login -> character select -> enter world -> move -> attack -> loot ->
  level-up -> save -> reconnect, driven headlessly.
- Prediction under latency/loss using the deterministic loopback faults:
  no drift after 1,000 ticks, correction bounded, rejected commands replayed.
- Content revision change mid-session: cache fetch, atomic activation, no
  partial map.
- UI: every screen and modal opens/closes, focus is trapped/restored, text
  input reaches only Avalonia, HUD elements resolve by id.
- Audio/input: actions route while UI focus is suppressed; missing assets are
  silent.

## Evidence

- Avalonia.Headless renders each screen; screenshot smoke for the game screen
  and HUD at two window sizes/DPI scales.
- Deterministic scenario hashes for the client replica after N ticks.
- No unhandled exceptions, no leaked windows/view models, no unbounded queues.
- Tests are parallel-safe and do not depend on wall-clock sleeps.

## Acceptance

```bash
dotnet test tests/CryBits.Client.Tests -c Debug --nologo
dotnet test tests/CryBits.Client.UI.Tests -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `test(client): add headless end-to-end flows`
2. `test(client): add prediction and latency scenarios`
3. `test(ui): add headless screen and hud screenshots`

Each body references `Refs: W8-I`.
